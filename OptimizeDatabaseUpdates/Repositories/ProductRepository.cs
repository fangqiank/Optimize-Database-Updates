using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;
using OptimizeDatabaseUpdates.Models;

namespace OptimizeDatabaseUpdates.Repositories
{
    public class ProductRepository : IProductRepository
    {
        private readonly string _connectionString;

        public ProductRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("PostgresConnection")
                ?? throw new InvalidOperationException("Connection string not found");
        }
        private NpgsqlConnection CreateConnection() => new(_connectionString);

        public async Task<IEnumerable<Product>> GetAllAsync()
        {
            using var connection = CreateConnection();

            return await connection.QueryAsync<Product>("SELECT * FROM products");
        }

        public async Task<Product?> GetByIdAsync(int id)
        {
            using var connection = CreateConnection();

            return await connection.QueryFirstOrDefaultAsync<Product>(
            "SELECT * FROM products WHERE id = @Id",
            new { Id = id });
        }

        // 重置测试数据
        public async Task ResetTestDataAsync()
        {
            using var connection = CreateConnection();

            await connection.ExecuteAsync("SELECT reset_products_table()");
        }

        // 📊 方法7：条件批量更新（按价格范围）
        public async Task<int> UpdateByPriceRangeAsync(
            decimal minPrice,
            decimal maxPrice,
            decimal newPrice)
        {
            using var connection = CreateConnection();

            var sql = @"
                        UPDATE products
                        SET
                            price = @NewPrice,
                            last_updated = CURRENT_TIMESTAMP
                        WHERE price BETWEEN @MinPrice AND @MaxPrice";

            return await connection.ExecuteAsync(sql, new
            {
                MinPrice = minPrice,
                MaxPrice = maxPrice,
                NewPrice = newPrice
            });
        }

        // 📊 方法6：条件批量更新（按类别打折）
        public async Task<int> UpdateCategoryDiscountAsync(string category, decimal discountPercent)
        {
            using var connection = CreateConnection();

            var sql = @"
                UPDATE products
                SET
                    discount_price = price * (1 - @DiscountPercent / 100),
                    last_updated = CURRENT_TIMESTAMP
                WHERE category = @Category
                    AND is_active = true";

            return await connection.ExecuteAsync(sql, new
            {
                Category = category,
                DiscountPercent = discountPercent
            });
        }

        // ❌ 方法2：循环单条更新（最差批量性能）
        public async Task<int> UpdateNaiveAsync(IEnumerable<Product> products)
        {
            var count = 0;
            using var connection = CreateConnection();

            foreach (var product in products)
            {
                count += await UpdateSingleAsync(product);
            }

            return count;
        }

        // ❌ 方法1：单条更新（最差性能）
        public async Task<int> UpdateSingleAsync(Product product)
        {
            using var connection = CreateConnection();
            var sql = @"
                        UPDATE products 
                        SET name = @Name,
                            category = @Category,
                            price = @Price,
                            stock_quantity = @StockQuantity,
                            last_updated = CURRENT_TIMESTAMP,
                            is_active = @IsActive,
                            description = @Description,
                            discount_price = @DiscountPrice,
                            reorder_level = @ReorderLevel
                        WHERE id = @Id
                     ";

            return await connection.ExecuteAsync(sql, product);
        }

        // ✅ 方法3：Dapper VALUES 构造器
        public async Task<int> UpdateWithDapperValuesAsync(IEnumerable<Product> products)
        {
            var productList = products.ToList();
            if (!productList.Any()) 
                return 0;

            using var connection = CreateConnection();

            var values = new List<string>();
            var parameters = new DynamicParameters();

            for(int i = 0; i < productList.Count; i++)
            {
                var product = productList[i];

                values.Add($"(@Id{i}, @Name{i}, @Category{i}, @Price{i}, @StockQuantity{i}, @IsActive{i}, @Description{i}, @DiscountPrice{i}, @ReorderLevel{i})");

                parameters.Add($"Id{i}", product.Id);
                parameters.Add($"Name{i}", product.Name);
                parameters.Add($"Category{i}", product.Category);
                parameters.Add($"Price{i}", product.Price);
                parameters.Add($"StockQuantity{i}", product.StockQuantity);
                parameters.Add($"IsActive{i}", product.IsActive);
                parameters.Add($"Description{i}", product.Description);
                parameters.Add($"DiscountPrice{i}", product.DiscountPrice);
                parameters.Add($"ReorderLevel{i}", product.ReorderLevel);
            }

            var sql = $@"
                        UPDATE products
                        SET
                            name = data.name,
                            category = data.category,
                            price = data.price,
                            stock_quantity = data.stock_quantity,
                            last_updated = CURRENT_TIMESTAMP,
                            is_active = data.is_active,
                            description = data.description,
                            discount_price = data.discount_price,
                            reorder_level = data.reorder_level
                        FROM (VALUES {string.Join(", ", values)})
                        AS data(
                            id, name, category, price, stock_quantity,
                            is_active, description, discount_price, reorder_level
                        )
                        WHERE products.id = data.id";

            return await connection.ExecuteAsync(sql, parameters);
        }

        // 🚀 方法4：PostgreSQL UNNEST（最优性能）
        public async Task<int> UpdateWithUnnestAsync(IEnumerable<Product> products)
        {
            var productList = products.ToList();
            if (!productList.Any()) 
                return 0;

            using var connection = CreateConnection();

            var sql = @"
                        UPDATE products 
                        SET 
                            name = data.name,
                            category = data.category,
                            price = data.price,
                            stock_quantity = data.stock_quantity,
                            last_updated = CURRENT_TIMESTAMP,
                            is_active = data.is_active,
                            description = data.description,
                            discount_price = data.discount_price,
                            reorder_level = data.reorder_level
                        FROM UNNEST(
                            @Ids,
                            @Names,
                            @Categories,
                            @Prices,
                            @StockQuantities,
                            @IsActives,
                            @Descriptions,
                            @DiscountPrices,
                            @ReorderLevels
                        ) AS data(
                            id, name, category, price, stock_quantity,
                            is_active, description, discount_price, reorder_level
                        )
                        WHERE products.id = data.id
                ";

            return await connection.ExecuteAsync(sql, new
            {
                Ids = productList.Select(p => p.Id).ToArray(),
                Names = productList.Select(p => p.Name).ToArray(),
                Categories = productList.Select(p => p.Category).ToArray(),
                Prices = productList.Select(p => p.Price).ToArray(),
                StockQuantities = productList.Select(p => p.StockQuantity).ToArray(),
                IsActives = productList.Select(p => p.IsActive).ToArray(),
                Descriptions = productList.Select(p => p.Description).ToArray(),
                DiscountPrices = productList.Select(p => p.DiscountPrice).ToArray(),
                ReorderLevels = productList.Select(p => p.ReorderLevel).ToArray()
            });
        }

        // 🚀 方法5：带批处理的UNNEST（处理超大批量）
        public async Task<int> UpdateWithUnnestBatchedAsync(IEnumerable<Product> products, int batchSize = 5000)
        {
            var productList = products.ToList();
            var totalUpdated = 0;

            // 分批处理
            for (int i = 0; i < productList.Count; i += batchSize)
            {
                var batch = productList.Skip(i).Take(batchSize);
                totalUpdated += await UpdateWithUnnestAsync(batch);
            }

            return totalUpdated;
        }
    }
}
