using ClaudeQuotaTracker.Models;
using ClaudeQuotaTracker.UI;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace ClaudeQuotaTracker.Forms
{
    /// <summary>
    /// Borderless status card shown when clicking the tray icon.
    /// Displays two ring gauges (5-hour window and weekly window),
    /// appears near the tray and closes when it loses focus.
    /// </summary>
    public partial class PopupForm : Form
    {
        private QuotaData _quotaData;
        private Panel? _body;
        private bool _dragging;
        private Point _dragOffset;

        public PopupForm(QuotaData quotaData)
        {
            _quotaData = quotaData;
            InitializeComponent();
        }

        /// <summary>Replaces the displayed data (called after an on-demand refresh).</summary>
        public void UpdateData(QuotaData quotaData)
        {
            _quotaData = quotaData;
            if (_body == null || IsDisposed) return;
            _body.SuspendLayout();
            // Controls.Clear() only detaches — dispose the old controls so
            // repeated refreshes don't leak GDI handles
            while (_body.Controls.Count > 0)
            {
                var old = _body.Controls[0];
                _body.Controls.RemoveAt(0);
                old.Dispose();
            }
            FillBody(_body);
            _body.ResumeLayout();
        }

        private void InitializeComponent()
        {
            Text = "Claude Quota Status";
            ClientSize = new Size(390, 300);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            Theme.ApplyForm(this);

            // Bottom-right of the working area, near the system tray
            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
            Location = new Point(area.Right - Width - 12, area.Bottom - Height - 12);

            // ==== Title bar ====
            var titleBar = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Theme.Background };

            var titleDot = new Label
            {
                Text = "●",
                ForeColor = _quotaData.IsError ? Theme.TextSecondary : Theme.UsageColor(_quotaData.PercentageUsed),
                Font = new Font("Segoe UI", 11f),
                AutoSize = true,
                Location = new Point(14, 12)
            };
            var titleLabel = new Label
            {
                Text = "Claude Quota",
                Font = Theme.TitleFont,
                ForeColor = Theme.TextPrimary,
                AutoSize = true,
                Location = new Point(34, 8)
            };
            var closeButton = new Label
            {
                Text = "✕",
                Font = new Font("Segoe UI", 11f),
                ForeColor = Theme.TextSecondary,
                AutoSize = false,
                Size = new Size(34, 30),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(ClientSize.Width - 40, 7),
                Cursor = Cursors.Hand
            };
            closeButton.Click += (s, e) => Close();
            closeButton.MouseEnter += (s, e) => closeButton.ForeColor = Theme.TextPrimary;
            closeButton.MouseLeave += (s, e) => closeButton.ForeColor = Theme.TextSecondary;

            titleBar.Controls.Add(titleDot);
            titleBar.Controls.Add(titleLabel);
            titleBar.Controls.Add(closeButton);

            // Drag form by the title bar
            titleBar.MouseDown += (s, e) => { _dragging = true; _dragOffset = e.Location; };
            titleBar.MouseMove += (s, e) =>
            {
                if (_dragging)
                {
                    var p = PointToScreen(new Point(e.X, e.Y));
                    Location = new Point(p.X - _dragOffset.X, p.Y - _dragOffset.Y);
                }
            };
            titleBar.MouseUp += (s, e) => _dragging = false;

            _body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
            FillBody(_body);
            Controls.Add(_body);
            Controls.Add(titleBar);

            // Behaviors: Esc closes, losing focus closes
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Deactivate += (s, e) => BeginInvoke(new Action(Close));

            Theme.ApplyRoundedCorners(this);
        }

        private void FillBody(Panel body)
        {
            if (_quotaData.IsError)
            {
                var errorIcon = new Label
                {
                    Text = "⚠",
                    Font = new Font("Segoe UI", 26f),
                    ForeColor = Theme.Warn,
                    AutoSize = true,
                    Location = new Point(175, 50)
                };
                var errorLabel = new Label
                {
                    Text = _quotaData.Notes,
                    Font = Theme.BodyFont,
                    ForeColor = Theme.TextPrimary,
                    TextAlign = ContentAlignment.MiddleCenter,
                    AutoSize = false,
                    Size = new Size(350, 90),
                    Location = new Point(20, 110)
                };
                body.Controls.Add(errorIcon);
                body.Controls.Add(errorLabel);
                return;
            }

            var fiveHourGauge = new RingGauge
            {
                Value = _quotaData.FiveHourPercent,
                Caption = "Phiên 5 giờ",
                SubText = _quotaData.FiveHourResetAt.HasValue
                    ? $"Reset {FormatReset(_quotaData.FiveHourResetAt.Value)}"
                    : string.Empty,
                Location = new Point(28, 8),
                Size = new Size(160, 200)
            };
            var weeklyGauge = new RingGauge
            {
                Value = _quotaData.PercentageUsed,
                Caption = "Tuần",
                FixedRingColor = Theme.Weekly,
                SubText = _quotaData.WeeklyResetAt.HasValue
                    ? $"Reset {FormatReset(_quotaData.WeeklyResetAt.Value)}"
                    : string.Empty,
                Location = new Point(202, 8),
                Size = new Size(160, 200)
            };

            var separator = new Panel
            {
                BackColor = Theme.Border,
                Size = new Size(ClientSize.Width - 48, 1),
                Location = new Point(24, 218)
            };

            var updatedLabel = new Label
            {
                Text = $"Cập nhật lúc {_quotaData.Timestamp:HH:mm:ss · dd/MM/yyyy}",
                Font = Theme.SmallFont,
                ForeColor = Theme.TextSecondary,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(ClientSize.Width, 24),
                Location = new Point(0, 228)
            };

            body.Controls.Add(fiveHourGauge);
            body.Controls.Add(weeklyGauge);
            body.Controls.Add(separator);
            body.Controls.Add(updatedLabel);
        }

        private static string FormatReset(DateTime resetAt)
        {
            return resetAt.Date == DateTime.Today
                ? $"lúc {resetAt:HH:mm}"
                : $"{resetAt:HH:mm dd/MM}";
        }
    }
}
