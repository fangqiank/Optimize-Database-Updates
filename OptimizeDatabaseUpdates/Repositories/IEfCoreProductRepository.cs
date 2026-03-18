using OptimizeDatabaseUpdates.Models;

namespace OptimizeDatabaseUpdates.Repositories
{
    public interface IEfCoreProductRepository: IProductRepository
    {
        Task<int> UpdateWithEfCoreBatchingAsync(IEnumerable<Product> products);
        Task<int> UpdateWithEfCoreRawSqlAsync(IEnumerable<Product> products);
        Task<int> UpdateWithEfCoreExecuteUpdateAsync(IEnumerable<Product> products);
        Task<BulkUpdateResult> BulkUpdateProductsWithMapAsync(List<Product> updates, int batchSize = 1000);
    }
}
