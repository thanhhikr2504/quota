using ClaudeQuotaTracker.Models;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ClaudeQuotaTracker.Services
{
    public interface ISettingsService
    {
        Task<AppSettings> LoadSettingsAsync();
        Task SaveSettingsAsync(AppSettings settings);
        string GetSettingsPath();
        bool ValidateSettings(AppSettings settings);
    }

    public class SettingsService : ISettingsService
    {
        private const string SettingsFileName = "settings.json";
        private readonly string _settingsPath;

        // Serializes writes: the widget fires position saves on a background task
        // that can overlap a "Show/Hide widget" toggle — two concurrent
        // File.WriteAllText calls on the same file throw IOException.
        private readonly SemaphoreSlim _saveLock = new(1, 1);

        public SettingsService()
        {
            _settingsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ClaudeQuotaTracker",
                SettingsFileName);
        }

        public async Task<AppSettings> LoadSettingsAsync()
        {
            try
            {
                var directoryPath = Path.GetDirectoryName(_settingsPath);
                if (!string.IsNullOrEmpty(directoryPath) && !Directory.Exists(directoryPath))
                {
                    Directory.CreateDirectory(directoryPath);
                }

                if (File.Exists(_settingsPath))
                {
                    var content = await File.ReadAllTextAsync(_settingsPath);
                    var settings = JsonConvert.DeserializeObject<AppSettings>(content) ?? new AppSettings();
                    return settings;
                }

                return new AppSettings();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading settings: {ex.Message}");
                return new AppSettings();
            }
        }

        public async Task SaveSettingsAsync(AppSettings settings)
        {
            if (!ValidateSettings(settings))
            {
                throw new InvalidOperationException("Settings validation failed");
            }

            // Serialize the JSON before taking the lock so we hold it only for the
            // file write, keeping the critical section short.
            var content = JsonConvert.SerializeObject(settings, Formatting.Indented);

            await _saveLock.WaitAsync();
            try
            {
                var directoryPath = Path.GetDirectoryName(_settingsPath);
                if (!string.IsNullOrEmpty(directoryPath) && !Directory.Exists(directoryPath))
                {
                    Directory.CreateDirectory(directoryPath);
                }

                await File.WriteAllTextAsync(_settingsPath, content);
            }
            catch (Exception ex)
            {
                // Let callers decide how to surface the failure
                LogService.Error("Failed to save settings", ex);
                throw;
            }
            finally
            {
                _saveLock.Release();
            }
        }

        public bool ValidateSettings(AppSettings settings)
        {
            if (settings == null) return false;

            // Validate refresh interval
            if (settings.RefreshIntervalSeconds < 30 || settings.RefreshIntervalSeconds > 600)
            {
                return false;
            }

            // Validate warning threshold
            if (settings.QuotaWarningThreshold < 50 || settings.QuotaWarningThreshold > 95)
            {
                return false;
            }

            return true;
        }

        public string GetSettingsPath() => _settingsPath;
    }
}
