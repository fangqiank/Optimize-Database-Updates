using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Text.Json;

namespace OptimizeDatabaseUpdates.Services
{
    public class PerformanceMonitor
    {
        private readonly string _connectionString;
        private readonly ILogger<PerformanceMonitor> _logger;

        public PerformanceMonitor(IConfiguration configuration, ILogger<PerformanceMonitor> logger)
        {
            _connectionString = configuration.GetConnectionString("PostgresConnection")
                ?? throw new InvalidOperationException("Connection string not found");
            _logger = logger;
        }

        private NpgsqlConnection CreateConnection() => new(_connectionString);

        // 分析单个查询的执行计划
        public async Task<QueryAnalysis> AnalyzeQueryAsync(string query)
        {
            using var connection = CreateConnection();

            // 确保有权限查看执行计划
            await connection.ExecuteAsync("CREATE EXTENSION IF NOT EXISTS pg_stat_statements;");

            var analysis = new QueryAnalysis
            {
                Query = query
            };

            try
            {
                // 获取执行计划 (ANALYZE, BUFFERS)
                var explainResult = await connection.QueryAsync<string>(
                    $"EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) {query}");

                var explainJson = string.Join("", explainResult);
                var plan = JsonSerializer.Deserialize<List<ExplainPlan>>(explainJson);

                if (plan?.FirstOrDefault()?.Plan != null)
                {
                    var firstPlan = plan.First();
                    var node = firstPlan.Plan!;
                    analysis.ExecutionTimeMs = firstPlan.ExecutionTime;
                    analysis.PlanningTimeMs = firstPlan.PlanningTime;
                    analysis.RowsScanned = (long?)node.PlanRows ?? 0;
                    analysis.UsedIndex = node.NodeType?.Contains("Index") ?? false;

                    // 生成简化的执行计划描述
                    analysis.SummaryPlan = GenerateSummaryPlan(node);
                }

                // 获取查询的统计信息
                var stats = await connection.QueryFirstOrDefaultAsync<QueryStats>(@"
                SELECT 
                    calls,
                    total_exec_time / calls as avg_exec_time,
                    rows / calls as avg_rows,
                    shared_blks_hit as blocks_hit,
                    shared_blks_read as blocks_read
                FROM pg_stat_statements 
                WHERE query LIKE @QueryPattern
                ORDER BY total_exec_time DESC 
                LIMIT 1",
                    new { QueryPattern = $"%{GetQuerySignature(query)}%" });

                if (stats != null)
                {
                    analysis.Calls = stats.calls;
                    analysis.BlocksHit = stats.blocks_hit;
                    analysis.BlocksRead = stats.blocks_read;
                    analysis.CacheHitRate = stats.blocks_hit + stats.blocks_read > 0
                        ? (double)stats.blocks_hit / (stats.blocks_hit + stats.blocks_read) * 100
                        : 0;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "分析查询失败: {Query}", query);
                analysis.Error = ex.Message;
            }

            return analysis;
        }

        // 获取慢查询
        public async Task<IEnumerable<SlowQueryInfo>> GetSlowQueriesAsync(
            double thresholdMs = 100,
            int timeWindowMinutes = 5,
            int limit = 10)
        {
            using var connection = CreateConnection();

            await connection.ExecuteAsync("CREATE EXTENSION IF NOT EXISTS pg_stat_statements;");

            var slowQueries = await connection.QueryAsync<SlowQueryInfo>(@"
            WITH query_stats AS (
                SELECT 
                    query,
                    calls,
                    total_exec_time / calls as avg_time_ms,
                    stddev_exec_time / calls as stddev_ms,
                    rows / calls as avg_rows,
                    shared_blks_hit / calls as avg_blks_hit,
                    shared_blks_read / calls as avg_blks_read,
                    total_exec_time as total_time,
                    min_exec_time,
                    max_exec_time,
                    (100 * shared_blks_hit / nullif(shared_blks_hit + shared_blks_read, 0))::numeric as hit_rate
                FROM pg_stat_statements
                WHERE query NOT LIKE '%pg_stat_statements%'  -- 排除监控查询
                    AND query NOT LIKE '%EXPLAIN%'           -- 排除分析查询
            )
            SELECT 
                query,
                calls,
                avg_time_ms,
                stddev_ms,
                avg_rows,
                avg_blks_hit,
                avg_blks_read,
                hit_rate,
                total_time,
                min_exec_time as min_time_ms,
                max_exec_time as max_time_ms,
                CASE 
                    WHEN length(query) > 100 
                    THEN substring(query, 1, 100) || '...'
                    ELSE query 
                END as query_truncated
            FROM query_stats
            WHERE avg_time_ms > @ThresholdMs
                AND calls > 0
            ORDER BY avg_time_ms DESC
            LIMIT @Limit",
                new { ThresholdMs = thresholdMs, Limit = limit });

            return slowQueries;
        }

        // 获取数据库统计信息
        public async Task<DatabaseStatistics> GetDatabaseStatisticsAsync()
        {
            using var connection = CreateConnection();

            var stats = await connection.QueryFirstOrDefaultAsync<DatabaseStatistics>(@"
            WITH db_stats AS (
                SELECT 
                    (SELECT count(*) FROM pg_stat_activity) as active_connections,
                    pg_database_size(current_database()) as database_size,
                    (SELECT pg_size_pretty(pg_database_size(current_database()))) as database_size_pretty,
                    (SELECT pg_size_pretty(pg_total_relation_size('products'))) as table_size_pretty,
                    (SELECT pg_size_pretty(pg_indexes_size('products'))) as index_size_pretty,
                    (SELECT count(*) FROM products) as total_products,
                    (SELECT reltuples::bigint FROM pg_class WHERE relname = 'products') as estimated_rows,
                    (SELECT last_vacuum FROM pg_stat_user_tables WHERE relname = 'products') as last_vacuum,
                    (SELECT last_autovacuum FROM pg_stat_user_tables WHERE relname = 'products') as last_autovacuum,
                    (SELECT last_analyze FROM pg_stat_user_tables WHERE relname = 'products') as last_analyze
            ),
            perf_stats AS (
                SELECT 
                    sum(xact_commit + xact_rollback) as total_txns,
                    extract(epoch from (now() - stats_reset)) * (sum(xact_commit + xact_rollback) / nullif(extract(epoch from (now() - stats_reset)), 0)) as tps,
                    sum(blks_hit) as total_blks_hit,
                    sum(blks_read) as total_blks_read
                FROM pg_stat_database
                WHERE datname = current_database()
                GROUP BY stats_reset
            ),
            unused_indexes AS (
                SELECT 
                    indexrelname as index_name,
                    pg_size_pretty(pg_relation_size(indexrelid)) as index_size
                FROM pg_stat_user_indexes
                JOIN pg_index USING (indexrelid)
                WHERE idx_scan = 0 
                    AND indisunique = false
                    AND schemaname = 'public'
                ORDER BY pg_relation_size(indexrelid) DESC
                LIMIT 5
            )
            SELECT 
                ds.*,
                ps.total_txns,
                ps.tps,
                ps.total_blks_hit,
                ps.total_blks_read,
                CASE 
                    WHEN ps.total_blks_hit + ps.total_blks_read > 0 
                    THEN (ps.total_blks_hit::numeric / (ps.total_blks_hit + ps.total_blks_read) * 100)
                    ELSE 0 
                END as cache_hit_rate,
                array_agg(ui.index_name) as unused_indexes,
                array_agg(ui.index_size) as unused_index_sizes
            FROM db_stats ds
            CROSS JOIN perf_stats ps
            LEFT JOIN unused_indexes ui ON true
            GROUP BY 
                ds.active_connections,
                ds.database_size,
                ds.database_size_pretty,
                ds.table_size_pretty,
                ds.index_size_pretty,
                ds.total_products,
                ds.estimated_rows,
                ds.last_vacuum,
                ds.last_autovacuum,
                ds.last_analyze,
                ps.total_txns,
                ps.tps,
                ps.total_blks_hit,
                ps.total_blks_read
            LIMIT 1");

            if (stats != null)
            {
                stats.DatabaseSizeMb = stats.DatabaseSize / 1024.0 / 1024.0;
                stats.TableSizeMb = ParseSize(stats.TableSizePretty);
                stats.IndexSizeMb = ParseSize(stats.IndexSizePretty);
            }

            return stats ?? new DatabaseStatistics();
        }

        // 重置统计信息
        public async Task ResetStatisticsAsync()
        {
            using var connection = CreateConnection();
            await connection.ExecuteAsync("SELECT pg_stat_statements_reset();");
            _logger.LogInformation("统计信息已重置");
        }

        // 获取查询签名（用于匹配）
        private string GetQuerySignature(string query)
        {
            // 简化查询，移除常量和具体值
            return query
                .Replace("'", "")
                .Replace("\"", "")
                .Split(' ')
                .Select(word => int.TryParse(word, out _) ? "?" : word)
                .Aggregate((a, b) => $"{a} {b}");
        }

        // 生成简化的执行计划描述
        private string GenerateSummaryPlan(ExplainNode plan)
        {
            if (plan == null) return "未知";

            var parts = new List<string>();

            if (!string.IsNullOrEmpty(plan.NodeType))
            {
                parts.Add(plan.NodeType);
            }

            if (plan.IndexName != null)
            {
                parts.Add($"使用索引: {plan.IndexName}");
            }

            if (plan.PlanRows > 0)
            {
                parts.Add($"预估行数: {plan.PlanRows}");
            }

            return string.Join(", ", parts);
        }

        // 解析 PostgreSQL 大小字符串
        private double ParseSize(string size)
        {
            if (string.IsNullOrEmpty(size)) return 0;

            var value = double.Parse(new string(size.Where(c => char.IsDigit(c) || c == '.').ToArray()));

            if (size.Contains("GB")) return value * 1024;
            if (size.Contains("MB")) return value;
            if (size.Contains("kB")) return value / 1024;
            return value / 1024 / 1024; // bytes to MB
        }

        // 内部类用于解析执行计划
        private class ExplainPlan
        {
            public ExplainNode? Plan { get; set; }
            public double PlanningTime { get; set; }
            public double ExecutionTime { get; set; }
        }

        private class ExplainNode
        {
            public string? NodeType { get; set; }
            public string? IndexName { get; set; }
            public double TotalCost { get; set; }
            public double PlanRows { get; set; }
            public int PlanWidth { get; set; }
        }

        private class QueryStats
        {
            public long calls { get; set; }
            public double avg_exec_time { get; set; }
            public double avg_rows { get; set; }
            public long blocks_hit { get; set; }
            public long blocks_read { get; set; }
        }
    }

    // 查询分析结果
    public class QueryAnalysis
    {
        public string Query { get; set; } = string.Empty;
        public double ExecutionTimeMs { get; set; }
        public double PlanningTimeMs { get; set; }
        public long RowsScanned { get; set; }
        public bool UsedIndex { get; set; }
        public string SummaryPlan { get; set; } = string.Empty;
        public long Calls { get; set; }
        public long BlocksHit { get; set; }
        public long BlocksRead { get; set; }
        public double CacheHitRate { get; set; }
        public string? Error { get; set; }
    }

    // 慢查询信息
    public class SlowQueryInfo
    {
        public string Query { get; set; } = string.Empty;
        public string QueryTruncated { get; set; } = string.Empty;
        public long Calls { get; set; }
        public double AvgTimeMs { get; set; }
        public double StddevMs { get; set; }
        public double AvgRows { get; set; }
        public double MinTimeMs { get; set; }
        public double MaxTimeMs { get; set; }
        public double TotalTime { get; set; }
        public double HitRate { get; set; }
        public long AvgBlksHit { get; set; }
        public long AvgBlksRead { get; set; }
    }

    // 数据库统计信息
    public class DatabaseStatistics
    {
        public long ActiveConnections { get; set; }
        public long DatabaseSize { get; set; }
        public double DatabaseSizeMb { get; set; }
        public string DatabaseSizePretty { get; set; } = string.Empty;
        public string TableSizePretty { get; set; } = string.Empty;
        public double TableSizeMb { get; set; }
        public string IndexSizePretty { get; set; } = string.Empty;
        public double IndexSizeMb { get; set; }
        public long TotalProducts { get; set; }
        public long EstimatedRows { get; set; }
        public DateTime? LastVacuum { get; set; }
        public DateTime? LastAutovacuum { get; set; }
        public DateTime? LastAnalyze { get; set; }
        public long TotalTxns { get; set; }
        public double Tps { get; set; }
        public long TotalBlksHit { get; set; }
        public long TotalBlksRead { get; set; }
        public double CacheHitRate { get; set; }
        public string[]? UnusedIndexes { get; set; }
        public string[]? UnusedIndexSizes { get; set; }
    }
}
