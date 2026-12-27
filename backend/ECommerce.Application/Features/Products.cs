using Dapper;
using ECommerce.Application.Common;
using ECommerce.Application.Cqrs;

namespace ECommerce.Application.Features;

public class ProductDto
{
    public int ProductId { get; set; }
    public string Sku { get; set; } = "";
    public string ProductName { get; set; } = "";
    public string Category { get; set; } = "";
    public string? Description { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal GstPercent { get; set; }
    public int StockQuantity { get; set; }
}

/// <summary>Staff also see the cost price. Customers never do.</summary>
public class StaffProductDto : ProductDto
{
    public int SupplierId { get; set; }
    public string? HsnCode { get; set; }
    public decimal CostPrice { get; set; }
    public int ReorderLevel { get; set; }
    public bool IsActive { get; set; }
}

// ---------- QUERY: products in the shop ----------
public record GetProductsQuery(string? Search, string? Category) : IQuery<IEnumerable<ProductDto>>;

public class GetProductsHandler(IDb db) : IQueryHandler<GetProductsQuery, IEnumerable<ProductDto>>
{
    public async Task<IEnumerable<ProductDto>> Handle(GetProductsQuery q, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        return await con.QueryAsync<ProductDto>(
            """
            SELECT ProductID, SKU, ProductName, Category, Description, SellingPrice, GSTPercent, StockQuantity
            FROM dbo.Products
            WHERE IsActive = 1
              AND (@Search IS NULL OR ProductName LIKE @Search OR Category LIKE @Search)
              AND (@Category IS NULL OR Category = @Category)
            ORDER BY ProductName
            """,
            new
            {
                Search = string.IsNullOrWhiteSpace(q.Search) ? null : $"%{q.Search.Trim()}%",
                Category = string.IsNullOrWhiteSpace(q.Category) ? null : q.Category
            });
    }
}

// ---------- QUERY: all products, for staff ----------
public record GetStaffProductsQuery : IQuery<IEnumerable<StaffProductDto>>;

public class GetStaffProductsHandler(IDb db) : IQueryHandler<GetStaffProductsQuery, IEnumerable<StaffProductDto>>
{
    public async Task<IEnumerable<StaffProductDto>> Handle(GetStaffProductsQuery q, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        return await con.QueryAsync<StaffProductDto>(
            """
            SELECT ProductID, SupplierID, SKU, ProductName, Category, Description, HSNCode, CostPrice, SellingPrice,
                   GSTPercent, StockQuantity, ReorderLevel, IsActive
            FROM dbo.Products ORDER BY ProductID
            """);
    }
}

// ---------- COMMAND: add or change a product ----------
// Stock is not here on purpose. It changes only through purchases, sales and returns.
public record SaveProductCommand(int ProductId, int SupplierId, string Sku, string ProductName, string Category, string? Description,
    string? HsnCode, decimal CostPrice, decimal SellingPrice, decimal GstPercent, int ReorderLevel, bool IsActive) : ICommand<int>, IValidate
{
    public IEnumerable<string> Validate()
    {
        if (string.IsNullOrWhiteSpace(Sku) || Sku.Length > 30) yield return "Enter a product code (SKU).";
        if (string.IsNullOrWhiteSpace(ProductName) || ProductName.Length > 150) yield return "Enter the product name.";
        if (string.IsNullOrWhiteSpace(Category) || Category.Length > 80) yield return "Enter the category.";
        if (Description?.Length > 500) yield return "Description is too long.";
        if (HsnCode?.Length > 8) yield return "HSN code can have up to 8 numbers.";
        if (CostPrice < 0 || SellingPrice <= 0) yield return "Enter correct prices.";
        if (GstPercent is < 0 or > 100) yield return "GST must be between 0 and 100.";
        if (ReorderLevel < 0) yield return "Reorder level cannot be negative.";
    }
}

public class SaveProductHandler(IDb db) : ICommandHandler<SaveProductCommand, int>
{
    public async Task<int> Handle(SaveProductCommand c, CancellationToken ct)
    {
        await using var con = await db.OpenAsync(ct);
        if (await con.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Suppliers WHERE SupplierID = @SupplierId", c) == 0)
            throw new RuleException("Choose a supplier.");
        if (await con.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Products WHERE SKU = @Sku AND ProductID <> @ProductId", c) > 0)
            throw new RuleException("Another product already uses this SKU.");

        if (c.ProductId == 0)
            return await con.QuerySingleAsync<int>(
                """
                INSERT INTO dbo.Products (SupplierID, SKU, ProductName, Category, Description, HSNCode, CostPrice, SellingPrice, GSTPercent, ReorderLevel, IsActive)
                VALUES (@SupplierId, @Sku, @ProductName, @Category, @Description, @HsnCode, @CostPrice, @SellingPrice, @GstPercent, @ReorderLevel, @IsActive);
                SELECT CAST(SCOPE_IDENTITY() AS INT);
                """, c);

        var rows = await con.ExecuteAsync(
            """
            UPDATE dbo.Products
            SET SupplierID = @SupplierId, SKU = @Sku, ProductName = @ProductName, Category = @Category, Description = @Description,
                HSNCode = @HsnCode, CostPrice = @CostPrice, SellingPrice = @SellingPrice, GSTPercent = @GstPercent,
                ReorderLevel = @ReorderLevel, IsActive = @IsActive
            WHERE ProductID = @ProductId
            """, c);
        return rows == 1 ? c.ProductId : throw new NotFoundException("Product not found.");
    }
}
