using Microsoft.Win32;
using System;

namespace ClaudeQuotaTracker.Services
{
    public interface IWindowsStartupService
    {
        bool IsAutoStartEnabled();
        void EnableAutoStart();
        void DisableAutoStart();
    }

    public class WindowsStartupService : IWindowsStartupService
    {
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "ClaudeQuotaTracker";

        public bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath))
                {
                    if (key == null) return false;
                    return key.GetValue(AppName) != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public void EnableAutoStart()
        {
            try
            {
                // Assembly.Location points to the .dll (or "" when published single-file);
                // ProcessPath is the actual .exe Windows can launch from the Run key
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exePath))
                {
                    throw new InvalidOperationException("Cannot determine executable path");
                }

                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true))
                {
                    if (key != null)
                    {
                        key.SetValue(AppName, $"\"{exePath}\"");
                    }
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to enable auto-start: {ex.Message}", ex);
            }
        }

        public void DisableAutoStart()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true))
                {
                    if (key != null)
                    {
                        key.DeleteValue(AppName, throwOnMissingValue: false);
                    }
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to disable auto-start: {ex.Message}", ex);
            }
        }
    }
}
