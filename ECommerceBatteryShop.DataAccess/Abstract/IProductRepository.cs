using ECommerceBatteryShop.DataAccess.Entities;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ECommerceBatteryShop.DataAccess.Abstract
{
    public interface IProductRepository
    {
        Task<(IReadOnlyList<Product> Items, int TotalCount)> GetMainPageProductsAsync(
            int page,
            int pageSize,
            decimal? minUsd = null,
            decimal? maxUsd = null,
            CancellationToken ct = default);

        Task<Product?> GetProductAsync(int id, CancellationToken ct);
        Task<Product?> GetProductByNameAsync(string name, CancellationToken ct);
        Task<Product?> GetProductBySlugAsync(string slug, CancellationToken ct);

        Task<(IReadOnlyList<Product> Items, int TotalCount)> ProductSearchResultAsync(
            string searchTerm,
            int page,
            int pageSize,
            decimal? minUsd = null,
            decimal? maxUsd = null,
            CancellationToken ct = default);

        Task<List<(int Id, string Name, string Slug)>> ProductSearchPairsAsync(string searchTerm,
            CancellationToken ct = default);

        Task<(IReadOnlyList<Product> Items, int TotalCount)> BringProductsByCategoryIdAsync(
            int categoryId,
            int page = 1,
            int pageSize = 24,
            decimal? minUsd = null,
            decimal? maxUsd = null,
            CancellationToken ct = default);

        Task<List<Product>> GetLatestProductsAsync();

        // NEW: product sales aggregation for admin analytics
        Task<(IReadOnlyList<(Product Product, int SoldUnits)> Items, int TotalCount)> GetProductSalesAsync(
            string? search,
            int page,
            int pageSize,
            CancellationToken ct = default);

        /// <summary>True if any order line references the product.</summary>
        Task<bool> HasOrdersAsync(int productId, CancellationToken ct = default);

        /// <summary>True if any product uses this image file name (several products may share one image).</summary>
        Task<bool> IsImageInUseAsync(string imageFileName, CancellationToken ct = default);

        /// <summary>True if any product uses this document file name.</summary>
        Task<bool> IsDocumentInUseAsync(string documentFileName, CancellationToken ct = default);

        /// <summary>
        /// Deletes the product with its own rows (stock, categories, discounts, supplier links) and removes it from
        /// customers' carts and favorites, all in one transaction. Order lines are never touched: returns false
        /// when the database refuses because an order references the product.
        /// </summary>
        Task<bool> DeleteProductAsync(int productId, CancellationToken ct = default);
    }
}
