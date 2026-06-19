using ClaudeQuotaTracker.Models;
using ClaudeQuotaTracker.Services;
using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace ClaudeQuotaTracker.Forms
{
    public partial class MainTrayForm : Form
    {
        private NotifyIcon? _notifyIcon;
        private ContextMenuStrip? _contextMenu;
        private Timer? _refreshTimer;
        private FloatingWidgetForm? _floatingWidget;
        private IQuotaService _quotaService;
        private ISettingsService _settingsService;
        private IDatabaseService _databaseService;
        private IWindowsStartupService _startupService;
        private AppSettings? _currentSettings;
        private QuotaData _latestQuota;
        private DateTime _lastSavedTimestamp = DateTime.MinValue;

        // Last persisted percentages, so identical readings aren't re-saved every tick
        private double _lastSavedFiveH = double.NaN;
        private double _lastSavedWeekly = double.NaN;

        // Notify once per threshold crossing / failure streak, not every refresh tick
        private bool _thresholdWarned;
        private bool _refreshErrorNotified;

        // Rounded 5h percent currently drawn on the tray icon (-1 = the no-data icon),
        // so the icon is only re-rendered when it would visibly change
        private int _lastIconKey = int.MinValue;

        // Shake the floating widget once each time the 5-hour usage climbs past one
        // of these milestones. _shakeArmed skips the very first reading so we don't
        // shake for the jump from the startup baseline up to the current value.
        private static readonly double[] ShakeMilestones = { 30, 60, 90 };
        private bool _shakeArmed;

        public MainTrayForm(IQuotaService quotaService, ISettingsService settingsService,
            IDatabaseService databaseService, IWindowsStartupService startupService)
        {
            _quotaService = quotaService;
            _settingsService = settingsService;
            _databaseService = databaseService;
            _startupService = startupService;
            // Start in an explicit no-data state (IsError) rather than an empty
            // QuotaData that would render as a misleading "0%". This also lets the
            // refresh loop's "don't overwrite good data with an error" guard know
            // it has nothing worth keeping yet.
            _latestQuota = new QuotaData { Model = "error", Notes = "Đang tải dữ liệu..." };

            InitializeComponent();
            InitializeTrayIcon();
            InitializeRefreshTimer();

            // Show startup confirmation after brief delay
            // (async/await resumes on the UI thread, unlike ContinueWith)
            _ = ShowStartupMessageAsync();
        }

        private async Task ShowStartupMessageAsync()
        {
            await Task.Delay(500);
            if (_notifyIcon != null)
            {
                _notifyIcon.ShowBalloonTip(10000, "Claude Quota Tracker",
                    "✓ Đã khởi động!\n\n" +
                    "📌 Tìm icon ở khay hệ thống (góc dưới bên phải)\n" +
                    "⚙️ Chuột phải để mở Cài đặt\n" +
                    "🖱️ Chuột trái để xem trạng thái",
                    ToolTipIcon.Info);
            }
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            this.ClientSize = new Size(0, 0);
            this.ShowInTaskbar = false;
            this.Visible = false;
            this.FormBorderStyle = FormBorderStyle.None;
            this.Text = "Claude Quota Tracker";
            this.ResumeLayout(false);
        }

        private void InitializeTrayIcon()
        {
            _contextMenu = new ContextMenuStrip();
            _contextMenu.Items.Add("Trạng thái", null, (s, e) => ShowPopup());
            _contextMenu.Items.Add("Lịch sử", null, (s, e) => ShowHistory());
            _contextMenu.Items.Add("Cài đặt", null, (s, e) => ShowSettings());
            _contextMenu.Items.Add("Ẩn/Hiện widget", null, (s, e) => ToggleFloatingWidget());
            _contextMenu.Items.Add("Test rung", null, (s, e) => TestShakeWidget());
            _contextMenu.Items.Add("Xem log", null, (s, e) => OpenLogFile());
            _contextMenu.Items.Add("-");
            _contextMenu.Items.Add("Thoát", null, (s, e) => ExitApplication());

            _notifyIcon = new NotifyIcon
            {
                Text = "Claude Quota Tracker - Initializing...",
                ContextMenuStrip = _contextMenu
            };

            _notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    ShowPopup();
                }
            };

            // Set initial icon before making it visible
            _notifyIcon.Icon = CreateRingIcon(null);
            _notifyIcon.Visible = true;

            UpdateTrayIcon();
        }

        private void InitializeRefreshTimer()
        {
            _refreshTimer = new Timer();
            _refreshTimer.Tick += async (s, e) => await RefreshQuotaAsync();
            _ = LoadSettingsAsync();
        }

        private async Task LoadSettingsAsync()
        {
            try
            {
                _currentSettings = await _settingsService.LoadSettingsAsync();
                if (_currentSettings == null || _refreshTimer == null)
                {
                    if (_notifyIcon != null)
                        _notifyIcon.ShowBalloonTip(5000, "Lỗi", "Không tải được cài đặt", ToolTipIcon.Error);
                    return;
                }

                var databasePath = _currentSettings.DatabasePath;

                if (!Path.IsPathRooted(databasePath))
                {
                    databasePath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "ClaudeQuotaTracker",
                        databasePath);
                }

                await _databaseService.InitializeDatabaseAsync(databasePath);

                // Seed UI with the last data point from the previous run so the
                // widget shows real numbers even while the API is rate-limiting us.
                // FiveHourPercent now round-trips as its own DB column (no regex needed).
                var seed = await _databaseService.GetLatestQuotaAsync();
                if (seed != null && !seed.IsError)
                {
                    _latestQuota = seed;
                    _lastSavedTimestamp = seed.Timestamp;
                    _lastSavedFiveH = seed.FiveHourPercent;
                    _lastSavedWeekly = seed.PercentageUsed;
                    UpdateTrayIcon();
                    LogService.Info($"Seeded last known data from DB (recorded {seed.Timestamp:HH:mm:ss dd/MM})");
                }

                _refreshTimer.Interval = _currentSettings.RefreshIntervalSeconds * 1000;
                _refreshTimer.Start();
                LogService.Info($"Settings loaded: refresh every {_currentSettings.RefreshIntervalSeconds}s, threshold {_currentSettings.QuotaWarningThreshold}%");

                InitializeFloatingWidget();

                await RefreshQuotaAsync();
            }
            catch (Exception ex)
            {
                if (_notifyIcon != null)
                    _notifyIcon.ShowBalloonTip(5000, "Lỗi", $"Không khởi tạo được: {ex.Message}", ToolTipIcon.Error);
            }
        }

        private async Task RefreshQuotaAsync()
        {
            try
            {
                if (_notifyIcon == null || _currentSettings == null) return;

                var quotaData = await _quotaService.GetCurrentQuotaAsync();
                if (quotaData == null) return;

                if (quotaData.IsError)
                {
                    LogService.Warn($"Refresh tick -> error: {quotaData.Notes}");
                    NotifyErrorOnce(quotaData.Notes);
                    // Keep the last good numbers on screen — only fall back to the
                    // error display when we have nothing better to show (e.g. the
                    // very first fetch after a cold start fails).
                    if (!_latestQuota.IsError) return;
                    _latestQuota = quotaData;
                    UpdateTrayIcon();
                    return;
                }

                _refreshErrorNotified = false;
                var prevFiveH = _latestQuota.IsError ? double.NaN : _latestQuota.FiveHourPercent;
                _latestQuota = quotaData;
                await SaveIfNewAsync(quotaData);
                UpdateTrayIcon();
                MaybeShakeOnMilestone(prevFiveH, quotaData.FiveHourPercent);

                // Check warning threshold on whichever window is hotter,
                // notifying once per crossing instead of every refresh tick
                var hottest = Math.Max(quotaData.FiveHourPercent, quotaData.PercentageUsed);
                if (hottest >= _currentSettings.QuotaWarningThreshold)
                {
                    if (!_thresholdWarned && _currentSettings.EnableNotifications)
                    {
                        var window = quotaData.FiveHourPercent >= quotaData.PercentageUsed ? "Phiên 5 giờ" : "Tuần";
                        _notifyIcon.ShowBalloonTip(5000, "Cảnh báo quota",
                            $"{window} đã dùng {hottest:F0}%",
                            ToolTipIcon.Warning);
                    }
                    _thresholdWarned = true;
                }
                else
                {
                    _thresholdWarned = false;
                }
            }
            catch (Exception ex)
            {
                LogService.Error("RefreshQuotaAsync failed", ex);
                NotifyErrorOnce(ex.Message);
            }
        }

        /// <summary>
        /// Shows a single balloon when a failure streak begins (e.g. token expired),
        /// then stays quiet until the next successful refresh resets the flag —
        /// so a persistent error doesn't spam a balloon every tick.
        /// </summary>
        private void NotifyErrorOnce(string message)
        {
            if (_refreshErrorNotified || _notifyIcon == null || _currentSettings == null) return;
            if (!_currentSettings.EnableNotifications) return;
            _refreshErrorNotified = true;
            _notifyIcon.ShowBalloonTip(5000, "Claude Quota Tracker", message, ToolTipIcon.Warning);
        }

        /// <summary>
        /// Shakes the floating widget once when the 5-hour usage rises past a
        /// milestone (30/60/90%). Fires once per upward crossing — when the window
        /// resets and usage climbs again it shakes anew.
        /// </summary>
        private void MaybeShakeOnMilestone(double prev, double current)
        {
            // Skip the first reading (and any recovery from an error state): treat it
            // as the baseline rather than shaking for the startup jump.
            if (!_shakeArmed || double.IsNaN(prev))
            {
                _shakeArmed = true;
                return;
            }

            foreach (var m in ShakeMilestones)
            {
                if (prev < m && current >= m)
                {
                    LogService.Info($"5h usage crossed {m:F0}% ({prev:F1}% -> {current:F1}%) — shaking widget");
                    _floatingWidget?.Shake();
                    break; // one shake even if several milestones cleared at once
                }
            }
        }

        /// <summary>
        /// Persists the data point unless nothing material changed since the last
        /// saved row. At a 30s refresh the percentages are usually identical tick to
        /// tick (and the service hands back the same cached object during throttle/
        /// backoff windows) — saving those duplicates would bloat the DB and bury the
        /// actual changes in the history view, so we only write when a value moves.
        /// </summary>
        private async Task SaveIfNewAsync(QuotaData data)
        {
            if (data.IsError) return;
            if (data.Timestamp == _lastSavedTimestamp) return;
            if (SamePercent(data.FiveHourPercent, _lastSavedFiveH) &&
                SamePercent(data.PercentageUsed, _lastSavedWeekly))
                return;

            // Mark as saved only after the write succeeds, so a failed save
            // (e.g. locked DB) gets retried on the next tick
            await _quotaService.SaveQuotaDataAsync(data);
            _lastSavedTimestamp = data.Timestamp;
            _lastSavedFiveH = data.FiveHourPercent;
            _lastSavedWeekly = data.PercentageUsed;
        }

        // Treat readings within 0.05% as unchanged (the API reports one decimal place)
        private static bool SamePercent(double a, double b) => !double.IsNaN(b) && Math.Abs(a - b) < 0.05;

        private void InitializeFloatingWidget()
        {
            if (_floatingWidget != null || _currentSettings == null) return;

            _floatingWidget = new FloatingWidgetForm
            {
                ContextMenuStrip = _contextMenu
            };
            _floatingWidget.WidgetDoubleClick += (s, e) => ShowPopup();
            _floatingWidget.PositionChanged += (s, pos) =>
            {
                if (_currentSettings == null) return;
                _currentSettings.WidgetX = pos.X;
                _currentSettings.WidgetY = pos.Y;
                PersistSettingsInBackground();
            };

            // Default position: top-right corner of primary screen.
            // (HasWidgetPosition instead of >= 0: coordinates are legitimately
            // negative on monitors placed left of/above the primary one.)
            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
            var x = _currentSettings.HasWidgetPosition ? _currentSettings.WidgetX : area.Right - 90;
            var y = _currentSettings.HasWidgetPosition ? _currentSettings.WidgetY : area.Top + 20;
            _floatingWidget.SetPosition(x, y);
            _floatingWidget.UpdateQuota(_latestQuota);

            if (_currentSettings.ShowFloatingWidget)
                _floatingWidget.Show();
        }

        /// <summary>Manually triggers the attention shake (shows the widget first if hidden).</summary>
        private void TestShakeWidget()
        {
            if (_floatingWidget == null)
            {
                InitializeFloatingWidget();
                if (_floatingWidget == null) return;
            }

            if (!_floatingWidget.Visible)
            {
                _floatingWidget.Show();
                if (_currentSettings != null)
                {
                    _currentSettings.ShowFloatingWidget = true;
                    PersistSettingsInBackground();
                }
            }

            _floatingWidget.Shake();
        }

        private void ToggleFloatingWidget()
        {
            if (_floatingWidget == null)
            {
                InitializeFloatingWidget();
                if (_floatingWidget == null) return;
            }

            if (_floatingWidget.Visible)
                _floatingWidget.Hide();
            else
                _floatingWidget.Show();

            if (_currentSettings != null)
            {
                _currentSettings.ShowFloatingWidget = _floatingWidget.Visible;
                PersistSettingsInBackground();
            }
        }

        /// <summary>Fire-and-forget settings save that logs instead of throwing unobserved.</summary>
        private void PersistSettingsInBackground()
        {
            if (_currentSettings == null) return;
            var settings = _currentSettings;
            _ = Task.Run(async () =>
            {
                try { await _settingsService.SaveSettingsAsync(settings); }
                catch { /* already logged by SettingsService */ }
            });
        }

        private void UpdateTrayIcon()
        {
            if (_notifyIcon == null) return;
            if (!_latestQuota.IsError)
                LogService.Info($"UI updated: widget/tray 5h={_latestQuota.FiveHourPercent:F1}% weekly={_latestQuota.PercentageUsed:F1}% (data from {_latestQuota.Timestamp:HH:mm:ss})");

            // Only redraw the icon when the rounded percent (its only visible variable)
            // actually changes — avoids a GDI bitmap churn on every 30s tick.
            var iconKey = _latestQuota.IsError
                ? -1
                : (int)Math.Round(Math.Min(_latestQuota.FiveHourPercent, 100));
            if (iconKey != _lastIconKey)
            {
                SetTrayIcon(CreateRingIcon(_latestQuota.IsError ? null : _latestQuota.FiveHourPercent));
                _lastIconKey = iconKey;
            }

            _notifyIcon.Text = _latestQuota.IsError
                ? "Claude Quota: chưa có dữ liệu"
                : $"Claude Quota — 5h: {_latestQuota.FiveHourPercent:F0}% | Tuần: {_latestQuota.PercentageUsed:F0}%";
            _floatingWidget?.UpdateQuota(_latestQuota);
        }

        private void SetTrayIcon(Icon icon)
        {
            if (_notifyIcon == null) return;
            var old = _notifyIcon.Icon;
            _notifyIcon.Icon = icon;
            // Dispose (not DestroyIcon): the cloned Icon owns its handle and
            // destroying it manually would free the same handle twice.
            old?.Dispose();
        }

        /// <summary>
        /// Draws a 32px progress-ring icon. Null percentage = no data (gray ring).
        /// </summary>
        private Icon CreateRingIcon(double? percentage)
        {
            const int size = 32;
            var color = percentage.HasValue
                ? UI.Theme.UsageColor(percentage.Value)
                : Color.Gray;

            using var bitmap = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                var rect = new Rectangle(3, 3, size - 6, size - 6);

                // Dark disc so the ring reads on any taskbar background
                using (var bg = new SolidBrush(Color.FromArgb(230, 32, 32, 36)))
                {
                    g.FillEllipse(bg, 1, 1, size - 2, size - 2);
                }

                using (var track = new Pen(Color.FromArgb(80, 255, 255, 255), 4))
                {
                    g.DrawEllipse(track, rect);
                }

                if (percentage.HasValue && percentage.Value > 0)
                {
                    var sweep = (float)(Math.Min(percentage.Value, 100) / 100.0 * 360.0);
                    using var ring = new Pen(color, 4)
                    {
                        StartCap = System.Drawing.Drawing2D.LineCap.Round,
                        EndCap = System.Drawing.Drawing2D.LineCap.Round
                    };
                    g.DrawArc(ring, rect, -90, sweep);
                }
                else
                {
                    // No data: small centered dot
                    using var dot = new SolidBrush(color);
                    g.FillEllipse(dot, size / 2 - 3, size / 2 - 3, 6, 6);
                }
            }

            var hIcon = bitmap.GetHicon();
            using var tmp = Icon.FromHandle(hIcon);
            var result = (Icon)tmp.Clone();
            DestroyIcon(hIcon);
            return result;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private PopupForm? _popupForm;

        private async void ShowPopup()
        {
            if (_popupForm != null && !_popupForm.IsDisposed)
            {
                _popupForm.Close();
            }

            // Show immediately with the last known numbers...
            _popupForm = new PopupForm(_latestQuota);
            _popupForm.Show();
            _popupForm.Activate();

            // ...then fetch fresh data so the popup always reflects reality
            try
            {
                var hadData = !_latestQuota.IsError;
                var fresh = await _quotaService.GetCurrentQuotaAsync();
                if (fresh == null) return;

                if (!fresh.IsError)
                {
                    _latestQuota = fresh;
                    await SaveIfNewAsync(fresh);
                    UpdateTrayIcon();
                }

                // Don't replace good numbers with a transient error screen
                if ((!fresh.IsError || !hadData) && _popupForm != null && !_popupForm.IsDisposed)
                {
                    _popupForm.UpdateData(fresh);
                }
            }
            catch
            {
                // Popup keeps showing the last known data if the refresh fails
            }
        }

        private void OpenLogFile()
        {
            try
            {
                var logFile = LogService.CurrentLogFile;
                if (!File.Exists(logFile))
                {
                    MessageBox.Show("Chưa có log hôm nay.", "Log", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(logFile) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Không mở được log: {ex.Message}", "Log", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ShowHistory()
        {
            var historyForm = new HistoryForm(_quotaService);
            historyForm.Show();
        }

        private void ShowSettings()
        {
            if (_currentSettings == null) return;
            var settingsForm = new SettingsForm(_settingsService, _quotaService, _startupService, _currentSettings);
            if (settingsForm.ShowDialog() == DialogResult.OK)
            {
                _ = LoadSettingsAsync();
            }
        }

        private void ExitApplication()
        {
            LogService.Info("Exit requested from tray menu");
            _refreshTimer?.Stop();
            if (_notifyIcon != null) _notifyIcon.Visible = false;
            // Application.Exit closes this form, which runs Dispose() below
            Application.Exit();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                this.Hide();
                this.Visible = false;
            }
            else
            {
                base.OnFormClosing(e);
            }
        }

        /// <summary>
        /// Releases the tray icon and owned windows on every exit path
        /// (tray menu, Windows shutdown, log-off) — otherwise the icon
        /// lingers in the tray until hovered.
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _refreshTimer?.Dispose();
                _floatingWidget?.Dispose();
                _popupForm?.Dispose();
                _contextMenu?.Dispose();
                _notifyIcon?.Dispose();
            }
            base.Dispose(disposing);
        }

    }
}
