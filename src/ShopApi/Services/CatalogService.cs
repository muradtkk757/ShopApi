using Microsoft.EntityFrameworkCore;
using ShopApi.Data;
using ShopApi.DTOs;
using ShopApi.Exceptions;
using ShopApi.Models;

namespace ShopApi.Services;

public sealed class CatalogService(AppDbContext db)
{
    // ---------- Categories ----------
    private static CategoryResponse ToResponse(Category c) => new(c.Id, c.Name, c.Description);

    public async Task<IReadOnlyList<CategoryResponse>> ListCategoriesAsync(CancellationToken ct) =>
        (await db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct)).Select(ToResponse).ToList();

    public async Task<CategoryResponse> GetCategoryAsync(int id, CancellationToken ct) =>
        ToResponse(await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NotFoundException($"Category {id} was not found."));

    public async Task<CategoryResponse> CreateCategoryAsync(CategoryRequest r, CancellationToken ct)
    {
        var name = r.Name.Trim();
        if (await db.Categories.AnyAsync(c => c.Name.ToLower() == name.ToLower(), ct))
            throw new ConflictException($"Category '{name}' already exists.");
        var category = new Category { Name = name, Description = r.Description?.Trim() };
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);
        return ToResponse(category);
    }

    public async Task<CategoryResponse> UpdateCategoryAsync(int id, CategoryRequest r, CancellationToken ct)
    {
        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NotFoundException($"Category {id} was not found.");
        var name = r.Name.Trim();
        if (await db.Categories.AnyAsync(c => c.Id != id && c.Name.ToLower() == name.ToLower(), ct))
            throw new ConflictException($"Category '{name}' already exists.");
        category.Name = name;
        category.Description = r.Description?.Trim();
        await db.SaveChangesAsync(ct);
        return ToResponse(category);
    }

    public async Task DeleteCategoryAsync(int id, CancellationToken ct)
    {
        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NotFoundException($"Category {id} was not found.");
        if (await db.Products.AnyAsync(p => p.CategoryId == id, ct))
            throw new ConflictException("Category still has products and cannot be deleted.");
        db.Categories.Remove(category);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Products ----------
    private static ProductResponse ToResponse(Product p) =>
        new(p.Id, p.Name, p.Description, p.Price, p.Stock, p.IsActive, p.CategoryId,
            p.Category?.Name ?? string.Empty, p.CreatedAtUtc);

    public async Task<PagedResponse<ProductResponse>> ListProductsAsync(ProductListQuery q, bool isAdmin, CancellationToken ct)
    {
        var query = db.Products.AsNoTracking().Include(p => p.Category).AsQueryable();

        if (!isAdmin) query = query.Where(p => p.IsActive);
        if (q.CategoryId.HasValue) query = query.Where(p => p.CategoryId == q.CategoryId);
        if (q.MinPrice.HasValue) query = query.Where(p => p.Price >= q.MinPrice);
        if (q.MaxPrice.HasValue) query = query.Where(p => p.Price <= q.MaxPrice);
        if (q.InStock == true) query = query.Where(p => p.Stock > 0);
        if (q.InStock == false) query = query.Where(p => p.Stock == 0);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(s) || (p.Description != null && p.Description.ToLower().Contains(s)));
        }

        var desc = q.SortDir.Equals("desc", StringComparison.OrdinalIgnoreCase);
        query = q.SortBy.ToLowerInvariant() switch
        {
            "name" => desc ? query.OrderByDescending(p => p.Name) : query.OrderBy(p => p.Name),
            "price" => desc ? query.OrderByDescending(p => p.Price) : query.OrderBy(p => p.Price),
            _ => desc ? query.OrderByDescending(p => p.CreatedAtUtc) : query.OrderBy(p => p.CreatedAtUtc)
        };
        query = ((IOrderedQueryable<Product>)query).ThenBy(p => p.Id);

        var total = await query.CountAsync(ct);
        var items = await query.Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToListAsync(ct);
        return new PagedResponse<ProductResponse>(items.Select(ToResponse).ToList(), q.Page, q.PageSize, total);
    }

    public async Task<ProductResponse> GetProductAsync(int id, bool isAdmin, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking().Include(p => p.Category).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null || (!product.IsActive && !isAdmin))
            throw new NotFoundException($"Product {id} was not found.");
        return ToResponse(product);
    }

    public async Task<ProductResponse> CreateProductAsync(ProductRequest r, CancellationToken ct)
    {
        await EnsureCategoryAsync(r.CategoryId, ct);
        var product = new Product
        {
            Name = r.Name.Trim(), Description = r.Description?.Trim(), Price = r.Price,
            Stock = r.Stock, CategoryId = r.CategoryId, IsActive = r.IsActive
        };
        db.Products.Add(product);
        await db.SaveChangesAsync(ct);
        return await GetProductAsync(product.Id, true, ct);
    }

    public async Task<ProductResponse> UpdateProductAsync(int id, ProductRequest r, CancellationToken ct)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException($"Product {id} was not found.");
        await EnsureCategoryAsync(r.CategoryId, ct);
        product.Name = r.Name.Trim();
        product.Description = r.Description?.Trim();
        product.Price = r.Price;
        product.Stock = r.Stock;
        product.CategoryId = r.CategoryId;
        product.IsActive = r.IsActive;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("The product stock changed concurrently. Reload and try again.");
        }
        return await GetProductAsync(id, true, ct);
    }

    /// <summary>Hard-deletes unused products; products that appear in orders are deactivated to keep history intact.</summary>
    public async Task DeleteProductAsync(int id, CancellationToken ct)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException($"Product {id} was not found.");
        if (await db.OrderItems.AnyAsync(i => i.ProductId == id, ct)) product.IsActive = false;
        else db.Products.Remove(product);
        await db.SaveChangesAsync(ct);
    }

    private async Task EnsureCategoryAsync(int categoryId, CancellationToken ct)
    {
        if (!await db.Categories.AnyAsync(c => c.Id == categoryId, ct))
            throw new BadRequestException($"Category {categoryId} does not exist.");
    }
}
