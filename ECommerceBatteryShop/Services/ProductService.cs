using ECommerceBatteryShop.DataAccess.Abstract;

namespace ECommerceBatteryShop.Services
{
    public enum ProductDeleteResult
    {
        Deleted,
        NotFound,
        HasOrders
    }

    public interface IProductService
    {
        /// <summary>
        /// Permanently deletes a product, but only if it has never been ordered: a sold product is part of order
        /// history and must stay. Wrongly entered or test products can be deleted.
        /// </summary>
        Task<ProductDeleteResult> DeleteAsync(int productId, CancellationToken ct = default);
    }

    public class ProductService : IProductService
    {
        private readonly IProductRepository _products;
        private readonly IWebHostEnvironment _environment;
        private readonly ILogger<ProductService> _log;

        public ProductService(IProductRepository products, IWebHostEnvironment environment,
            ILogger<ProductService> log)
        {
            _products = products;
            _environment = environment;
            _log = log;
        }

        public async Task<ProductDeleteResult> DeleteAsync(int productId, CancellationToken ct = default)
        {
            var product = await _products.GetProductAsync(productId, ct);
            if (product is null)
                return ProductDeleteResult.NotFound;

            // Checked up front for a clear answer; the OrderItems foreign key is what actually guarantees it
            // (it also covers an order placed between this check and the delete).
            if (await _products.HasOrdersAsync(productId, ct))
                return ProductDeleteResult.HasOrders;

            if (!await _products.DeleteProductAsync(productId, ct))
                return ProductDeleteResult.HasOrders;

            _log.LogInformation("Product {ProductId} ({ProductName}) deleted", product.Id, product.Name);

            // Files go only after the database commit, and only when no other product still uses them.
            // Existing images live in img/Products (+ thumbs); the admin upload currently saves to img/.
            var webRoot = _environment.WebRootPath ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(product.ImageUrl) && !await _products.IsImageInUseAsync(product.ImageUrl, ct))
            {
                DeleteFile(product.ImageUrl,
                    Path.Combine(webRoot, "img", "Products"),
                    Path.Combine(webRoot, "img", "Products", "thumbs"),
                    Path.Combine(webRoot, "img"));
            }

            if (!string.IsNullOrWhiteSpace(product.DocumentUrl) &&
                !await _products.IsDocumentInUseAsync(product.DocumentUrl, ct))
            {
                DeleteFile(product.DocumentUrl, Path.Combine(webRoot, "doc"));
            }

            return ProductDeleteResult.Deleted;
        }

        private void DeleteFile(string fileName, params string[] folders)
        {
            // Accept a bare file name only, so a stored value can never point outside these folders.
            if (Path.GetFileName(fileName) != fileName)
            {
                _log.LogWarning("Skipped deleting file with unexpected name {FileName}", fileName);
                return;
            }

            foreach (var folder in folders)
            {
                var path = Path.Combine(folder, fileName);
                try
                {
                    if (File.Exists(path))
                        File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The product is already gone; a leftover file is only wasted space.
                    _log.LogWarning(ex, "Could not delete file {Path}", path);
                }
            }
        }
    }
}
