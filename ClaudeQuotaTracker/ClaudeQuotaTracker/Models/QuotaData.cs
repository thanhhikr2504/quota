namespace ClaudeQuotaTracker.Models
{
    public class QuotaData
    {
        public int Id { get; set; }
        public DateTime Timestamp { get; set; }
        public int TokensUsed { get; set; }
        public int QuotaLimit { get; set; }
        public double PercentageUsed { get; set; }
        public string Model { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;

        // Details from the usage API (persisted as their own SQLite columns)
        public double FiveHourPercent { get; set; }
        public DateTime? FiveHourResetAt { get; set; }
        public DateTime? WeeklyResetAt { get; set; }

        public bool IsError => Model == "error";
    }
}
