using System.Data.Common;
using Dapper;

namespace ECommerce.Application.Common;

/// <summary>A business rule was broken. The API returns 400 with this message.</summary>
public class RuleException(string message) : Exception(message);

/// <summary>The record does not exist, or it belongs to someone else. The API returns 404.</summary>
public class NotFoundException(string message) : Exception(message);

public interface IDb
{
    Task<DbConnection> OpenAsync(CancellationToken ct);
}

public class ShopOptions
{
    /// <summary>Delivery inside this state = CGST + SGST. Any other state = IGST.</summary>
    public string SellerState { get; set; } = "Karnataka";
    public int ReturnDays { get; set; } = 7;
    /// <summary>An online order that is not paid in this time is cancelled and its stock is put back.</summary>
    public int UnpaidOrderMinutes { get; set; } = 30;
}

public static class DocNumber
{
    /// <summary>
    /// Gives the next number, for example SO-2026-0006. It must run inside a transaction:
    /// if the order fails, the number is given back, so there are no gaps.
    /// </summary>
    public static async Task<string> NextAsync(DbConnection con, DbTransaction tx, string docType)
    {
        await con.ExecuteAsync("UPDATE dbo.DocumentNumbers SET LastNumber = LastNumber + 1 WHERE DocType = @docType", new { docType }, tx);
        var number = await con.QuerySingleAsync<int>("SELECT LastNumber FROM dbo.DocumentNumbers WHERE DocType = @docType", new { docType }, tx);
        return $"{docType}-{DateTime.Now.Year}-{number:D4}";
    }
}

public static class Money
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
