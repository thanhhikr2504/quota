using Newtonsoft.Json;

namespace ClaudeQuotaTracker.Models
{
    /// <summary>
    /// Response of GET https://api.anthropic.com/api/oauth/usage
    /// (the official endpoint Claude Code uses for rate-limit status).
    /// </summary>
    public class OauthUsageResponse
    {
        [JsonProperty("five_hour")]
        public OauthUsageWindow? FiveHour { get; set; }

        [JsonProperty("seven_day")]
        public OauthUsageWindow? SevenDay { get; set; }
    }

    public class OauthUsageWindow
    {
        /// <summary>Percent of the window already used (0-100).</summary>
        [JsonProperty("utilization")]
        public double Utilization { get; set; }

        [JsonProperty("resets_at")]
        public DateTimeOffset? ResetsAt { get; set; }
    }
}
