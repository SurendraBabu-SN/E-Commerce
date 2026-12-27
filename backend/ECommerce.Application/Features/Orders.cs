using System.Data.Common;
using Dapper;
using ECommerce.Application.Common;
using ECommerce.Application.Cqrs;
using Microsoft.Extensions.Options;

namespace ECommerce.Application.Features;

// ---------- COMMAND: place an order ----------
// The browser sends only product numbers and quantities. Prices always come from the database.
public record CartLine(int ProductId, int Quantity);

public record PlaceOrderCommand(int UserId, List<CartLine> Items, string ShipToName, string Phone,
    string AddressLine, string City, string StateName, string PinCode) : ICommand<int>, IValidate
{
    public IEnumerable<string> Validate()
    {
        if (Items is null || Items.Count is 0 or > 50) yield return "Your cart is empty or too big.";
        else if (Items.Any(i => i.Quantity is < 1 or > 100)) yield return "Quantity must be between 1 and 100.";
        if (string.IsNullOrWhiteSpace(ShipToName) || ShipToName.Length > 150) yield return "Enter the name for delivery.";
        foreach (var error in Address.Check(Phone, AddressLine, City, StateName, PinCode)) yield return error;
    }
}

public class PlaceOrderHandler(IDb db, IOptions<ShopOptions> shop) : ICommandHandler<PlaceOrderCommand, int>
{
    private class Product
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = "";
        public decimal SellingPrice { get; set; }
        public decimal GstPercent { get; set; }
    }

    public async Task<int> Handle(PlaceOrderCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        await using var tx = await con.BeginTransactionAsync(ct);

        var customerId = await con.QueryFirstOrDefaultAsync<int?>(
            "SELECT CustomerID FROM dbo.Customers WHERE UserID = @UserId AND IsActive = 1", new { c.UserId }, tx)
            ?? throw new RuleException("Please log in with a customer account to buy.");

        // 1. Take stock. The WHERE clause stops two people from buying the last piece.
        var lines = new List<(Product Product, int Quantity)>();
        foreach (var item in c.Items.GroupBy(i => i.ProductId).OrderBy(g => g.Key))
        {
            var quantity = item.Sum(i => i.Quantity);
            var taken = await con.ExecuteAsync(
                "UPDATE dbo.Products SET StockQuantity = StockQuantity - @quantity WHERE ProductID = @id AND IsActive = 1 AND StockQuantity >= @quantity",
                new { id = item.Key, quantity }, tx);
            var product = await con.QueryFirstOrDefaultAsync<Product>(
                "SELECT ProductID, ProductName, SellingPrice, GSTPercent FROM dbo.Products WHERE ProductID = @id", new { id = item.Key }, tx);
            if (taken == 0 || product is null) throw new RuleException($"{product?.ProductName ?? "A product"} does not have enough stock.");
            lines.Add((product, quantity));
        }

        // 2. Totals and GST
        var subTotal = lines.Sum(l => l.Product.SellingPrice * l.Quantity);
        var tax = lines.Sum(l => Money.Round(l.Product.SellingPrice * l.Quantity * l.Product.GstPercent / 100));
        var sameState = string.Equals(c.StateName.Trim(), shop.Value.SellerState, StringComparison.OrdinalIgnoreCase);
        var cgst = sameState ? Money.Round(tax / 2) : 0;
        var sgst = sameState ? tax - cgst : 0;
        var igst = sameState ? 0 : tax;

        // 3. Order, items, invoice and delivery are saved together or not at all
        var orderId = await con.QuerySingleAsync<int>(
            """
            INSERT INTO dbo.SalesOrders (OrderNumber, CustomerID, OrderDate, SubTotal, TaxAmount, Status)
            VALUES (@number, @customerId, SYSDATETIME(), @subTotal, @tax, 'Placed');
            SELECT CAST(SCOPE_IDENTITY() AS INT);
            """, new { number = await DocNumber.NextAsync(con, tx, "SO"), customerId, subTotal, tax }, tx);

        foreach (var (product, quantity) in lines)
            await con.ExecuteAsync(
                """
                INSERT INTO dbo.SalesOrderItems (SalesOrderID, ProductID, Quantity, UnitPrice, GSTPercent)
                VALUES (@orderId, @ProductId, @quantity, @SellingPrice, @GstPercent)
                """, new { orderId, product.ProductId, quantity, product.SellingPrice, product.GstPercent }, tx);

        await con.ExecuteAsync(
            """
            INSERT INTO dbo.Invoices (InvoiceNumber, SalesOrderID, InvoiceDate, PlaceOfSupply, TaxableAmount, CGSTAmount, SGSTAmount, IGSTAmount, Status)
            VALUES (@number, @orderId, SYSDATETIME(), @StateName, @subTotal, @cgst, @sgst, @igst, 'Unpaid')
            """, new { number = await DocNumber.NextAsync(con, tx, "INV"), orderId, c.StateName, subTotal, cgst, sgst, igst }, tx);

        await con.ExecuteAsync(
            """
            INSERT INTO dbo.Deliveries (SalesOrderID, ShipToName, ShipToPhone, ShipToAddress, ShipToCity, ShipToState, ShipToPinCode, Status)
            VALUES (@orderId, @ShipToName, @Phone, @AddressLine, @City, @StateName, @PinCode, 'Pending')
            """, new { orderId, c.ShipToName, c.Phone, c.AddressLine, c.City, c.StateName, c.PinCode }, tx);

        await tx.CommitAsync(ct);
        return orderId;
    }
}

// ---------- COMMAND: cancel an order that is not paid and not shipped ----------
public record CancelOrderCommand(int UserId, int OrderId) : ICommand<bool>;

public class CancelOrderHandler(IDb db) : ICommandHandler<CancelOrderCommand, bool>
{
    public async Task<bool> Handle(CancelOrderCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        await using var tx = await con.BeginTransactionAsync(ct);
        if (!await OrderRules.CancelAsync(con, tx, c.OrderId, c.UserId, "Confirmed"))
            throw new RuleException("This order cannot be cancelled now. After delivery you can ask for a return.");
        await tx.CommitAsync(ct);
        return true;
    }
}

// ---------- COMMAND: cancel online orders nobody paid for (runs every minute) ----------
public record CancelUnpaidOrdersCommand : ICommand<int>;

public class CancelUnpaidOrdersHandler(IDb db, IOptions<ShopOptions> shop) : ICommandHandler<CancelUnpaidOrdersCommand, int>
{
    public async Task<int> Handle(CancelUnpaidOrdersCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        var ids = await con.QueryAsync<int>(
            "SELECT SalesOrderID FROM dbo.SalesOrders WHERE Status = 'Placed' AND OrderDate < DATEADD(MINUTE, -@minutes, SYSDATETIME())",
            new { minutes = shop.Value.UnpaidOrderMinutes });
        var count = 0;
        foreach (var id in ids)
        {
            await using var tx = await con.BeginTransactionAsync(ct);
            if (await OrderRules.CancelAsync(con, tx, id, null, "Placed")) count++;
            await tx.CommitAsync(ct);
        }
        return count;
    }
}

public static class OrderRules
{
    /// <summary>Cancels the order if it is still 'Placed' (or alsoStatus) and unpaid, and puts the stock back.</summary>
    public static async Task<bool> CancelAsync(DbConnection con, DbTransaction tx, int orderId, int? userId, string alsoStatus)
    {
        var rows = await con.ExecuteAsync(
            """
            UPDATE dbo.SalesOrders SET Status = 'Cancelled'
            WHERE SalesOrderID = @orderId
              AND Status IN ('Placed', @alsoStatus)
              AND (@userId IS NULL OR CustomerID IN (SELECT CustomerID FROM dbo.Customers WHERE UserID = @userId))
              AND EXISTS (SELECT 1 FROM dbo.Invoices WHERE SalesOrderID = @orderId AND Status = 'Unpaid')
            """, new { orderId, userId, alsoStatus }, tx);
        if (rows == 0) return false;

        await con.ExecuteAsync("UPDATE dbo.Invoices SET Status = 'Cancelled' WHERE SalesOrderID = @orderId", new { orderId }, tx);
        await con.ExecuteAsync(
            """
            UPDATE dbo.Payments SET Status = 'Failed'
            WHERE Status = 'Pending' AND InvoiceID IN (SELECT InvoiceID FROM dbo.Invoices WHERE SalesOrderID = @orderId)
            """, new { orderId }, tx);
        await con.ExecuteAsync(
            """
            UPDATE dbo.Products
            SET StockQuantity = StockQuantity + (SELECT Quantity FROM dbo.SalesOrderItems i WHERE i.SalesOrderID = @orderId AND i.ProductID = Products.ProductID)
            WHERE ProductID IN (SELECT ProductID FROM dbo.SalesOrderItems WHERE SalesOrderID = @orderId)
            """, new { orderId }, tx);
        return true;
    }
}

// ---------- QUERY: list of orders ----------
public class OrderRow
{
    public int SalesOrderId { get; set; }
    public string OrderNumber { get; set; } = "";
    public DateTime OrderDate { get; set; }
    public string CustomerName { get; set; } = "";
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = "";
    public string InvoiceStatus { get; set; } = "";
    public string DeliveryStatus { get; set; } = "";
    public decimal AmountPaid { get; set; }
    /// <summary>Cash we still have to collect at the door.</summary>
    public decimal CashDue { get; set; }
}

/// <param name="UserId">A customer sees only own orders. Staff send null and see all.</param>
public record GetOrdersQuery(int? UserId) : IQuery<IEnumerable<OrderRow>>;

public class GetOrdersHandler(IDb db) : IQueryHandler<GetOrdersQuery, IEnumerable<OrderRow>>
{
    public const string Sql =
        """
        SELECT o.SalesOrderID, o.OrderNumber, o.OrderDate, c.CustomerName, o.TotalAmount, o.Status,
               i.Status AS InvoiceStatus, d.Status AS DeliveryStatus,
               COALESCE((SELECT SUM(p.Amount) FROM dbo.Payments p WHERE p.InvoiceID = i.InvoiceID AND p.Status = 'Success'), 0) AS AmountPaid,
               COALESCE((SELECT SUM(p.Amount) FROM dbo.Payments p WHERE p.InvoiceID = i.InvoiceID AND p.Status = 'Pending' AND p.PaymentMethod = 'Cash'), 0) AS CashDue
        FROM dbo.SalesOrders o
        JOIN dbo.Customers c  ON c.CustomerID = o.CustomerID
        JOIN dbo.Invoices i   ON i.SalesOrderID = o.SalesOrderID
        JOIN dbo.Deliveries d ON d.SalesOrderID = o.SalesOrderID
        WHERE (@UserId IS NULL OR c.UserID = @UserId) AND (@OrderId IS NULL OR o.SalesOrderID = @OrderId)
        ORDER BY o.SalesOrderID DESC
        """;

    public async Task<IEnumerable<OrderRow>> Handle(GetOrdersQuery q, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        return await con.QueryAsync<OrderRow>(Sql, new { q.UserId, OrderId = (int?)null });
    }
}

// ---------- QUERY: one order with everything in it ----------
public class OrderItemDto
{
    public int SalesOrderItemId { get; set; }
    public string ProductName { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal GstPercent { get; set; }
    public decimal LineTotal { get; set; }
    public int ReturnedQuantity { get; set; }
}

public class InvoiceDto
{
    public string InvoiceNumber { get; set; } = "";
    public DateTime InvoiceDate { get; set; }
    public string PlaceOfSupply { get; set; } = "";
    public decimal TaxableAmount { get; set; }
    public decimal CgstAmount { get; set; }
    public decimal SgstAmount { get; set; }
    public decimal IgstAmount { get; set; }
    public decimal TotalAmount { get; set; }
}

public class PaymentDto
{
    public string PaymentNumber { get; set; } = "";
    public DateTime PaymentDate { get; set; }
    public string PaymentMethod { get; set; } = "";
    public decimal Amount { get; set; }
    public string Status { get; set; } = "";
    public string? ReceiptNumber { get; set; }
}

public class DeliveryDto
{
    public string ShipToName { get; set; } = "";
    public string ShipToAddress { get; set; } = "";
    public string ShipToCity { get; set; } = "";
    public string ShipToState { get; set; } = "";
    public string ShipToPinCode { get; set; } = "";
    public string? CourierName { get; set; }
    public string? TrackingNumber { get; set; }
    public DateTime? DeliveredDate { get; set; }
    public string Status { get; set; } = "";
}

public class ReturnRow
{
    public int ReturnId { get; set; }
    public string ReturnNumber { get; set; } = "";
    public string OrderNumber { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string ProductName { get; set; } = "";
    public int Quantity { get; set; }
    public string Reason { get; set; } = "";
    public DateTime RequestedDate { get; set; }
    public decimal RefundAmount { get; set; }
    public string Status { get; set; } = "";
}

public record OrderDetail(OrderRow Order, InvoiceDto Invoice, DeliveryDto Delivery,
    IEnumerable<OrderItemDto> Items, IEnumerable<PaymentDto> Payments, IEnumerable<ReturnRow> Returns);

public record GetOrderQuery(int? UserId, int OrderId) : IQuery<OrderDetail>;

public class GetOrderHandler(IDb db) : IQueryHandler<GetOrderQuery, OrderDetail>
{
    public async Task<OrderDetail> Handle(GetOrderQuery q, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        var order = await con.QueryFirstOrDefaultAsync<OrderRow>(GetOrdersHandler.Sql, new { q.UserId, q.OrderId })
                    ?? throw new NotFoundException("Order not found.");
        var id = new { q.OrderId };
        return new OrderDetail(order,
            await con.QuerySingleAsync<InvoiceDto>(
                """
                SELECT InvoiceNumber, InvoiceDate, PlaceOfSupply, TaxableAmount, CGSTAmount, SGSTAmount, IGSTAmount, TotalAmount
                FROM dbo.Invoices WHERE SalesOrderID = @OrderId
                """, id),
            await con.QueryFirstAsync<DeliveryDto>(
                """
                SELECT ShipToName, ShipToAddress, ShipToCity, ShipToState, ShipToPinCode, CourierName, TrackingNumber, DeliveredDate, Status
                FROM dbo.Deliveries WHERE SalesOrderID = @OrderId
                """, id),
            await con.QueryAsync<OrderItemDto>(
                """
                SELECT i.SalesOrderItemID, p.ProductName, i.Quantity, i.UnitPrice, i.GSTPercent, i.TaxableAmount + i.TaxAmount AS LineTotal,
                       COALESCE((SELECT SUM(r.Quantity) FROM dbo.Returns r WHERE r.SalesOrderItemID = i.SalesOrderItemID AND r.Status <> 'Rejected'), 0) AS ReturnedQuantity
                FROM dbo.SalesOrderItems i JOIN dbo.Products p ON p.ProductID = i.ProductID
                WHERE i.SalesOrderID = @OrderId ORDER BY i.SalesOrderItemID
                """, id),
            await con.QueryAsync<PaymentDto>(
                """
                SELECT p.PaymentNumber, p.PaymentDate, p.PaymentMethod, p.Amount, p.Status, r.ReceiptNumber
                FROM dbo.Payments p
                JOIN dbo.Invoices i ON i.InvoiceID = p.InvoiceID
                LEFT JOIN dbo.BillCumReceipts r ON r.PaymentID = p.PaymentID
                WHERE i.SalesOrderID = @OrderId ORDER BY p.PaymentID
                """, id),
            await con.QueryAsync<ReturnRow>(ReturnSql.List, new { OrderId = (int?)q.OrderId }));
    }
}

// ---------- COMMAND: staff move a delivery to the next step ----------
public record UpdateDeliveryCommand(int OrderId, string Status, string? CourierName, string? TrackingNumber, bool CashCollected, int StaffUserId)
    : ICommand<bool>, IValidate
{
    public IEnumerable<string> Validate()
    {
        if (CourierName?.Length > 100 || TrackingNumber?.Length > 50) yield return "Courier name or tracking number is too long.";
    }
}

public class UpdateDeliveryHandler(IDb db) : ICommandHandler<UpdateDeliveryCommand, bool>
{
    public async Task<bool> Handle(UpdateDeliveryCommand c, CancellationToken ct)
    {
        // new delivery status -> (old delivery status, old order status, new order status)
        var (from, orderFrom, orderTo) = c.Status switch
        {
            "Shipped" => ("Pending", "Confirmed", "Shipped"),
            "OutForDelivery" => ("Shipped", "Shipped", "Shipped"),
            "Delivered" => ("OutForDelivery", "Shipped", "Delivered"),
            _ => throw new RuleException("Unknown delivery step.")
        };

        await using var con = await db.OpenAsync(ct);
        await using var tx = await con.BeginTransactionAsync(ct);

        // The order row changes first, so a customer cannot cancel at the same moment
        var moved = await con.ExecuteAsync("UPDATE dbo.SalesOrders SET Status = @orderTo WHERE SalesOrderID = @OrderId AND Status = @orderFrom",
            new { orderTo, c.OrderId, orderFrom }, tx);
        var rows = await con.ExecuteAsync(
            """
            UPDATE dbo.Deliveries
            SET Status = @Status,
                CourierName = COALESCE(@CourierName, CourierName),
                TrackingNumber = COALESCE(@TrackingNumber, TrackingNumber),
                ShippedDate = CASE WHEN @Status = 'Shipped' THEN SYSDATETIME() ELSE ShippedDate END,
                DeliveredDate = CASE WHEN @Status = 'Delivered' THEN SYSDATETIME() ELSE DeliveredDate END
            WHERE SalesOrderID = @OrderId AND Status = @from
            """, new { c.Status, c.CourierName, c.TrackingNumber, c.OrderId, from }, tx);
        if (moved == 0 || rows == 0) throw new RuleException("The order is not ready for this step.");

        if (c.Status == "Delivered")
        {
            var cashPayment = await con.QueryFirstOrDefaultAsync<int?>(
                """
                SELECT p.PaymentID FROM dbo.Payments p JOIN dbo.Invoices i ON i.InvoiceID = p.InvoiceID
                WHERE i.SalesOrderID = @OrderId AND p.PaymentMethod = 'Cash' AND p.Status = 'Pending'
                """, new { c.OrderId }, tx);
            if (cashPayment is not null)
            {
                if (!c.CashCollected) throw new RuleException("Collect the cash before you mark the order as delivered.");
                await PaymentRules.CompleteAsync(con, tx, cashPayment.Value, null, null, c.StaffUserId);
            }
        }
        await tx.CommitAsync(ct);
        return true;
    }
}
