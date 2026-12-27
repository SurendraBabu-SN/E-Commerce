using Dapper;
using ECommerce.Application.Common;
using ECommerce.Application.Cqrs;

namespace ECommerce.Application.Features;

// ---------- QUERY: purchase orders ----------
public class PurchaseRow
{
    public int PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = "";
    public string SupplierName { get; set; } = "";
    public DateTime OrderDate { get; set; }
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = "";
    public int Ordered { get; set; }
    public int Received { get; set; }
    public decimal AmountPaid { get; set; }
}

public record GetPurchasesQuery : IQuery<IEnumerable<PurchaseRow>>;

public class GetPurchasesHandler(IDb db) : IQueryHandler<GetPurchasesQuery, IEnumerable<PurchaseRow>>
{
    public async Task<IEnumerable<PurchaseRow>> Handle(GetPurchasesQuery q, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        return await con.QueryAsync<PurchaseRow>(
            """
            SELECT o.PurchaseOrderID, o.PONumber, s.SupplierName, o.OrderDate, o.TotalAmount, o.Status,
                   (SELECT SUM(i.Quantity) FROM dbo.PurchaseOrderItems i WHERE i.PurchaseOrderID = o.PurchaseOrderID) AS Ordered,
                   (SELECT SUM(i.ReceivedQuantity) FROM dbo.PurchaseOrderItems i WHERE i.PurchaseOrderID = o.PurchaseOrderID) AS Received,
                   COALESCE((SELECT SUM(t.Amount) FROM dbo.Transactions t WHERE t.PurchaseOrderID = o.PurchaseOrderID), 0) AS AmountPaid
            FROM dbo.PurchaseOrders o JOIN dbo.Suppliers s ON s.SupplierID = o.SupplierID
            ORDER BY o.PurchaseOrderID DESC
            """);
    }
}

// ---------- COMMAND: order stock from a supplier ----------
public record CreatePurchaseCommand(int StaffUserId, int SupplierId, List<CartLine> Items) : ICommand<string>, IValidate
{
    public IEnumerable<string> Validate()
    {
        if (Items is null || Items.Count == 0 || Items.Any(i => i.Quantity is < 1 or > 100000)) yield return "Add a product and a quantity.";
        else if (Items.DistinctBy(i => i.ProductId).Count() != Items.Count) yield return "Each product can be added only once.";
    }
}

public class CreatePurchaseHandler(IDb db) : ICommandHandler<CreatePurchaseCommand, string>
{
    private class Cost
    {
        public decimal CostPrice { get; set; }
        public decimal GstPercent { get; set; }
    }

    public async Task<string> Handle(CreatePurchaseCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        await using var tx = await con.BeginTransactionAsync(ct);

        var lines = new List<(CartLine Item, Cost Cost)>();
        foreach (var item in c.Items)
            lines.Add((item, await con.QueryFirstOrDefaultAsync<Cost>(
                "SELECT CostPrice, GSTPercent FROM dbo.Products WHERE ProductID = @ProductId AND SupplierID = @SupplierId",
                new { item.ProductId, c.SupplierId }, tx) ?? throw new RuleException("This supplier does not sell that product.")));

        var number = await DocNumber.NextAsync(con, tx, "PO");
        var orderId = await con.QuerySingleAsync<int>(
            """
            INSERT INTO dbo.PurchaseOrders (PONumber, SupplierID, CreatedByUserID, OrderDate, SubTotal, TaxAmount, Status)
            VALUES (@number, @SupplierId, @StaffUserId, SYSDATETIME(), @subTotal, @tax, 'Ordered');
            SELECT CAST(SCOPE_IDENTITY() AS INT);
            """,
            new
            {
                number, c.SupplierId, c.StaffUserId,
                subTotal = lines.Sum(l => l.Cost.CostPrice * l.Item.Quantity),
                tax = lines.Sum(l => Money.Round(l.Cost.CostPrice * l.Item.Quantity * l.Cost.GstPercent / 100))
            }, tx);

        foreach (var (item, cost) in lines)
            await con.ExecuteAsync(
                """
                INSERT INTO dbo.PurchaseOrderItems (PurchaseOrderID, ProductID, Quantity, UnitCost, GSTPercent)
                VALUES (@orderId, @ProductId, @Quantity, @CostPrice, @GstPercent)
                """, new { orderId, item.ProductId, item.Quantity, cost.CostPrice, cost.GstPercent }, tx);

        await tx.CommitAsync(ct);
        return number;
    }
}

// ---------- COMMAND: all remaining goods have arrived ----------
public record ReceivePurchaseCommand(int PurchaseOrderId) : ICommand<bool>;

public class ReceivePurchaseHandler(IDb db) : ICommandHandler<ReceivePurchaseCommand, bool>
{
    public async Task<bool> Handle(ReceivePurchaseCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        await using var tx = await con.BeginTransactionAsync(ct);

        if (await con.ExecuteAsync(
                "UPDATE dbo.PurchaseOrders SET Status = 'Received' WHERE PurchaseOrderID = @PurchaseOrderId AND Status IN ('Ordered', 'PartReceived')", c, tx) == 0)
            throw new RuleException("This purchase order is already received or cancelled.");

        await con.ExecuteAsync(
            """
            UPDATE dbo.Products
            SET StockQuantity = StockQuantity + (SELECT i.Quantity - i.ReceivedQuantity FROM dbo.PurchaseOrderItems i
                                                 WHERE i.PurchaseOrderID = @PurchaseOrderId AND i.ProductID = Products.ProductID)
            WHERE ProductID IN (SELECT ProductID FROM dbo.PurchaseOrderItems WHERE PurchaseOrderID = @PurchaseOrderId)
            """, c, tx);
        await con.ExecuteAsync("UPDATE dbo.PurchaseOrderItems SET ReceivedQuantity = Quantity WHERE PurchaseOrderID = @PurchaseOrderId", c, tx);
        await tx.CommitAsync(ct);
        return true;
    }
}

// ---------- COMMAND: record that we paid the supplier (the app does not move this money) ----------
public record PaySupplierCommand(int PurchaseOrderId, string Reference) : ICommand<bool>, IValidate
{
    public IEnumerable<string> Validate()
    {
        if (string.IsNullOrWhiteSpace(Reference) || Reference.Length > 60) yield return "Enter the bank reference number.";
    }
}

public class PaySupplierHandler(IDb db) : ICommandHandler<PaySupplierCommand, bool>
{
    public async Task<bool> Handle(PaySupplierCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        await using var tx = await con.BeginTransactionAsync(ct);
        var total = await con.QueryFirstOrDefaultAsync<decimal?>(
            "SELECT TotalAmount FROM dbo.PurchaseOrders WITH (UPDLOCK) WHERE PurchaseOrderID = @PurchaseOrderId AND Status <> 'Cancelled'", c, tx)
            ?? throw new NotFoundException("Purchase order not found.");
        var paid = await con.ExecuteScalarAsync<decimal>(
            "SELECT COALESCE(SUM(Amount), 0) FROM dbo.Transactions WHERE PurchaseOrderID = @PurchaseOrderId", c, tx);
        if (paid >= total) throw new RuleException("This purchase order is already paid.");

        await con.ExecuteAsync(
            """
            INSERT INTO dbo.Transactions (TransactionNumber, TransactionDate, TransactionType, PurchaseOrderID, Amount, ReferenceNumber, Remarks)
            VALUES (@number, SYSDATETIME(), 'SupplierPayment', @PurchaseOrderId, @amount, @Reference, 'Paid to supplier')
            """, new { number = await DocNumber.NextAsync(con, tx, "TXN"), c.PurchaseOrderId, amount = total - paid, c.Reference }, tx);
        await tx.CommitAsync(ct);
        return true;
    }
}
