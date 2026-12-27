using Dapper;
using ECommerce.Application.Common;
using ECommerce.Application.Cqrs;
using ECommerce.Application.Features;
using Microsoft.AspNetCore.Identity;

namespace ECommerce.Api.Services;

/// <summary>Every minute, cancels online orders that nobody paid for and puts the stock back.</summary>
public class UnpaidOrderCleaner(IServiceScopeFactory scopes, ILogger<UnpaidOrderCleaner> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var count = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new CancelUnpaidOrdersCommand(), ct);
                if (count > 0) log.LogInformation("{Count} unpaid orders were cancelled", count);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Could not clean unpaid orders");
            }
        }
    }
}

/// <summary>
/// DEVELOPMENT ONLY. The sample users in the SQL script have no real password.
/// This gives them the one written in appsettings.Development.json.
/// </summary>
public static class DevSetup
{
    public static async Task SetSamplePasswordsAsync(IServiceProvider services, IConfiguration config)
    {
        var password = config["DevSamplePassword"];
        if (string.IsNullOrEmpty(password)) return;
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("DevSetup");
        try
        {
            var hasher = services.GetRequiredService<IPasswordHasher<UserInfo>>();
            await using var con = await services.GetRequiredService<IDb>().OpenAsync(default);
            foreach (var id in await con.QueryAsync<int>("SELECT UserID FROM dbo.Users WHERE PasswordHash LIKE 'SAMPLE_HASH%'"))
                await con.ExecuteAsync("UPDATE dbo.Users SET PasswordHash = @hash WHERE UserID = @id",
                    new { id, hash = hasher.HashPassword(new UserInfo(), password) });
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Cannot use the database. Check the connection string and run both SQL scripts.");
        }
    }
}
