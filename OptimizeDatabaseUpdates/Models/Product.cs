namespace OptimizeDatabaseUpdates.Models
{
    public class Product
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public int StockQuantity { get; set; }
        public DateTime LastUpdated { get; set; }
        public bool IsActive { get; set; }
        public string Description { get; set; } = string.Empty;
        public decimal? DiscountPrice { get; set; }
        public int ReorderLevel { get; set; }
    }
}
