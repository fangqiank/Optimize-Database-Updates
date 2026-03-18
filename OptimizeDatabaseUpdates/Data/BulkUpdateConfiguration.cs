namespace OptimizeDatabaseUpdates.Data
{
    public class BulkUpdateConfiguration
    {
        public int MinBatchSize { get; set; } = 10;
        public int MaxBatchSize { get; set; } = 100;
        public bool UseAutoBatching { get; set; } = true;
        public int CommandTimeout { get; set; } = 60;
        public bool UseRetryOnFailure { get; set; } = true;
        public int RetryCount { get; set; } = 3;
    }
}