using Microsoft.EntityFrameworkCore;
using OptimizeDatabaseUpdates.Data;
using OptimizeDatabaseUpdates.Models;
using System.Diagnostics;

namespace OptimizeDatabaseUpdates.Repositories
{
    public class EfCoreProductRepository(
        AppDbContext context,
        IProductRepository dapperRepository
        ) : IEfCoreProductRepository
    {
        public async Task<IEnumerable<Product>> GetAllAsync()
        {
            return await context.Products.ToListAsync();
        }

        public async Task<Product?> GetByIdAsync(int id)
        {
            return await context.Products.FindAsync(id);
        }

        public async Task ResetTestDataAsync()
        {
            await context.Database.ExecuteSqlRawAsync("SELECT reset_products_table()");
        }

        public async Task<int> UpdateByPriceRangeAsync(decimal minPrice, decimal maxPrice, decimal newPrice)
        {
            return await context.Products
                .Where(p => p.Price >= minPrice && p.Price <= maxPrice)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(p => p.Price, newPrice)
                    .SetProperty(p => p.LastUpdated, DateTime.UtcNow)
                );
        }

        public async Task<int> UpdateCategoryDiscountAsync(string category, decimal discountPercent)
        {
            return await context.Products
                .Where(p => p.Category == category && p.IsActive)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(p => p.DiscountPrice, p => p.Price * (1 - discountPercent / 100))
                    .SetProperty(p => p.LastUpdated, DateTime.UtcNow)
                );
        }

        public async Task<int> UpdateNaiveAsync(IEnumerable<Product> products)
        {
            var count = 0;
            foreach (var product in products)
            {
                count += await UpdateSingleAsync(product);
            }
            return count;
        }

        public async Task<int> UpdateSingleAsync(Product product)
        {
            var existing = await context.Products.FindAsync(product.Id);
            if (existing == null)
                return 0;

            context.Entry(existing).CurrentValues.SetValues(product);
            existing.LastUpdated = DateTime.UtcNow;

            return await context.SaveChangesAsync();
        }

        public Task<int> UpdateWithDapperValuesAsync(IEnumerable<Product> products)
        {
            return dapperRepository.UpdateWithDapperValuesAsync(products);
        }

        public async Task<int> UpdateWithEfCoreBatchingAsync(IEnumerable<Product> products)
        {
            var productList = products.ToList();

            foreach (var product in productList)
            {
                // 先加载实体到内存 (EF Core 需要追踪实体)
                var existing = await context.Products.FindAsync(product.Id);
                if (existing != null)
                {
                    // 更新属性
                    context.Entry(existing).CurrentValues.SetValues(product);
                    existing.LastUpdated = DateTime.UtcNow;
                }
            }

            return await context.SaveChangesAsync();
        }

        public async Task<int> UpdateWithEfCoreExecuteUpdateAsync(IEnumerable<Product> products)
        {
            var productList = products.ToList();
            var count = 0;

            foreach (var product in productList)
            {
                // ExecuteUpdate 直接生成 SQL UPDATE，无需加载实体
                count += await context.Products
                    .Where(p => p.Id == product.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(p => p.Name, product.Name)
                        .SetProperty(p => p.Category, product.Category)
                        .SetProperty(p => p.Price, product.Price)
                        .SetProperty(p => p.StockQuantity, product.StockQuantity)
                        .SetProperty(p => p.LastUpdated, DateTime.UtcNow)
                        .SetProperty(p => p.IsActive, product.IsActive)
                        .SetProperty(p => p.Description, product.Description)
                        .SetProperty(p => p.DiscountPrice, product.DiscountPrice)
                        .SetProperty(p => p.ReorderLevel, product.ReorderLevel)
                    );
            }

            return count;
        }

        public async Task<int> UpdateWithEfCoreRawSqlAsync(IEnumerable<Product> products)
        {
            // EF Core ExecuteSqlRawAsync 不支持 PostgreSQL 数组参数
            // 委托给 Dapper 实现以获得正确的数组支持
            return await dapperRepository.UpdateWithUnnestAsync(products);
        }

        public async Task<BulkUpdateResult> BulkUpdateProductsWithMapAsync(
            List<Product> updates,
            int batchSize = 1000)
        {
            var result = new BulkUpdateResult
            {
                TotalRecords = updates.Count
            };

            var stopwatch = Stopwatch.StartNew();

            try
            {
                var updateMap = updates.ToDictionary(u => u.Id);

                var productIds = updateMap.Keys.ToList();

                for (int i = 0; i < productIds.Count; i += batchSize)
                {
                    var batchIds = productIds.Skip(i).Take(batchSize).ToList();

                    var products = await context.Products
                        .Where(p => batchIds.Contains(p.Id))
                        .ToListAsync();

                    foreach (var product in products)
                    {
                        if (updateMap.TryGetValue(product.Id, out var update))
                        {
                            // 只更新有变化的字段
                            if (update.Name != null)
                                product.Name = update.Name;

                            if (update.Category != null)
                                product.Category = update.Category;

                            product.Price = update.Price;

                            product.StockQuantity = update.StockQuantity;

                            product.IsActive = update.IsActive;

                            if (update.Description != null)
                                product.Description = update.Description;

                            if (update.DiscountPrice.HasValue)
                                product.DiscountPrice = update.DiscountPrice.Value;

                            product.ReorderLevel = update.ReorderLevel;

                            product.LastUpdated = DateTime.UtcNow;
                        }
                    }

                    context.ChangeTracker.AutoDetectChangesEnabled = false;

                    // 保存当前批次
                    var savedCount = await context.SaveChangesAsync();
                    result.SuccessCount += savedCount;

                    // 清理追踪以释放内存
                    context.ChangeTracker.Clear();
                }
            }
            catch (Exception ex)
            {
                result.Errors.Add(ex.Message);
                result.FailedCount = result.TotalRecords - result.SuccessCount;
            }

            stopwatch.Stop();
            result.ElapsedTime = stopwatch.Elapsed;

            return result;
        }

        public Task<int> UpdateWithUnnestAsync(IEnumerable<Product> products)
        {
            return dapperRepository.UpdateWithUnnestAsync(products);
        }

        public async Task<int> UpdateWithUnnestBatchedAsync(IEnumerable<Product> products, int batchSize = 5000)
        {
            var productList = products.ToList();
            var totalUpdated = 0;

            for (int i = 0; i < productList.Count; i += batchSize)
            {
                var batch = productList.Skip(i).Take(batchSize);
                totalUpdated += await UpdateWithUnnestAsync(batch);
            }

            return totalUpdated;
        }
    }
}
