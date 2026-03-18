using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OptimizeDatabaseUpdates.Models;

namespace OptimizeDatabaseUpdates.Data
{
    public class AppDbContext: DbContext
    {
        private readonly BulkUpdateConfiguration _config;

        public AppDbContext(
            DbContextOptions<AppDbContext> options,
            BulkUpdateConfiguration config): base(options)
        {
            _config = config;
        }

        public DbSet<Product> Products { get; set; }
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Product>(entity =>
            {
                entity.ToTable("products");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.Category).HasColumnName("category");
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.StockQuantity).HasColumnName("stock_quantity");
                entity.Property(e => e.LastUpdated).HasColumnName("last_updated");
                entity.Property(e => e.IsActive).HasColumnName("is_active");
                entity.Property(e => e.Description).HasColumnName("description");
                entity.Property(e => e.DiscountPrice).HasColumnName("discount_price");
                entity.Property(e => e.ReorderLevel).HasColumnName("reorder_level");
            });
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            if (!optionsBuilder.IsConfigured)
            {
                var connectionString = "Host=localhost;Database=BulkUpdateDemo;Username=postgres;Password=postgres";

                optionsBuilder.UseNpgsql(connectionString, npgsqlOptions =>
                {
                    // 关键配置：批量更新设置
                    npgsqlOptions.MinBatchSize(_config.MinBatchSize);
                    npgsqlOptions.MaxBatchSize(_config.MaxBatchSize);
                    npgsqlOptions.CommandTimeout(_config.CommandTimeout);

                    if (_config.UseRetryOnFailure)
                    {
                        npgsqlOptions.EnableRetryOnFailure(
                            _config.RetryCount,
                            TimeSpan.FromSeconds(5),
                            null);
                    }

                    // 性能优化配置
                    npgsqlOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery);
                });

                // 调试配置
#if DEBUG
                optionsBuilder
                    .EnableSensitiveDataLogging()
                    .EnableDetailedErrors()
                    .LogTo(Console.WriteLine, LogLevel.Information);
#endif
            }
        }
    }
}
