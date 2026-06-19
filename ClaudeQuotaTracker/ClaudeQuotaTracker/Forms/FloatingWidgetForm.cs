using ClaudeQuotaTracker.Models;
using ClaudeQuotaTracker.UI;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ClaudeQuotaTracker.Forms
{
    /// <summary>
    /// Floating quota widget rendered as a per-pixel-alpha layered window:
    /// edges are perfectly smooth on any background (no transparency-key fringe).
    /// Outer ring = 5-hour session, inner ring = weekly, center = session %.
    /// </summary>
    public class FloatingWidgetForm : Form
    {
        private const int WidgetSize = 72;

        private double _fiveHourPercent;
        private double _weeklyPercent;
        private bool _hasData;
        private readonly ToolTip _toolTip = new ToolTip();

        private bool _dragging;
        private Point _dragOffset;

        // Attention shake: a short damped horizontal wobble played by moving the
        // window around its resting spot, then snapping back.
        private System.Windows.Forms.Timer? _shakeTimer;
        private Point _shakeAnchor;
        private int _shakeStep;
        // Offset (px) per ~22ms frame — amplitude decays so it settles smoothly
        private static readonly int[] ShakeFrames = { 0, 9, -8, 7, -6, 5, -4, 3, -2, 1, -1, 0 };

        public event EventHandler? WidgetDoubleClick;
        public event EventHandler<Point>? PositionChanged;

        public FloatingWidgetForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(WidgetSize, WidgetSize);

            MouseDown += OnWidgetMouseDown;
            MouseMove += OnWidgetMouseMove;
            MouseUp += OnWidgetMouseUp;
            DoubleClick += (s, e) => WidgetDoubleClick?.Invoke(this, EventArgs.Empty);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED;
                cp.ExStyle |= WS_EX_TOOLWINDOW; // keep out of Alt+Tab
                return cp;
            }
        }

        // Don't steal focus when shown
        protected override bool ShowWithoutActivation => true;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip.Dispose();
                _shakeTimer?.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Render();
        }

        public void UpdateQuota(QuotaData data)
        {
            _hasData = data != null && !data.IsError;
            _fiveHourPercent = data?.FiveHourPercent ?? 0;
            _weeklyPercent = data?.PercentageUsed ?? 0;
            _toolTip.SetToolTip(this, _hasData
                ? $"Phiên 5 giờ: {_fiveHourPercent:F0}% | Tuần: {_weeklyPercent:F0}%"
                : "Chưa có dữ liệu");
            Render();
        }

        public void SetPosition(int x, int y)
        {
            // Keep widget within visible screen bounds
            var screen = Screen.FromPoint(new Point(x, y)).WorkingArea;
            x = Math.Max(screen.Left, Math.Min(x, screen.Right - WidgetSize));
            y = Math.Max(screen.Top, Math.Min(y, screen.Bottom - WidgetSize));
            Location = new Point(x, y);
        }

        // ===== Rendering =====

        private void Render()
        {
            if (!IsHandleCreated) return;

            using var bmp = new Bitmap(WidgetSize, WidgetSize, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                Draw(g);
            }
            PushLayeredBitmap(bmp);
        }

        private void Draw(Graphics g)
        {
            var sessionColor = _hasData ? Theme.UsageColor(_fiveHourPercent) : Color.Silver;
            // Weekly ring keeps a fixed blue so it can't be mistaken for the session ring
            var weeklyColor = _hasData ? Theme.Weekly : Color.Silver;

            // Soft drop shadow behind the disc
            using (var shadowPath = new GraphicsPath())
            {
                shadowPath.AddEllipse(1, 2, WidgetSize - 2, WidgetSize - 2);
                using var shadow = new PathGradientBrush(shadowPath)
                {
                    CenterColor = Color.FromArgb(110, 0, 0, 0),
                    SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) },
                    FocusScales = new PointF(0.7f, 0.7f)
                };
                g.FillPath(shadow, shadowPath);
            }

            // Main disc with a subtle vertical gradient + hairline border
            var disc = new Rectangle(5, 5, WidgetSize - 11, WidgetSize - 11);
            using (var discBrush = new LinearGradientBrush(disc,
                       Color.FromArgb(255, 54, 53, 51),
                       Color.FromArgb(255, 36, 35, 34),
                       LinearGradientMode.Vertical))
            {
                g.FillEllipse(discBrush, disc);
            }
            using (var edge = new Pen(Color.FromArgb(255, 82, 80, 76), 1f))
            {
                g.DrawEllipse(edge, disc);
            }

            // Outer ring: 5-hour session
            var outer = new RectangleF(10.5f, 10.5f, WidgetSize - 22f, WidgetSize - 22f);
            using (var track = new Pen(Color.FromArgb(60, 255, 255, 255), 5f))
            {
                g.DrawEllipse(track, outer.X, outer.Y, outer.Width, outer.Height);
            }
            if (_hasData && _fiveHourPercent > 0)
            {
                var sweep = (float)(Math.Min(_fiveHourPercent, 100) / 100.0 * 360.0);
                using var ring = new Pen(sessionColor, 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(ring, outer.X, outer.Y, outer.Width, outer.Height, -90, sweep);
            }

            // Inner thin ring: weekly
            var inner = new RectangleF(19f, 19f, WidgetSize - 39f, WidgetSize - 39f);
            using (var track = new Pen(Color.FromArgb(38, 255, 255, 255), 2.5f))
            {
                g.DrawEllipse(track, inner.X, inner.Y, inner.Width, inner.Height);
            }
            if (_hasData && _weeklyPercent > 0)
            {
                var sweep = (float)(Math.Min(_weeklyPercent, 100) / 100.0 * 360.0);
                using var ring = new Pen(weeklyColor, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(ring, inner.X, inner.Y, inner.Width, inner.Height, -90, sweep);
            }

            // Center text: session percentage
            var text = _hasData ? $"{Math.Round(_fiveHourPercent)}%" : "--";
            var fontSize = !_hasData || _fiveHourPercent < 100 ? 12.5f : 10.5f;
            using (var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Point))
            using (var brush = new SolidBrush(Color.FromArgb(255, 245, 244, 239)))
            {
                var size = g.MeasureString(text, font);
                g.DrawString(text, font, brush,
                    (WidgetSize - size.Width) / 2f,
                    (WidgetSize - size.Height) / 2f - 0.5f);
            }
        }

        // ===== Layered window plumbing (per-pixel alpha) =====

        private void PushLayeredBitmap(Bitmap bitmap)
        {
            var screenDc = GetDC(IntPtr.Zero);
            var memDc = CreateCompatibleDC(screenDc);
            var hBitmap = IntPtr.Zero;
            var oldBitmap = IntPtr.Zero;

            try
            {
                hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);

                var size = new SIZE(bitmap.Width, bitmap.Height);
                var source = new POINT(0, 0);
                var topPos = new POINT(Left, Top);
                var blend = new BLENDFUNCTION
                {
                    BlendOp = AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = AC_SRC_ALPHA
                };

                UpdateLayeredWindow(Handle, screenDc, ref topPos, ref size,
                    memDc, ref source, 0, ref blend, ULW_ALPHA);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screenDc);
                if (hBitmap != IntPtr.Zero)
                {
                    SelectObject(memDc, oldBitmap);
                    DeleteObject(hBitmap);
                }
                DeleteDC(memDc);
            }
        }

        private const int WS_EX_LAYERED = 0x80000;
        private const int WS_EX_TOOLWINDOW = 0x80;
        private const int ULW_ALPHA = 2;
        private const byte AC_SRC_OVER = 0;
        private const byte AC_SRC_ALPHA = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X, Y;
            public POINT(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int Cx, Cy;
            public SIZE(int cx, int cy) { Cx = cx; Cy = cy; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
            ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc,
            int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        // ===== Dragging =====

        private void OnWidgetMouseDown(object? sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _dragOffset = e.Location;
            }
        }

        private void OnWidgetMouseMove(object? sender, MouseEventArgs e)
        {
            if (_dragging)
            {
                var screenPos = PointToScreen(e.Location);
                Location = new Point(screenPos.X - _dragOffset.X, screenPos.Y - _dragOffset.Y);
            }
        }

        private void OnWidgetMouseUp(object? sender, MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                PositionChanged?.Invoke(this, Location);
            }
        }

        // ===== Attention shake =====

        /// <summary>
        /// Plays a brief horizontal shake to draw attention (e.g. a usage milestone
        /// was crossed). The window returns to exactly where it started, so the saved
        /// position is untouched. Does nothing while hidden or being dragged.
        /// </summary>
        public void Shake()
        {
            if (!IsHandleCreated || !Visible || _dragging) return;

            if (_shakeTimer == null)
            {
                _shakeTimer = new System.Windows.Forms.Timer { Interval = 22 };
                _shakeTimer.Tick += OnShakeTick;
            }
            else if (_shakeTimer.Enabled)
            {
                // A shake is already running — restore the true resting spot first
                // so a retrigger doesn't compound the current offset into the anchor.
                _shakeTimer.Stop();
                Location = _shakeAnchor;
            }

            _shakeAnchor = Location;
            _shakeStep = 0;
            _shakeTimer.Start();
        }

        private void OnShakeTick(object? sender, EventArgs e)
        {
            // Abort cleanly if the user grabbed the widget mid-shake
            if (_shakeStep >= ShakeFrames.Length || _dragging)
            {
                _shakeTimer!.Stop();
                if (!_dragging) Location = _shakeAnchor;
                return;
            }

            Location = new Point(_shakeAnchor.X + ShakeFrames[_shakeStep], _shakeAnchor.Y);
            _shakeStep++;
        }
    }
}
