using ClaudeQuotaTracker.Forms;
using ClaudeQuotaTracker.Services;

namespace ClaudeQuotaTracker;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Single instance: a second copy fighting over the tray icon,
        // database and log file causes subtle corruption
        using var mutex = new Mutex(true, "ClaudeQuotaTracker_SingleInstance", out var isNew);
        if (!isNew)
        {
            MessageBox.Show("Claude Quota Tracker đang chạy rồi — kiểm tra system tray.",
                "Claude Quota Tracker", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        LogService.CleanupOldLogs();
        LogService.Info("===== App starting =====");

        // Log every unhandled exception so crashes are traceable
        Application.ThreadException += (s, e) =>
            LogService.Error("Unhandled UI exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            LogService.Error($"Unhandled domain exception: {e.ExceptionObject}");
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            LogService.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        // Setup dependency injection
        var settingsService = new SettingsService();
        var databaseService = new DatabaseService();
        var quotaService = new QuotaService(databaseService);
        var startupService = new WindowsStartupService();

        var mainForm = new MainTrayForm(quotaService, settingsService, databaseService, startupService);
        Application.Run(mainForm);

        LogService.Info("===== App exiting =====");
    }
}
