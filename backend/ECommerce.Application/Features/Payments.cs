using System.Data.Common;
using Dapper;
using ECommerce.Application.Common;
using ECommerce.Application.Cqrs;
using ECommerce.Payments;
using Microsoft.Extensions.Logging;

namespace ECommerce.Application.Features;

// ---------- COMMAND: the customer chose a payment option ----------
public record StartPaymentCommand(int UserId, int OrderId, string Method) : ICommand<StartPaymentResult>, IValidate
{
    public IEnumerable<string> Validate()
    {
        if (!PaymentMethods.All.Contains(Method)) yield return "Choose a payment option.";
    }
}

public record StartPaymentResult(int PaymentId, string Provider, string? GatewayOrderRef, string? PublicKey, decimal Amount, string OrderNumber);

public class StartPaymentHandler(IDb db, IPaymentService payments) : ICommandHandler<StartPaymentCommand, StartPaymentResult>
{
    private class Bill
    {
        public int InvoiceId { get; set; }
        public string OrderNumber { get; set; } = "";
        public decimal TotalAmount { get; set; }
    }

    public async Task<StartPaymentResult> Handle(StartPaymentCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        Bill bill;
        int paymentId;
        string number;

        // Step 1: save a Pending payment
        await using (var tx = await con.BeginTransactionAsync(ct))
        {
            bill = await con.QueryFirstOrDefaultAsync<Bill>(
                """
                SELECT i.InvoiceID, o.OrderNumber, i.TotalAmount
                FROM dbo.SalesOrders o
                JOIN dbo.Invoices i  ON i.SalesOrderID = o.SalesOrderID
                JOIN dbo.Customers c ON c.CustomerID = o.CustomerID
                WHERE o.SalesOrderID = @OrderId AND c.UserID = @UserId AND o.Status = 'Placed' AND i.Status = 'Unpaid'
                """, new { c.OrderId, c.UserId }, tx)
                ?? throw new RuleException("This order is already paid, confirmed or cancelled.");

            number = await DocNumber.NextAsync(con, tx, "PAY");
            paymentId = await con.QuerySingleAsync<int>(
                """
                INSERT INTO dbo.Payments (PaymentNumber, InvoiceID, PaymentDate, PaymentMethod, Amount, Status)
                VALUES (@number, @InvoiceId, SYSDATETIME(), @Method, @TotalAmount, 'Pending');
                SELECT CAST(SCOPE_IDENTITY() AS INT);
                """, new { number, bill.InvoiceId, c.Method, bill.TotalAmount }, tx);

            // Cash on delivery: nothing to pay now, so the order is confirmed at once
            if (c.Method == PaymentMethods.Cash &&
                await con.ExecuteAsync("UPDATE dbo.SalesOrders SET Status = 'Confirmed' WHERE SalesOrderID = @OrderId AND Status = 'Placed'",
                    new { c.OrderId }, tx) == 0)
                throw new RuleException("This order is already paid, confirmed or cancelled.");

            await tx.CommitAsync(ct);
        }

        // Step 2: ask the payment company. No database lock is held while we wait for it.
        try
        {
            var session = await payments.StartAsync(new PaymentRequest(number, c.Method, bill.TotalAmount), ct);
            await con.ExecuteAsync("UPDATE dbo.Payments SET Provider = @Provider, GatewayOrderRef = @GatewayOrderRef WHERE PaymentID = @paymentId",
                new { session.Provider, session.GatewayOrderRef, paymentId });
            return new StartPaymentResult(paymentId, session.Provider, session.GatewayOrderRef, session.PublicKey, bill.TotalAmount, bill.OrderNumber);
        }
        catch (PaymentException)
        {
            await PaymentRules.FailAsync(con, paymentId);
            throw;
        }
    }
}

// ---------- COMMAND: the customer came back from the payment page ----------
public record ConfirmPaymentCommand(int UserId, int PaymentId, PaymentProof Proof) : ICommand<ConfirmPaymentResult>;
public record ConfirmPaymentResult(string Status, string? Message);

public class ConfirmPaymentHandler(IDb db, IPaymentService payments) : ICommandHandler<ConfirmPaymentCommand, ConfirmPaymentResult>
{
    private class Row
    {
        public string Status { get; set; } = "";
        public decimal Amount { get; set; }
        public string? Provider { get; set; }
        public string? GatewayOrderRef { get; set; }
    }

    public async Task<ConfirmPaymentResult> Handle(ConfirmPaymentCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        var payment = await con.QueryFirstOrDefaultAsync<Row>(
            """
            SELECT p.Status, p.Amount, p.Provider, p.GatewayOrderRef
            FROM dbo.Payments p
            JOIN dbo.Invoices i    ON i.InvoiceID = p.InvoiceID
            JOIN dbo.SalesOrders o ON o.SalesOrderID = i.SalesOrderID
            JOIN dbo.Customers c   ON c.CustomerID = o.CustomerID
            WHERE p.PaymentID = @PaymentId AND c.UserID = @UserId
            """, new { c.PaymentId, c.UserId }) ?? throw new NotFoundException("Payment not found.");

        if (payment.Status == "Success") return new ConfirmPaymentResult("Success", null);
        if (payment.Provider is null || payment.GatewayOrderRef is null) throw new RuleException("This payment cannot be confirmed online.");

        var result = await payments.VerifyAsync(payment.Provider, payment.GatewayOrderRef, payment.Amount, c.Proof, ct);
        if (result.Outcome == PaymentOutcome.Success)
        {
            await using var tx = await con.BeginTransactionAsync(ct);
            await PaymentRules.CompleteAsync(con, tx, c.PaymentId, result.GatewayPaymentRef, result.ActualMethod, null);
            await tx.CommitAsync(ct);
        }
        else if (result.Outcome == PaymentOutcome.Failed) await PaymentRules.FailAsync(con, c.PaymentId);

        return new ConfirmPaymentResult(result.Outcome.ToString(), result.Message);
    }
}

// ---------- COMMAND: the payment company called our webhook ----------
// This saves the payment even if the customer closed the browser too early.
public record PaymentWebhookCommand(byte[] Body, string? Signature) : ICommand<bool>;

public class PaymentWebhookHandler(IDb db, IPaymentService payments, ILogger<PaymentWebhookHandler> log) : ICommandHandler<PaymentWebhookCommand, bool>
{
    private class Row
    {
        public int PaymentId { get; set; }
        public decimal Amount { get; set; }
        public string Status { get; set; } = "";
    }

    public async Task<bool> Handle(PaymentWebhookCommand c, CancellationToken ct)
    {
        var notice = payments.ReadWebhook(c.Body, c.Signature);
        if (notice is null) return false;

        await using var con = await db.OpenAsync(ct);
        var payment = await con.QueryFirstOrDefaultAsync<Row>(
            "SELECT PaymentID, Amount, Status FROM dbo.Payments WHERE GatewayOrderRef = @GatewayOrderRef", new { notice.GatewayOrderRef });
        if (payment is null)
        {
            log.LogWarning("Webhook for unknown gateway order {Ref}", notice.GatewayOrderRef);
            return false;
        }
        if (payment.Status == "Success") return true;

        var result = await payments.CheckAsync(notice.GatewayOrderRef, notice.GatewayPaymentRef, payment.Amount, ct);
        if (result.Outcome != PaymentOutcome.Success) return false;

        await using var tx = await con.BeginTransactionAsync(ct);
        await PaymentRules.CompleteAsync(con, tx, payment.PaymentId, result.GatewayPaymentRef, result.ActualMethod, null);
        await tx.CommitAsync(ct);
        return true;
    }
}

public static class PaymentRules
{
    /// <summary>
    /// Money has arrived: save the payment, the receipt and the transaction, and confirm the order.
    /// It is safe to call twice. The second call does nothing.
    /// </summary>
    public static async Task CompleteAsync(DbConnection con, DbTransaction tx, int paymentId, string? gatewayRef, string? actualMethod, int? staffUserId)
    {
        var changed = await con.ExecuteAsync(
            """
            UPDATE dbo.Payments
            SET Status = 'Success', PaymentDate = SYSDATETIME(), GatewayRef = @gatewayRef, PaymentMethod = COALESCE(@actualMethod, PaymentMethod)
            WHERE PaymentID = @paymentId AND Status <> 'Success'
            """, new { paymentId, gatewayRef, actualMethod }, tx);
        if (changed == 0) return;

        await con.ExecuteAsync(
            """
            INSERT INTO dbo.BillCumReceipts (ReceiptNumber, InvoiceID, PaymentID, IssuedByUserID, ReceiptDate, ReceivedFrom, BillAmount, AmountReceived, BalanceDue)
            SELECT @number, p.InvoiceID, p.PaymentID, @staffUserId, SYSDATETIME(), c.CustomerName, i.TotalAmount, p.Amount, 0
            FROM dbo.Payments p
            JOIN dbo.Invoices i    ON i.InvoiceID = p.InvoiceID
            JOIN dbo.SalesOrders o ON o.SalesOrderID = i.SalesOrderID
            JOIN dbo.Customers c   ON c.CustomerID = o.CustomerID
            WHERE p.PaymentID = @paymentId
            """, new { number = await DocNumber.NextAsync(con, tx, "BCR"), paymentId, staffUserId }, tx);

        await con.ExecuteAsync(
            """
            INSERT INTO dbo.Transactions (TransactionNumber, TransactionDate, TransactionType, PaymentID, Amount, ReferenceNumber, Remarks)
            SELECT @number, SYSDATETIME(), 'CustomerPayment', p.PaymentID, p.Amount, p.GatewayRef, p.PaymentNumber
            FROM dbo.Payments p WHERE p.PaymentID = @paymentId
            """, new { number = await DocNumber.NextAsync(con, tx, "TXN"), paymentId }, tx);

        // A cancelled order stays cancelled. The dashboard then tells staff to return the money.
        await con.ExecuteAsync(
            """
            UPDATE dbo.Invoices SET Status = 'Paid'
            WHERE Status = 'Unpaid' AND InvoiceID = (SELECT InvoiceID FROM dbo.Payments WHERE PaymentID = @paymentId)
            """, new { paymentId }, tx);
        await con.ExecuteAsync(
            """
            UPDATE dbo.SalesOrders SET Status = 'Confirmed'
            WHERE Status = 'Placed' AND SalesOrderID =
                (SELECT i.SalesOrderID FROM dbo.Invoices i JOIN dbo.Payments p ON p.InvoiceID = i.InvoiceID WHERE p.PaymentID = @paymentId)
            """, new { paymentId }, tx);
        // Paid online after choosing cash? Then no cash is collected at the door.
        await con.ExecuteAsync(
            """
            UPDATE dbo.Payments SET Status = 'Failed'
            WHERE Status = 'Pending' AND PaymentMethod = 'Cash' AND InvoiceID = (SELECT InvoiceID FROM dbo.Payments WHERE PaymentID = @paymentId)
            """, new { paymentId }, tx);
    }

    public static Task FailAsync(DbConnection con, int paymentId) =>
        con.ExecuteAsync("UPDATE dbo.Payments SET Status = 'Failed' WHERE PaymentID = @paymentId AND Status = 'Pending'", new { paymentId });
}
