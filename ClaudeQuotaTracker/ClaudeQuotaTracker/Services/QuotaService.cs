using ClaudeQuotaTracker.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace ClaudeQuotaTracker.Services
{
    public interface IQuotaService
    {
        Task<QuotaData> GetCurrentQuotaAsync();
        Task<List<QuotaData>> GetQuotaHistoryAsync(int days = 7);
        Task SaveQuotaDataAsync(QuotaData data);
        string GetCredentialsPath();
        bool HasCredentials();
    }

    public class QuotaService : IQuotaService
    {
        private readonly IDatabaseService _databaseService;
        private DateTime _nextRetryTime = DateTime.MinValue;
        private readonly HttpClient _httpClient;
        private const string UsageApiUrl = "https://api.anthropic.com/api/oauth/usage";

        // Cache the last successful result so transient failures (429, backoff)
        // keep showing real numbers instead of an error screen.
        private QuotaData? _lastGoodData;
        private DateTime _lastFetchUtc = DateTime.MinValue;
        private static readonly TimeSpan MinFetchInterval = TimeSpan.FromSeconds(10);

        // Escalating backoff shared by 429 and 401 handling: the server often
        // replies Retry-After: 0 (useless), and repeatedly hitting the API with an
        // expired token itself triggers 429s — so we throttle ourselves either way.
        private TimeSpan _currentBackoff = TimeSpan.Zero;
        private static readonly TimeSpan InitialBackoff = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(10);

        // Set when the API returns 401 so that during the backoff window we keep
        // telling the user to refresh their token instead of showing stale numbers.
        private string? _authErrorMessage;

        // Serializes fetches: timer tick, popup click and "Test connection" can
        // otherwise fire concurrent requests and race on the backoff/cache state
        private readonly SemaphoreSlim _fetchLock = new(1, 1);

        public QuotaService(IDatabaseService databaseService)
        {
            _databaseService = databaseService;
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        }

        public string GetCredentialsPath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".claude", ".credentials.json");
        }

        public bool HasCredentials()
        {
            return File.Exists(GetCredentialsPath());
        }

        /// <summary>
        /// Reads the OAuth access token that Claude Code maintains in
        /// %USERPROFILE%\.claude\.credentials.json. Read fresh on every call
        /// because Claude Code rotates the token periodically.
        /// </summary>
        private string? ReadAccessToken()
        {
            try
            {
                var path = GetCredentialsPath();
                if (!File.Exists(path)) return null;

                var json = JObject.Parse(File.ReadAllText(path));
                return json["claudeAiOauth"]?["accessToken"]?.Value<string>();
            }
            catch
            {
                return null;
            }
        }

        public async Task<QuotaData> GetCurrentQuotaAsync()
        {
            await _fetchLock.WaitAsync();
            try
            {
                return await FetchQuotaAsync();
            }
            finally
            {
                _fetchLock.Release();
            }
        }

        private async Task<QuotaData> FetchQuotaAsync()
        {
            var token = ReadAccessToken();
            if (string.IsNullOrEmpty(token))
            {
                return CreateErrorQuotaData(
                    "Không tìm thấy token Claude Code. Hãy cài Claude Code và đăng nhập (lệnh: claude /login)");
            }

            // Just fetched moments ago (e.g. rapid tray clicks): reuse the result
            if (_lastGoodData != null && DateTime.UtcNow - _lastFetchUtc < MinFetchInterval)
            {
                LogService.Info($"Fetch skipped (throttle, last fetch {(DateTime.UtcNow - _lastFetchUtc).TotalSeconds:F0}s ago) -> cached 5h={_lastGoodData.FiveHourPercent:F1}% weekly={_lastGoodData.PercentageUsed:F1}%");
                return _lastGoodData;
            }

            // In backoff: keep telling the user to act if the token expired,
            // otherwise serve the last good numbers
            if (DateTime.UtcNow < _nextRetryTime)
            {
                var waitTime = _nextRetryTime - DateTime.UtcNow;
                LogService.Warn($"Fetch skipped (backoff, {waitTime.TotalSeconds:F0}s remaining)");
                if (_authErrorMessage != null) return CreateErrorQuotaData(_authErrorMessage);
                if (_lastGoodData != null) return _lastGoodData;
                return CreateErrorQuotaData($"Rate limited. Retry after {waitTime.TotalSeconds:F0}s");
            }

            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get, UsageApiUrl);
                request.Headers.Add("Authorization", $"Bearer {token}");
                request.Headers.Add("anthropic-beta", "oauth-2025-04-20");
                request.Headers.Add("Accept", "application/json");

                var response = await _httpClient.SendAsync(request);

                if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                {
                    // Use Retry-After only when it's a sensible positive value,
                    // otherwise escalate our own backoff (60s, 2m, 4m... max 10m).
                    var retryAfter = response.Headers.RetryAfter?.Delta;
                    if (retryAfter == null || retryAfter <= TimeSpan.Zero)
                    {
                        EscalateBackoff();
                    }
                    else
                    {
                        // Cap the server value too: the API sometimes asks for an
                        // hour, which freezes the UI long after the token is fine.
                        _currentBackoff = TimeSpan.FromTicks(Math.Min(retryAfter.Value.Ticks, MaxBackoff.Ticks));
                        _nextRetryTime = DateTime.UtcNow.Add(_currentBackoff);
                    }

                    _authErrorMessage = null; // a 429 is not an auth problem
                    LogService.Warn($"API 429, backing off {_currentBackoff.TotalSeconds:F0}s");
                    if (_lastGoodData != null) return _lastGoodData;
                    return CreateErrorQuotaData($"Rate limited (429). Will retry in {_currentBackoff.TotalSeconds:F0}s");
                }

                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    // An expired token only refreshes when the user runs a Claude
                    // Code command. Back off (escalating, capped at MaxBackoff) so we
                    // don't hammer the API — which itself triggers 429s — yet still
                    // pick up a refreshed token within at most MaxBackoff.
                    EscalateBackoff();
                    _authErrorMessage =
                        "Token hết hạn. Mở Claude Code chạy một lệnh bất kỳ để token tự refresh, hoặc đăng nhập lại";
                    LogService.Warn($"API 401 (token expired?), backing off {_currentBackoff.TotalSeconds:F0}s");
                    return CreateErrorQuotaData(_authErrorMessage);
                }

                if (!response.IsSuccessStatusCode)
                {
                    LogService.Warn($"API returned {(int)response.StatusCode} {response.StatusCode}");
                    return ErrorOrLastGood($"API returned {response.StatusCode}");
                }

                var content = await response.Content.ReadAsStringAsync();
                var apiResponse = JsonConvert.DeserializeObject<OauthUsageResponse>(content);

                if (apiResponse?.SevenDay == null)
                {
                    LogService.Error($"Invalid API response: {content}");
                    return ErrorOrLastGood("Invalid API response format");
                }

                // Reset backoff on success
                _nextRetryTime = DateTime.MinValue;
                _currentBackoff = TimeSpan.Zero;
                _authErrorMessage = null;

                var fiveHourPercent = apiResponse.FiveHour?.Utilization ?? 0;
                var weeklyPercent = apiResponse.SevenDay.Utilization;
                var fiveHourReset = apiResponse.FiveHour?.ResetsAt?.ToLocalTime().DateTime;
                var weeklyReset = apiResponse.SevenDay.ResetsAt?.ToLocalTime().DateTime;

                _lastFetchUtc = DateTime.UtcNow;
                LogService.Info($"API OK: 5h={fiveHourPercent:F1}% (reset {fiveHourReset:HH:mm}) | weekly={weeklyPercent:F1}% (reset {weeklyReset:HH:mm dd/MM})");
                return _lastGoodData = new QuotaData
                {
                    Timestamp = DateTime.Now,
                    // TokensUsed/QuotaLimit are legacy columns the usage API doesn't
                    // expose — the real numbers live in the percent/reset fields below.
                    TokensUsed = 0,
                    QuotaLimit = 0,
                    PercentageUsed = weeklyPercent,
                    Model = "claude",
                    FiveHourPercent = fiveHourPercent,
                    FiveHourResetAt = fiveHourReset,
                    WeeklyResetAt = weeklyReset,
                    Notes = $"5h: {fiveHourPercent:F1}% | Weekly: {weeklyPercent:F1}% | Reset: {weeklyReset:g}"
                };
            }
            catch (HttpRequestException ex)
            {
                LogService.Error("Network error", ex);
                return ErrorOrLastGood($"Network error: {ex.Message}");
            }
            catch (TaskCanceledException ex)
            {
                LogService.Error("Request timed out", ex);
                return ErrorOrLastGood("Network timeout");
            }
            catch (JsonException ex)
            {
                LogService.Error("JSON parse error", ex);
                return ErrorOrLastGood($"JSON parse error: {ex.Message}");
            }
            catch (Exception ex)
            {
                LogService.Error("Unexpected error in GetCurrentQuotaAsync", ex);
                return ErrorOrLastGood($"Error: {ex.Message}");
            }
        }

        /// <summary>
        /// Doubles the current backoff (seeding at InitialBackoff), capped at
        /// MaxBackoff, and arms the next-retry time. Shared by 429 and 401 handling
        /// so repeated failures don't hammer the API.
        /// </summary>
        private void EscalateBackoff()
        {
            _currentBackoff = _currentBackoff <= TimeSpan.Zero
                ? InitialBackoff
                : TimeSpan.FromTicks(Math.Min(_currentBackoff.Ticks * 2, MaxBackoff.Ticks));
            _nextRetryTime = DateTime.UtcNow.Add(_currentBackoff);
        }

        /// <summary>
        /// On transient failures keep showing the last good numbers instead of
        /// wiping the display with an error screen. (401 deliberately bypasses
        /// this — an expired token needs the user to act.)
        /// </summary>
        private QuotaData ErrorOrLastGood(string notes)
        {
            if (_lastGoodData != null)
            {
                LogService.Warn($"Serving last good data instead of error: {notes}");
                return _lastGoodData;
            }
            return CreateErrorQuotaData(notes);
        }

        public async Task<List<QuotaData>> GetQuotaHistoryAsync(int days = 7)
        {
            return await _databaseService.GetQuotaHistoryAsync(days);
        }

        public async Task SaveQuotaDataAsync(QuotaData data)
        {
            await _databaseService.SaveQuotaDataAsync(data);
        }

        private QuotaData CreateErrorQuotaData(string notes)
        {
            return new QuotaData
            {
                Timestamp = DateTime.Now,
                TokensUsed = 0,
                QuotaLimit = 0,
                PercentageUsed = 0,
                Model = "error",
                Notes = notes
            };
        }
    }
}
