using OptimizeDatabaseUpdates.Models;

namespace OptimizeDatabaseUpdates.Repositories
{
    public interface IProductRepository
    {
        // 基础CRUD
        Task<Product?> GetByIdAsync(int id);
        Task<IEnumerable<Product>> GetAllAsync();

        // 各种更新策略
        Task<int> UpdateSingleAsync(Product product);
        Task<int> UpdateNaiveAsync(IEnumerable<Product> products);
        Task<int> UpdateWithDapperValuesAsync(IEnumerable<Product> products);
        Task<int> UpdateWithUnnestAsync(IEnumerable<Product> products);
        Task<int> UpdateWithUnnestBatchedAsync(IEnumerable<Product> products, int batchSize = 5000);

        // 条件批量更新
        Task<int> UpdateCategoryDiscountAsync(string category, decimal discountPercent);
        Task<int> UpdateByPriceRangeAsync(decimal minPrice, decimal maxPrice, decimal newPrice);

        // 重置测试数据
        Task ResetTestDataAsync();
    }
}
