using System.Net.Mail;
using Dapper;
using ECommerce.Application.Common;
using ECommerce.Application.Cqrs;
using Microsoft.AspNetCore.Identity;

namespace ECommerce.Application.Features;

public class UserInfo
{
    public int UserId { get; set; }
    public string FullName { get; set; } = "";
    public string RoleName { get; set; } = "";
}

// ---------- COMMAND: create a customer account ----------
public record RegisterCommand(string FullName, string Email, string Phone, string Password,
    string AddressLine, string City, string StateName, string PinCode) : ICommand<UserInfo>, IValidate
{
    public IEnumerable<string> Validate()
    {
        if (string.IsNullOrWhiteSpace(FullName) || FullName.Length > 100) yield return "Enter your name.";
        if (Email is null || Email.Length > 50 || !MailAddress.TryCreate(Email, out _)) yield return "Enter a correct email (up to 50 letters).";
        if (Password is null || Password.Length is < 8 or > 100) yield return "Password needs at least 8 characters.";
        foreach (var error in Address.Check(Phone, AddressLine, City, StateName, PinCode)) yield return error;
    }
}

public static class Address
{
    public static IEnumerable<string> Check(string? phone, string? line, string? city, string? state, string? pin)
    {
        if (phone is null || phone.Length is < 10 or > 15 || !phone.All(c => char.IsAsciiDigit(c) || c == '+')) yield return "Enter a correct phone number.";
        if (string.IsNullOrWhiteSpace(line) || line.Length > 250) yield return "Enter the address.";
        if (string.IsNullOrWhiteSpace(city) || city.Length > 80) yield return "Enter the city.";
        if (string.IsNullOrWhiteSpace(state) || state.Length > 80) yield return "Choose the state.";
        if (pin is null || pin.Length != 6 || !pin.All(char.IsAsciiDigit)) yield return "PIN code must be 6 numbers.";
    }
}

public class RegisterHandler(IDb db, IPasswordHasher<UserInfo> hasher) : ICommandHandler<RegisterCommand, UserInfo>
{
    public async Task<UserInfo> Handle(RegisterCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        await using var tx = await con.BeginTransactionAsync(ct);

        var email = c.Email.Trim().ToLowerInvariant();
        if (await con.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Users WHERE Email = @email OR UserName = @email", new { email }, tx) > 0)
            throw new RuleException("This email already has an account. Please log in.");

        var user = new UserInfo { FullName = c.FullName.Trim(), RoleName = "Customer" };
        user.UserId = await con.QuerySingleAsync<int>(
            """
            INSERT INTO dbo.Users (RoleID, UserName, Email, PasswordHash, FullName, Phone)
            SELECT RoleID, @email, @email, @Hash, @FullName, @Phone FROM dbo.Roles WHERE RoleName = 'Customer';
            SELECT CAST(SCOPE_IDENTITY() AS INT);
            """, new { email, Hash = hasher.HashPassword(user, c.Password), user.FullName, c.Phone }, tx);

        await con.ExecuteAsync(
            """
            INSERT INTO dbo.Customers (UserID, CustomerName, Email, Phone, AddressLine, City, StateName, PinCode)
            VALUES (@UserId, @FullName, @email, @Phone, @AddressLine, @City, @StateName, @PinCode)
            """, new { user.UserId, user.FullName, email, c.Phone, c.AddressLine, c.City, c.StateName, c.PinCode }, tx);

        await tx.CommitAsync(ct);
        return user;
    }
}

// ---------- COMMAND: log in ----------
public record LoginCommand(string Login, string Password) : ICommand<UserInfo>;

public class LoginHandler(IDb db, IPasswordHasher<UserInfo> hasher) : ICommandHandler<LoginCommand, UserInfo>
{
    private class Row : UserInfo { public string PasswordHash { get; set; } = ""; }

    public async Task<UserInfo> Handle(LoginCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        var user = await con.QueryFirstOrDefaultAsync<Row>(
            """
            SELECT u.UserID, u.FullName, u.PasswordHash, r.RoleName
            FROM dbo.Users u JOIN dbo.Roles r ON r.RoleID = u.RoleID
            WHERE (u.Email = @Login OR u.UserName = @Login) AND u.IsActive = 1
            """, new { Login = (c.Login ?? "").Trim() });

        // The sample rows hold text like SAMPLE_HASH_1. That is not a real hash, so it can never log in.
        if (user is null || user.PasswordHash.StartsWith("SAMPLE_HASH") ||
            hasher.VerifyHashedPassword(user, user.PasswordHash, c.Password ?? "") == PasswordVerificationResult.Failed)
            throw new RuleException("Email or password is wrong.");

        await con.ExecuteAsync("UPDATE dbo.Users SET LastLoginDate = SYSDATETIME() WHERE UserID = @UserId", new { user.UserId });
        return new UserInfo { UserId = user.UserId, FullName = user.FullName, RoleName = user.RoleName };
    }
}

// ---------- QUERY: saved address, used to fill the checkout form ----------
public record GetMyAddressQuery(int UserId) : IQuery<AddressDto?>;

public class AddressDto
{
    public string CustomerName { get; set; } = "";
    public string Phone { get; set; } = "";
    public string AddressLine { get; set; } = "";
    public string City { get; set; } = "";
    public string StateName { get; set; } = "";
    public string PinCode { get; set; } = "";
}

public class GetMyAddressHandler(IDb db) : IQueryHandler<GetMyAddressQuery, AddressDto?>
{
    public async Task<AddressDto?> Handle(GetMyAddressQuery q, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        return await con.QueryFirstOrDefaultAsync<AddressDto>(
            "SELECT CustomerName, Phone, AddressLine, City, StateName, PinCode FROM dbo.Customers WHERE UserID = @UserId", new { q.UserId });
    }
}
