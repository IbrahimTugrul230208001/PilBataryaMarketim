using ECommerceBatteryShop.DataAccess.Abstract;
using ECommerceBatteryShop.DataAccess.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ECommerceBatteryShop.DataAccess.Concrete
{
    public sealed class ProductRepository : IProductRepository
    {
        private readonly BatteryShopContext _ctx;
        private readonly ILogger<ProductRepository> _log;

        public ProductRepository(BatteryShopContext ctx, ILogger<ProductRepository> log)
        {
            _ctx = ctx;
            _log = log;
        }

        public async Task<(IReadOnlyList<Product> Items, int TotalCount)> GetMainPageProductsAsync(
            int page,
            int pageSize,
            decimal? minUsd = null,
            decimal? maxUsd = null,
            CancellationToken ct = default)
        {
            if (page <= 0) page = 1;
            if (pageSize <= 0) pageSize = 28;

            try
            {
                IQueryable<Product> query = _ctx.Products
                    .AsNoTracking()
                    .Include(p => p.Inventory)
                    .Include(p => p.Discounts)
                    .OrderBy(p => p.Id)
                    .ThenBy(p => p.Name);
                // tie-breaker to keep stable plans

                if (minUsd.HasValue)
                {
                    query = query.Where(p => p.Price >= minUsd.Value);
                }

                if (maxUsd.HasValue)
                {
                    query = query.Where(p => p.Price <= maxUsd.Value);
                }

                var totalCount = await query.CountAsync(ct);

                var items = await query
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize)
                    .ToListAsync(ct);

                return (items, totalCount);
            }
            catch (DbException dbEx)
            {
                _log.LogError(dbEx, "DB error while fetching main page products");
                return (Array.Empty<Product>(), 0);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Unexpected error while fetching main page products");
                throw; // don’t hide coding errors
            }
        }

        public async Task<Product?> GetProductAsync(int id, CancellationToken ct)
        {
            return await _ctx.Products
                .Include(p => p.Inventory)
                .Include(p => p.Discounts)
                .FirstOrDefaultAsync(p => p.Id == id, ct);
        }

        public async Task<Product?> GetProductByNameAsync(string name, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var normalized = name.Trim();
            return await _ctx.Products
                .Include(p => p.Inventory)
                .Include(p => p.Discounts)
                .FirstOrDefaultAsync(p => p.Name == normalized, ct);
        }

        public async Task<Product?> GetProductBySlugAsync(string slug, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(slug)) return null;
            var normalized = slug.Trim();
            return await _ctx.Products
                .Include(p => p.Inventory)
                .Include(p => p.Discounts)
                .FirstOrDefaultAsync(p => p.Slug == normalized, ct);
        }

        public async Task<(IReadOnlyList<Product> Items, int TotalCount)> ProductSearchResultAsync(
            string searchTerm,
            int page,
            int pageSize,
            decimal? minUsd = null,
            decimal? maxUsd = null,
            CancellationToken ct = default)
        {
            if (page <= 0) page = 1;
            if (pageSize <= 0) pageSize = 30;

            try
            {
                IQueryable<Product> query = _ctx.Products
                    .AsNoTracking()
                    .Include(p => p.Inventory)
                    .Include(p => p.Discounts);

                if (!string.IsNullOrWhiteSpace(searchTerm))
                {
                    var term = searchTerm.Trim().ToLowerInvariant();
                    query = query.Where(p => p.Name.ToLower().Contains(term));
                }

                if (minUsd.HasValue)
                {
                    query = query.Where(p => p.Price >= minUsd.Value);
                }

                if (maxUsd.HasValue)
                {
                    query = query.Where(p => p.Price <= maxUsd.Value);
                }

                query = query
                    .OrderBy(p => p.Name)
                    .ThenBy(p => p.Id);

                var totalCount = await query.CountAsync(ct);

                var items = await query
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize)
                    .ToListAsync(ct);

                return (items, totalCount);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "[ProductSearchResultAsync] searchTerm='{SearchTerm}' failed", searchTerm);
                throw; // rethrow so you see it in logs/middleware
            }
        }

        public async Task<List<(int Id, string Name, string Slug)>> ProductSearchPairsAsync(
            string searchTerm,
            CancellationToken ct = default)
        {
            var q = _ctx.Products.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                var term = searchTerm.Trim().ToLowerInvariant();
                q = q.Where(p => p.Name.ToLower().Contains(term));
            }

            var raw = await q
                .GroupBy(p => p.Name)
                .Select(g => new
                {
                    Id = g.Min(p => p.Id),
                    Name = g.Key,
                    Slug = g.OrderBy(p => p.Id).Select(p => p.Slug).FirstOrDefault() ?? ""
                })
                .OrderBy(x => x.Name)
                .Take(10)
                .ToListAsync(ct);

            return raw.Select(x => (x.Id, x.Name, x.Slug)).ToList();
        }

        public async Task<(IReadOnlyList<Product> Items, int TotalCount)> BringProductsByCategoryIdAsync(
            int categoryId,
            int page = 1,
            int pageSize = 24,
            decimal? minUsd = null,
            decimal? maxUsd = null,
            CancellationToken ct = default)
        {
            if (categoryId <= 0)
                return (Array.Empty<Product>(), 0);

            if (page <= 0) page = 1;
            if (pageSize <= 0) pageSize = 30;

            // Path-based hierarchy (no ParentCategoryId): include selected node and all descendants
            var rootPath = await _ctx.Categories
                .AsNoTracking()
                .Where(c => c.Id == categoryId)
                .Select(c => c.Path)
                .SingleOrDefaultAsync(ct);

            if (string.IsNullOrWhiteSpace(rootPath))
                return (Array.Empty<Product>(), 0);

            var categoryIds = await _ctx.Categories
                .AsNoTracking()
                .Where(c => c.Path.StartsWith(rootPath))
                .Select(c => c.Id)
                .ToListAsync(ct);

            var query = _ctx.Products
                .AsNoTracking()
                .Include(p => p.Inventory)
                .Include(p => p.Discounts)
                .Where(p => p.ProductCategories.Any(pc => categoryIds.Contains(pc.CategoryId)));

            if (minUsd.HasValue)
                query = query.Where(p => p.Price >= minUsd.Value);

            if (maxUsd.HasValue)
                query = query.Where(p => p.Price <= maxUsd.Value);

            query = query.OrderBy(p => p.Name).ThenBy(p => p.Id);

            var totalCount = await query.CountAsync(ct);

            var items = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            return (items, totalCount);
        }

        public async Task<List<Product>> GetLatestProductsAsync()
        {
            return await _ctx.Products
                .AsNoTracking()
                .Include(p => p.Inventory)
                .Include(p => p.Discounts)
                .OrderByDescending(p => p.Id)
                .Take(16)
                .ToListAsync();
        }

        public async Task<(IReadOnlyList<(Product Product, int SoldUnits)> Items, int TotalCount)> GetProductSalesAsync(
            string? search,
            int page,
            int pageSize,
            CancellationToken ct = default)
        {
            if (page <= 0) page = 1;
            if (pageSize <= 0) pageSize = 30;

            var itemsQuery = _ctx.Products
                .AsNoTracking()
                .Select(p => new
                {
                    Product = p,
                    SoldUnits = _ctx.OrderItems.Where(oi => oi.ProductId == p.Id).Sum(oi => (int?)oi.Quantity) ?? 0
                });

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                itemsQuery = itemsQuery.Where(x => x.Product.Name.ToLower().Contains(term));
            }

            var totalCount = await itemsQuery.CountAsync(ct);

            var pageItems = await itemsQuery
                .OrderByDescending(x => x.SoldUnits)
                .ThenBy(x => x.Product.Name)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            var result = pageItems
                .Select(x => (x.Product, x.SoldUnits))
                .ToList();

            return (result, totalCount);
        }

        public Task<bool> HasOrdersAsync(int productId, CancellationToken ct = default)
            => _ctx.OrderItems.AnyAsync(oi => oi.ProductId == productId, ct);

        public Task<bool> IsImageInUseAsync(string imageFileName, CancellationToken ct = default)
            => _ctx.Products.AnyAsync(p => p.ImageUrl == imageFileName, ct);

        public Task<bool> IsDocumentInUseAsync(string documentFileName, CancellationToken ct = default)
            => _ctx.Products.AnyAsync(p => p.DocumentUrl == documentFileName, ct);

        public async Task<bool> DeleteProductAsync(int productId, CancellationToken ct = default)
        {
            // Every dependent table is cleared explicitly instead of relying on ON DELETE CASCADE: the live schema
            // was built by hand and its foreign keys differ from the EF model (CartItems, Inventories and
            // ProductCategories are NO ACTION there). OrderItems are deliberately left alone, so their foreign key
            // makes the whole transaction fail if the product has been ordered.
            await using var transaction = await _ctx.Database.BeginTransactionAsync(ct);
            try
            {
                await _ctx.CartItems.Where(x => x.ProductId == productId).ExecuteDeleteAsync(ct);
                await _ctx.FavoriteListItems.Where(x => x.ProductId == productId).ExecuteDeleteAsync(ct);
                await _ctx.ProductCategories.Where(x => x.ProductId == productId).ExecuteDeleteAsync(ct);
                await _ctx.ProductDiscounts.Where(x => x.ProductId == productId).ExecuteDeleteAsync(ct);
                await _ctx.ProductSupplierLinks.Where(x => x.ProductId == productId).ExecuteDeleteAsync(ct);
                await _ctx.Inventories.Where(x => x.ProductId == productId).ExecuteDeleteAsync(ct);
                await _ctx.Products.Where(p => p.Id == productId).ExecuteDeleteAsync(ct);

                await transaction.CommitAsync(ct);
                return true;
            }
            catch (Exception ex) when (IsForeignKeyViolation(ex))
            {
                // Disposing the transaction rolls it back, so nothing above is kept.
                _log.LogWarning(ex, "Product {ProductId} was not deleted: still referenced (an order)", productId);
                return false;
            }
        }

        // ExecuteDelete surfaces the raw PostgresException; SaveChanges would wrap it in DbUpdateException.
        private static bool IsForeignKeyViolation(Exception ex)
            => (ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState
               == PostgresErrorCodes.ForeignKeyViolation;
    }
}
