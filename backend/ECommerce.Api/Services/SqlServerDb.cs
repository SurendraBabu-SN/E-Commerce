using System.Data.Common;
using ECommerce.Application.Common;
using Microsoft.Data.SqlClient;

namespace ECommerce.Api.Services;

public class SqlServerDb(IConfiguration config) : IDb
{
    private readonly string _connectionString = config.GetConnectionString("ECommerceDB")
        ?? throw new InvalidOperationException("Set ConnectionStrings:ECommerceDB in appsettings.json.");

    public async Task<DbConnection> OpenAsync(CancellationToken ct)
    {
        var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(ct);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
