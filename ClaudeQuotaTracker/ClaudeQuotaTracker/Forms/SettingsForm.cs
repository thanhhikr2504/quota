using ClaudeQuotaTracker.Models;
using ClaudeQuotaTracker.Services;
using ClaudeQuotaTracker.UI;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace ClaudeQuotaTracker.Forms
{
    public partial class SettingsForm : Form
    {
        private ISettingsService _settingsService;
        private IQuotaService _quotaService;
        private IWindowsStartupService _startupService;
        private AppSettings _settings;
        private NumericUpDown? _refreshIntervalBox;
        private TrackBar? _warningThresholdSlider;
        private Label? _thresholdValueLabel;
        private CheckBox? _enableNotificationsCheckBox;
        private CheckBox? _autoStartCheckBox;
        private Button? _testConnectionButton;
        private Label? _testResultLabel;

        public SettingsForm(ISettingsService settingsService, IQuotaService quotaService,
            IWindowsStartupService startupService, AppSettings settings)
        {
            _settingsService = settingsService;
            _quotaService = quotaService;
            _startupService = startupService;
            _settings = settings;
            InitializeComponent();
        }

        private void InitializeComponent()
        {
            Text = "Settings — Claude Quota Tracker";
            ClientSize = new Size(560, 560);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleDimensions = new SizeF(7F, 15F);
            AutoScaleMode = AutoScaleMode.Font;
            Theme.ApplyForm(this);

            var content = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20) };
            int y = 16;

            // ==== Account section ====
            y = AddSectionHeader(content, "TÀI KHOẢN CLAUDE", y);

            var hasCredentials = _quotaService.HasCredentials();
            var statusCard = CreateCard(new Point(20, y), new Size(504, 92));

            var statusLabel = new Label
            {
                Text = hasCredentials
                    ? "✓  Dùng tài khoản đã đăng nhập trong Claude Code (tự động)"
                    : "✕  Chưa tìm thấy Claude Code — bấm \"Hướng dẫn đăng nhập\"",
                ForeColor = hasCredentials ? Theme.Good : Theme.Danger,
                Font = Theme.BodyFont,
                AutoSize = true,
                Location = new Point(14, 12)
            };
            var pathLabel = new Label
            {
                Text = _quotaService.GetCredentialsPath(),
                ForeColor = Theme.TextSecondary,
                Font = Theme.SmallFont,
                AutoSize = true,
                Location = new Point(14, 36)
            };

            _testConnectionButton = new Button
            {
                Text = "Test kết nối",
                Size = new Size(110, 28),
                Location = new Point(14, 56)
            };
            Theme.StylePrimaryButton(_testConnectionButton);
            _testConnectionButton.Click += async (s, e) => await TestConnection();

            var helpLink = new LinkLabel
            {
                Text = "Hướng dẫn đăng nhập",
                AutoSize = true,
                Location = new Point(136, 62),
                LinkColor = Theme.Accent,
                ActiveLinkColor = Theme.AccentHover,
                LinkBehavior = LinkBehavior.HoverUnderline
            };
            helpLink.LinkClicked += (s, e) => ShowLoginHelp();

            statusCard.Controls.Add(statusLabel);
            statusCard.Controls.Add(pathLabel);
            statusCard.Controls.Add(_testConnectionButton);
            statusCard.Controls.Add(helpLink);
            content.Controls.Add(statusCard);
            y += 98;

            _testResultLabel = new Label
            {
                Text = "",
                AutoSize = false,
                Size = new Size(504, 34),
                Location = new Point(20, y),
                Font = Theme.SmallFont,
                ForeColor = Theme.Good
            };
            content.Controls.Add(_testResultLabel);
            y += 40;

            // ==== Polling section ====
            y = AddSectionHeader(content, "THEO DÕI", y);
            var pollCard = CreateCard(new Point(20, y), new Size(504, 96));

            pollCard.Controls.Add(MakeLabel("Tần suất cập nhật:", 14, 16));
            _refreshIntervalBox = new NumericUpDown
            {
                Value = Math.Max(30, Math.Min(600, _settings.RefreshIntervalSeconds)),
                Minimum = 30,
                Maximum = 600,
                Increment = 15,
                Width = 60,
                Location = new Point(170, 13),
                BackColor = Theme.SurfaceLight,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle
            };
            pollCard.Controls.Add(_refreshIntervalBox);
            pollCard.Controls.Add(MakeLabel("giây", 238, 16, secondary: true));

            pollCard.Controls.Add(MakeLabel("Ngưỡng cảnh báo:", 14, 56));
            _warningThresholdSlider = new TrackBar
            {
                Minimum = 50,
                Maximum = 95,
                Value = _settings.QuotaWarningThreshold,
                Width = 220,
                Location = new Point(166, 48),
                TickStyle = TickStyle.None,
                BackColor = Theme.Surface
            };
            _warningThresholdSlider.ValueChanged += (s, e) => UpdateThresholdLabel();
            _thresholdValueLabel = new Label
            {
                Text = $"{_settings.QuotaWarningThreshold}%",
                AutoSize = true,
                Location = new Point(396, 56),
                ForeColor = Theme.Accent,
                Font = Theme.HeaderFont
            };
            pollCard.Controls.Add(_warningThresholdSlider);
            pollCard.Controls.Add(_thresholdValueLabel);
            content.Controls.Add(pollCard);
            y += 102;

            // ==== Application section ====
            y = AddSectionHeader(content, "ỨNG DỤNG", y);
            var appCard = CreateCard(new Point(20, y), new Size(504, 84));

            _enableNotificationsCheckBox = MakeCheckBox("Thông báo khi vượt ngưỡng cảnh báo", 14, 14, _settings.EnableNotifications);
            _autoStartCheckBox = MakeCheckBox("Tự chạy cùng Windows", 14, 48, _startupService.IsAutoStartEnabled());

            appCard.Controls.Add(_enableNotificationsCheckBox);
            appCard.Controls.Add(_autoStartCheckBox);
            content.Controls.Add(appCard);

            // ==== Bottom buttons ====
            var buttonPanel = new Panel { Dock = DockStyle.Bottom, Height = 58, BackColor = Theme.Surface };

            // No DialogResult on the button: the click handler is async, and a
            // preset DialogResult would close the dialog before the save finishes.
            // SaveSettings() sets DialogResult.OK itself on success.
            var okButton = new Button { Text = "Lưu", Size = new Size(96, 32) };
            Theme.StylePrimaryButton(okButton);
            okButton.Location = new Point(ClientSize.Width - 220, 13);
            okButton.Click += async (s, e) => await SaveSettings();

            var cancelButton = new Button { Text = "Hủy", Size = new Size(96, 32), DialogResult = DialogResult.Cancel };
            Theme.StyleSecondaryButton(cancelButton);
            cancelButton.Location = new Point(ClientSize.Width - 116, 13);

            buttonPanel.Controls.Add(okButton);
            buttonPanel.Controls.Add(cancelButton);

            Controls.Add(content);
            Controls.Add(buttonPanel);
            AcceptButton = okButton;
            CancelButton = cancelButton;
        }

        private int AddSectionHeader(Control parent, string text, int y)
        {
            parent.Controls.Add(new Label
            {
                Text = text,
                Font = new Font("Segoe UI Semibold", 8.5f),
                ForeColor = Theme.TextSecondary,
                AutoSize = true,
                Location = new Point(22, y)
            });
            return y + 24;
        }

        private Panel CreateCard(Point location, Size size)
        {
            var card = new Panel
            {
                Location = location,
                Size = size,
                BackColor = Theme.Surface
            };
            card.Paint += (s, e) =>
            {
                using var pen = new Pen(Theme.Border);
                e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
            };
            return card;
        }

        private Label MakeLabel(string text, int x, int y, bool secondary = false)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Location = new Point(x, y),
                ForeColor = secondary ? Theme.TextSecondary : Theme.TextPrimary,
                Font = Theme.BodyFont
            };
        }

        private CheckBox MakeCheckBox(string text, int x, int y, bool isChecked)
        {
            return new CheckBox
            {
                Text = text,
                Checked = isChecked,
                AutoSize = true,
                Location = new Point(x, y),
                ForeColor = Theme.TextPrimary,
                Font = Theme.BodyFont
            };
        }

        private void UpdateThresholdLabel()
        {
            if (_warningThresholdSlider != null && _thresholdValueLabel != null)
            {
                _thresholdValueLabel.Text = $"{_warningThresholdSlider.Value}%";
            }
        }

        private void ShowLoginHelp()
        {
            MessageBox.Show(
                "App dùng chung tài khoản với Claude Code — không cần nhập key thủ công.\n\n" +
                "Nếu đã cài Claude Code và đang dùng bình thường: không cần làm gì,\n" +
                "chỉ cần bấm \"Test kết nối\".\n\n" +
                "Nếu chưa đăng nhập:\n" +
                "1. Mở terminal, chạy lệnh: claude\n" +
                "2. Gõ /login và làm theo hướng dẫn trên trình duyệt\n" +
                "3. Quay lại đây bấm \"Test kết nối\"\n\n" +
                "⚠️ Token sẽ tự refresh khi bạn dùng Claude Code. Nếu lâu ngày không\n" +
                "dùng và app báo token hết hạn, chỉ cần mở Claude Code chạy một lệnh bất kỳ.",
                "Hướng dẫn kết nối tài khoản Claude",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async Task TestConnection()
        {
            if (_testConnectionButton == null || _testResultLabel == null)
                return;

            _testConnectionButton.Enabled = false;
            _testResultLabel.ForeColor = Theme.TextSecondary;
            _testResultLabel.Text = "Đang kiểm tra kết nối...";

            try
            {
                var result = await _quotaService.GetCurrentQuotaAsync();

                if (result.IsError)
                {
                    _testResultLabel.Text = $"✕ Kết nối thất bại: {result.Notes}";
                    _testResultLabel.ForeColor = Theme.Danger;
                }
                else
                {
                    _testResultLabel.Text = $"✓ Kết nối thành công! {result.Notes}";
                    _testResultLabel.ForeColor = Theme.Good;
                }
            }
            catch (Exception ex)
            {
                _testResultLabel.Text = $"✕ Lỗi: {ex.Message}";
                _testResultLabel.ForeColor = Theme.Danger;
            }
            finally
            {
                _testConnectionButton.Enabled = true;
            }
        }

        private async Task SaveSettings()
        {
            try
            {
                if (_refreshIntervalBox == null || _warningThresholdSlider == null ||
                    _enableNotificationsCheckBox == null || _autoStartCheckBox == null)
                    return;

                _settings.RefreshIntervalSeconds = (int)_refreshIntervalBox.Value;
                _settings.QuotaWarningThreshold = _warningThresholdSlider.Value;
                _settings.EnableNotifications = _enableNotificationsCheckBox.Checked;

                // Handle auto-start registry
                try
                {
                    if (_autoStartCheckBox.Checked && !_startupService.IsAutoStartEnabled())
                    {
                        _startupService.EnableAutoStart();
                    }
                    else if (!_autoStartCheckBox.Checked && _startupService.IsAutoStartEnabled())
                    {
                        _startupService.DisableAutoStart();
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Cảnh báo: không cập nhật được tự khởi động: {ex.Message}", "Lỗi tự khởi động",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                await _settingsService.SaveSettingsAsync(_settings);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Không lưu được cài đặt: {ex.Message}", "Lỗi",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
