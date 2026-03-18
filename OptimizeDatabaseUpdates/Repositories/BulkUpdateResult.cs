namespace OptimizeDatabaseUpdates.Repositories
{
    public class BulkUpdateResult
    {
        public int TotalRecords { get; set; }
        public int SuccessCount { get; set; }
        public int FailedCount { get; set; }
        public TimeSpan ElapsedTime { get; set; }
        public List<string> Errors { get; set; } = new();
        public Dictionary<int, string> FailedIds { get; set; } = new();
    }
}