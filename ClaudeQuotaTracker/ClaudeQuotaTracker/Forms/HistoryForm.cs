using ClaudeQuotaTracker.Models;
using ClaudeQuotaTracker.Services;
using ClaudeQuotaTracker.UI;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ClaudeQuotaTracker.Forms
{
    public partial class HistoryForm : Form
    {
        private IQuotaService _quotaService;
        private DataGridView? _dataGridView;
        private Label? _summaryLabel;

        public HistoryForm(IQuotaService quotaService)
        {
            _quotaService = quotaService;
            InitializeComponent();
            LoadHistoryAsync();
        }

        private void InitializeComponent()
        {
            Text = "Lịch sử 7 ngày — Claude Quota Tracker";
            ClientSize = new Size(760, 540);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(560, 360);
            AutoScaleDimensions = new SizeF(7F, 15F);
            AutoScaleMode = AutoScaleMode.Font;
            Theme.ApplyForm(this);

            // Header
            var header = new Panel { Dock = DockStyle.Top, Height = 64, Padding = new Padding(20, 12, 20, 0) };
            var titleLabel = new Label
            {
                Text = "Lịch sử sử dụng",
                Font = Theme.TitleFont,
                ForeColor = Theme.TextPrimary,
                AutoSize = true,
                Location = new Point(20, 10)
            };
            _summaryLabel = new Label
            {
                Text = "Đang tải...",
                Font = Theme.SmallFont,
                ForeColor = Theme.TextSecondary,
                AutoSize = true,
                Location = new Point(22, 38)
            };
            header.Controls.Add(titleLabel);
            header.Controls.Add(_summaryLabel);

            // Grid
            _dataGridView = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BackgroundColor = Theme.Background,
                GridColor = Theme.Border,
                EnableHeadersVisualStyles = false,
                ColumnHeadersHeight = 38,
                RowTemplate = { Height = 32 },
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };

            _dataGridView.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Theme.Surface,
                ForeColor = Theme.TextSecondary,
                Font = Theme.HeaderFont,
                SelectionBackColor = Theme.Surface,
                Padding = new Padding(8, 0, 0, 0)
            };
            _dataGridView.DefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Theme.Background,
                ForeColor = Theme.TextPrimary,
                Font = Theme.BodyFont,
                SelectionBackColor = Theme.SurfaceLight,
                SelectionForeColor = Theme.TextPrimary,
                Padding = new Padding(8, 0, 0, 0)
            };
            _dataGridView.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Theme.Surface,
                ForeColor = Theme.TextPrimary,
                SelectionBackColor = Theme.SurfaceLight
            };

            _dataGridView.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Thời gian",
                DataPropertyName = "Timestamp",
                FillWeight = 24,
                DefaultCellStyle = { Format = "HH:mm dd/MM/yyyy" }
            });
            _dataGridView.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Phiên 5h %",
                DataPropertyName = "FiveHourPercent",
                FillWeight = 14,
                DefaultCellStyle = { Format = "F1" }
            });
            _dataGridView.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Tuần %",
                DataPropertyName = "PercentageUsed",
                FillWeight = 14,
                DefaultCellStyle = { Format = "F1" }
            });
            _dataGridView.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Chi tiết",
                DataPropertyName = "Notes",
                FillWeight = 48
            });

            // Color the percentage cells (5h and weekly) by usage level
            _dataGridView.CellFormatting += (s, e) =>
            {
                if ((e.ColumnIndex == 1 || e.ColumnIndex == 2) && e.Value is double pct && e.CellStyle != null)
                {
                    e.CellStyle.ForeColor = Theme.UsageColor(pct);
                }
            };

            var gridHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 4, 20, 20), BackColor = Theme.Background };
            gridHost.Controls.Add(_dataGridView);

            Controls.Add(gridHost);
            Controls.Add(header);
        }

        private async void LoadHistoryAsync()
        {
            try
            {
                if (_dataGridView == null) return;
                var history = await _quotaService.GetQuotaHistoryAsync(7);
                _dataGridView.DataSource = history;

                if (_summaryLabel != null)
                {
                    var valid = history.Where(h => !h.IsError).ToList();
                    _summaryLabel.Text = valid.Count > 0
                        ? $"{history.Count} bản ghi trong 7 ngày · Weekly cao nhất: {valid.Max(h => h.PercentageUsed):F1}% · Gần nhất: {valid.First().PercentageUsed:F1}%"
                        : $"{history.Count} bản ghi trong 7 ngày";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Không tải được lịch sử: {ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
