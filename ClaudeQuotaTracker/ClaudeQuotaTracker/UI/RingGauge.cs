using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ClaudeQuotaTracker.UI
{
    /// <summary>
    /// Circular progress gauge: ring with percentage in the middle
    /// and a caption underneath. Used on the status popup.
    /// </summary>
    public class RingGauge : Control
    {
        private double _value;
        private string _caption = string.Empty;
        private string _subText = string.Empty;
        private bool _hasData = true;
        private Color? _fixedRingColor;

        /// <summary>When set, the ring always uses this color instead of the usage-level color.</summary>
        public Color? FixedRingColor
        {
            get => _fixedRingColor;
            set { _fixedRingColor = value; Invalidate(); }
        }

        public double Value
        {
            get => _value;
            set { _value = Math.Max(0, value); Invalidate(); }
        }

        public string Caption
        {
            get => _caption;
            set { _caption = value; Invalidate(); }
        }

        /// <summary>Small line under the caption (e.g. reset time).</summary>
        public string SubText
        {
            get => _subText;
            set { _subText = value; Invalidate(); }
        }

        public bool HasData
        {
            get => _hasData;
            set { _hasData = value; Invalidate(); }
        }

        public RingGauge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(150, 190);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            const int ringThickness = 9;
            int diameter = Math.Min(Width, Height - 44) - ringThickness * 2;
            int x = (Width - diameter) / 2;
            int y = ringThickness;
            var ringRect = new Rectangle(x, y, diameter, diameter);

            var color = _hasData ? (_fixedRingColor ?? Theme.UsageColor(_value)) : Theme.TextSecondary;

            // Track
            using (var track = new Pen(Theme.SurfaceLight, ringThickness))
            {
                g.DrawEllipse(track, ringRect);
            }

            // Progress arc
            if (_hasData && _value > 0)
            {
                var sweep = (float)(Math.Min(_value, 100) / 100.0 * 360.0);
                using var ring = new Pen(color, ringThickness)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                g.DrawArc(ring, ringRect, -90, sweep);
            }

            // Percentage in the middle (Theme fonts are shared — do not dispose)
            var valueText = _hasData ? $"{_value:F0}%" : "--";
            using (var brush = new SolidBrush(Theme.TextPrimary))
            {
                var size = g.MeasureString(valueText, Theme.BigValueFont);
                g.DrawString(valueText, Theme.BigValueFont, brush,
                    x + (diameter - size.Width) / 2f,
                    y + (diameter - size.Height) / 2f);
            }

            // Caption + subtext under the ring
            using (var captionBrush = new SolidBrush(Theme.TextPrimary))
            using (var subBrush = new SolidBrush(Theme.TextSecondary))
            {
                var captionSize = g.MeasureString(_caption, Theme.HeaderFont);
                g.DrawString(_caption, Theme.HeaderFont, captionBrush,
                    (Width - captionSize.Width) / 2f, y + diameter + 12);

                if (!string.IsNullOrEmpty(_subText))
                {
                    var subSize = g.MeasureString(_subText, Theme.SmallFont);
                    g.DrawString(_subText, Theme.SmallFont, subBrush,
                        (Width - subSize.Width) / 2f, y + diameter + 12 + captionSize.Height + 1);
                }
            }
        }
    }
}
