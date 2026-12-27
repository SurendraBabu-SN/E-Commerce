using Dapper;
using ECommerce.Application.Common;
using ECommerce.Application.Cqrs;
using ECommerce.Payments;
using Microsoft.Extensions.Options;

namespace ECommerce.Application.Features;

public static class ReturnSql
{
    public const string List =
        """
        SELECT r.ReturnID, r.ReturnNumber, o.OrderNumber, c.CustomerName, p.ProductName, r.Quantity, r.Reason, r.RequestedDate, r.RefundAmount, r.Status
        FROM dbo.Returns r
        JOIN dbo.SalesOrderItems i ON i.SalesOrderItemID = r.SalesOrderItemID
        JOIN dbo.SalesOrders o     ON o.SalesOrderID = i.SalesOrderID
        JOIN dbo.Customers c       ON c.CustomerID = o.CustomerID
        JOIN dbo.Products p        ON p.ProductID = i.ProductID
        WHERE (@OrderId IS NULL OR o.SalesOrderID = @OrderId)
        ORDER BY r.ReturnID DESC
        """;
}

// ---------- QUERY: all returns, for staff ----------
public record GetReturnsQuery : IQuery<IEnumerable<ReturnRow>>;

public class GetReturnsHandler(IDb db) : IQueryHandler<GetReturnsQuery, IEnumerable<ReturnRow>>
{
    public async Task<IEnumerable<ReturnRow>> Handle(GetReturnsQuery q, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        return await con.QueryAsync<ReturnRow>(ReturnSql.List, new { OrderId = (int?)null });
    }
}

// ---------- COMMAND: a customer asks to return a product ----------
public record RequestReturnCommand(int UserId, int SalesOrderItemId, int Quantity, string Reason) : ICommand<string>, IValidate
{
    public IEnumerable<string> Validate()
    {
        if (Quantity < 1) yield return "Enter how many you want to return.";
        if (string.IsNullOrWhiteSpace(Reason) || Reason.Length > 250) yield return "Tell us the reason (up to 250 letters).";
    }
}

public class RequestReturnHandler(IDb db, IOptions<ShopOptions> shop) : ICommandHandler<RequestReturnCommand, string>
{
    private class Line
    {
        public int Quantity { get; set; }
        public decimal LineTotal { get; set; }
        public bool InTime { get; set; }
        public string Status { get; set; } = "";
    }

    public async Task<string> Handle(RequestReturnCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        await using var tx = await con.BeginTransactionAsync(ct);

        // UPDLOCK makes a second request for the same item wait, so nobody can return more than they bought
        var line = await con.QueryFirstOrDefaultAsync<Line>(
            """
            SELECT i.Quantity, i.TaxableAmount + i.TaxAmount AS LineTotal, o.Status,
                   CASE WHEN d.DeliveredDate >= DATEADD(DAY, -@ReturnDays, SYSDATETIME()) THEN 1 ELSE 0 END AS InTime
            FROM dbo.SalesOrderItems i WITH (UPDLOCK)
            JOIN dbo.SalesOrders o ON o.SalesOrderID = i.SalesOrderID
            JOIN dbo.Deliveries d  ON d.SalesOrderID = o.SalesOrderID
            JOIN dbo.Customers c   ON c.CustomerID = o.CustomerID
            WHERE i.SalesOrderItemID = @SalesOrderItemId AND c.UserID = @UserId
            """, new { c.SalesOrderItemId, c.UserId, shop.Value.ReturnDays }, tx) ?? throw new NotFoundException("Order item not found.");

        if (line.Status != "Delivered") throw new RuleException("You can return a product only after delivery.");
        if (!line.InTime) throw new RuleException($"The {shop.Value.ReturnDays}-day return time is over.");

        var already = await con.ExecuteScalarAsync<int>(
            "SELECT COALESCE(SUM(Quantity), 0) FROM dbo.Returns WHERE SalesOrderItemID = @SalesOrderItemId AND Status <> 'Rejected'",
            new { c.SalesOrderItemId }, tx);
        if (already + c.Quantity > line.Quantity) throw new RuleException($"You can return only {line.Quantity - already} more.");

        // Subtracting two rounded totals makes sure all refunds together are never more than the price paid
        decimal RefundUpTo(int quantity) => Money.Round(line.LineTotal * quantity / line.Quantity);
        var refund = RefundUpTo(already + c.Quantity) - RefundUpTo(already);

        var number = await DocNumber.NextAsync(con, tx, "RET");
        await con.ExecuteAsync(
            """
            INSERT INTO dbo.Returns (ReturnNumber, SalesOrderItemID, Quantity, Reason, RequestedDate, RefundAmount, Status)
            VALUES (@number, @SalesOrderItemId, @Quantity, @Reason, SYSDATETIME(), @refund, 'Requested')
            """, new { number, c.SalesOrderItemId, c.Quantity, c.Reason, refund }, tx);
        await tx.CommitAsync(ct);
        return number;
    }
}

// ---------- COMMAND: staff move a return to the next step ----------
/// <param name="Restock">Used with "Received": true puts the product back on sale, false if it is damaged.</param>
public record UpdateReturnCommand(int ReturnId, string Status, bool Restock) : ICommand<bool>;

public class UpdateReturnHandler(IDb db, IPaymentService payments) : ICommandHandler<UpdateReturnCommand, bool>
{
    private class RefundInfo
    {
        public string ReturnNumber { get; set; } = "";
        public decimal RefundAmount { get; set; }
        public string? Provider { get; set; }
        public string? GatewayRef { get; set; }
    }

    public async Task<bool> Handle(UpdateReturnCommand c, CancellationToken ct)
    {
        var from = c.Status switch
        {
            "Approved" or "Rejected" => "Requested",
            "PickedUp" => "Approved",
            "Received" => "PickedUp",
            "Refunded" => "Received",
            _ => throw new RuleException("Unknown return step.")
        };

        await using var con = await db.OpenAsync(ct);
        await using var tx = await con.BeginTransactionAsync(ct);

        // This UPDATE also locks the row, so two people cannot refund the same return
        var rows = await con.ExecuteAsync(
            """
            UPDATE dbo.Returns
            SET Status = @Status,
                RefundAmount = CASE WHEN @Status = 'Rejected' THEN 0 ELSE RefundAmount END,
                ClosedDate = CASE WHEN @Status IN ('Rejected', 'Refunded') THEN SYSDATETIME() ELSE ClosedDate END
            WHERE ReturnID = @ReturnId AND Status = @from
            """, new { c.Status, c.ReturnId, from }, tx);
        if (rows == 0) throw new RuleException("The return is not ready for this step.");

        if (c is { Status: "Received", Restock: true })
            await con.ExecuteAsync(
                """
                UPDATE dbo.Products
                SET StockQuantity = StockQuantity + (SELECT Quantity FROM dbo.Returns WHERE ReturnID = @ReturnId)
                WHERE ProductID = (SELECT i.ProductID FROM dbo.SalesOrderItems i JOIN dbo.Returns r ON r.SalesOrderItemID = i.SalesOrderItemID WHERE r.ReturnID = @ReturnId)
                """, new { c.ReturnId }, tx);

        if (c.Status == "Refunded")
        {
            var info = await con.QueryFirstOrDefaultAsync<RefundInfo>(
                """
                SELECT r.ReturnNumber, r.RefundAmount, p.Provider, p.GatewayRef
                FROM dbo.Returns r
                JOIN dbo.SalesOrderItems i ON i.SalesOrderItemID = r.SalesOrderItemID
                JOIN dbo.Invoices v        ON v.SalesOrderID = i.SalesOrderID
                JOIN dbo.Payments p        ON p.InvoiceID = v.InvoiceID AND p.Status = 'Success'
                WHERE r.ReturnID = @ReturnId
                ORDER BY p.PaymentID
                """, new { c.ReturnId }, tx) ?? throw new RuleException("No payment was found to refund.");

            var number = await DocNumber.NextAsync(con, tx, "TXN");
            // If the payment company says no, everything above is undone
            var reference = await payments.RefundAsync(info.Provider, info.GatewayRef, info.RefundAmount, info.ReturnNumber, ct);
            await con.ExecuteAsync(
                """
                INSERT INTO dbo.Transactions (TransactionNumber, TransactionDate, TransactionType, ReturnID, Amount, ReferenceNumber, Remarks)
                VALUES (@number, SYSDATETIME(), 'Refund', @ReturnId, @RefundAmount, @reference, @ReturnNumber)
                """, new { number, c.ReturnId, info.RefundAmount, reference, info.ReturnNumber }, tx);
        }
        await tx.CommitAsync(CancellationToken.None);   // the refund may be done already, so always save it
        return true;
    }
}
