using Newtonsoft.Json;

namespace ClaudeQuotaTracker.Models
{
    public class AppSettings
    {
        public int RefreshIntervalSeconds { get; set; } = 30;
        public int QuotaWarningThreshold { get; set; } = 80;
        public bool EnableNotifications { get; set; } = true;
        public string DatabasePath { get; set; } = "quota_data.db";
        public bool ShowFloatingWidget { get; set; } = true;

        // int.MinValue = "not set". -1 is also treated as unset for backward
        // compatibility with old settings files; real positions can be negative
        // on multi-monitor setups (monitor left of/above the primary).
        public int WidgetX { get; set; } = int.MinValue;
        public int WidgetY { get; set; } = int.MinValue;

        [JsonIgnore]
        public bool HasWidgetPosition =>
            WidgetX != int.MinValue && WidgetX != -1 &&
            WidgetY != int.MinValue && WidgetY != -1;
    }
}
