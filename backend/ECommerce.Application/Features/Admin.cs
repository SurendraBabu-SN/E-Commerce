using Dapper;
using ECommerce.Application.Common;
using ECommerce.Application.Cqrs;

namespace ECommerce.Application.Features;

// ---------- QUERY: dashboard ----------
public class DashboardDto
{
    public int OrdersToShip { get; set; }
    public int ReturnsOpen { get; set; }
    public int LowStock { get; set; }
    public decimal MoneyIn { get; set; }
    public decimal MoneyOut { get; set; }
    /// <summary>Orders where we hold money we should give back: paid after cancel, or paid twice.</summary>
    public IEnumerable<string> RefundNeeded { get; set; } = [];
}

public record GetDashboardQuery : IQuery<DashboardDto>;

public class GetDashboardHandler(IDb db) : IQueryHandler<GetDashboardQuery, DashboardDto>
{
    public async Task<DashboardDto> Handle(GetDashboardQuery q, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        var result = await con.QuerySingleAsync<DashboardDto>(
            """
            SELECT (SELECT COUNT(*) FROM dbo.SalesOrders WHERE Status = 'Confirmed') AS OrdersToShip,
                   (SELECT COUNT(*) FROM dbo.Returns WHERE Status NOT IN ('Refunded', 'Rejected')) AS ReturnsOpen,
                   (SELECT COUNT(*) FROM dbo.Products WHERE IsActive = 1 AND StockQuantity <= ReorderLevel) AS LowStock,
                   (SELECT COALESCE(SUM(Amount), 0) FROM dbo.Transactions WHERE Direction = 'IN') AS MoneyIn,
                   (SELECT COALESCE(SUM(Amount), 0) FROM dbo.Transactions WHERE Direction = 'OUT') AS MoneyOut
            """);
        result.RefundNeeded = await con.QueryAsync<string>(
            """
            SELECT o.OrderNumber
            FROM dbo.SalesOrders o
            JOIN dbo.Invoices i ON i.SalesOrderID = o.SalesOrderID
            JOIN dbo.Payments p ON p.InvoiceID = i.InvoiceID AND p.Status = 'Success'
            GROUP BY o.OrderNumber, o.Status, o.TotalAmount
            HAVING o.Status = 'Cancelled' OR SUM(p.Amount) > o.TotalAmount
            """);
        return result;
    }
}

// ---------- QUERY: read-only lists of the other tables ----------
public record GetRecordsQuery(string Table) : IQuery<IEnumerable<object>>;

public class GetRecordsHandler(IDb db) : IQueryHandler<GetRecordsQuery, IEnumerable<object>>
{
    // Only these fixed queries can run. Text from the browser never becomes SQL. Passwords are never read.
    private static readonly Dictionary<string, string> Lists = new(StringComparer.OrdinalIgnoreCase)
    {
        ["suppliers"] = "SELECT TOP (200) SupplierID, SupplierName, ContactPerson, Phone, GSTIN, City, StateName, IsActive FROM dbo.Suppliers ORDER BY SupplierID DESC",
        ["customers"] = "SELECT TOP (200) CustomerID, CustomerName, Email, Phone, City, StateName, PinCode FROM dbo.Customers ORDER BY CustomerID DESC",
        ["invoices"] = "SELECT TOP (200) InvoiceNumber, InvoiceDate, PlaceOfSupply, TaxableAmount, CGSTAmount, SGSTAmount, IGSTAmount, TotalAmount, Status FROM dbo.Invoices ORDER BY InvoiceID DESC",
        ["payments"] = "SELECT TOP (200) PaymentNumber, PaymentDate, PaymentMethod, Amount, Provider, GatewayRef, Status FROM dbo.Payments ORDER BY PaymentID DESC",
        ["receipts"] = "SELECT TOP (200) ReceiptNumber, ReceiptDate, ReceivedFrom, BillAmount, AmountReceived, BalanceDue FROM dbo.BillCumReceipts ORDER BY ReceiptID DESC",
        ["deliveries"] = "SELECT TOP (200) SalesOrderID, ShipToName, ShipToCity, ShipToState, CourierName, TrackingNumber, ShippedDate, DeliveredDate, Status FROM dbo.Deliveries ORDER BY DeliveryID DESC",
        ["transactions"] = "SELECT TOP (200) TransactionNumber, TransactionDate, TransactionType, Direction, Amount, ReferenceNumber, Remarks FROM dbo.Transactions ORDER BY TransactionID DESC",
        ["users"] = "SELECT TOP (200) u.UserID, u.UserName, u.FullName, u.Email, r.RoleName, u.IsActive, u.LastLoginDate FROM dbo.Users u JOIN dbo.Roles r ON r.RoleID = u.RoleID ORDER BY u.UserID DESC",
        ["roles"] = "SELECT TOP (200) RoleID, RoleName, Description, IsActive FROM dbo.Roles ORDER BY RoleID DESC"
    };

    public async Task<IEnumerable<object>> Handle(GetRecordsQuery q, CancellationToken ct)
    {
        if (!Lists.TryGetValue(q.Table, out var sql)) throw new NotFoundException("List not found.");
        await using var con = await db.OpenAsync(ct);
        return await con.QueryAsync(sql);
    }
}
