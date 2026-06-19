using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ClaudeQuotaTracker.UI
{
    /// <summary>
    /// Shared dark theme inspired by Claude's brand palette.
    /// All forms pull colors/fonts from here so the app looks consistent.
    /// </summary>
    public static class Theme
    {
        // Palette
        public static readonly Color Background = Color.FromArgb(38, 37, 36);      // dark warm gray
        public static readonly Color Surface = Color.FromArgb(48, 47, 46);
        public static readonly Color SurfaceLight = Color.FromArgb(60, 59, 57);
        public static readonly Color Border = Color.FromArgb(74, 72, 70);
        public static readonly Color TextPrimary = Color.FromArgb(245, 244, 239);
        public static readonly Color TextSecondary = Color.FromArgb(165, 162, 155);
        public static readonly Color Accent = Color.FromArgb(217, 119, 87);        // Claude orange
        public static readonly Color AccentHover = Color.FromArgb(230, 140, 110);
        public static readonly Color Good = Color.FromArgb(98, 205, 132);
        public static readonly Color Warn = Color.FromArgb(240, 173, 78);
        public static readonly Color Danger = Color.FromArgb(237, 96, 90);

        /// <summary>Fixed identity color for the weekly window (matches claude.ai's blue bars).</summary>
        public static readonly Color Weekly = Color.FromArgb(86, 156, 214);

        // Fonts — shared cached instances (app-lifetime). Never dispose these;
        // the old get-only properties allocated a new GDI font on every access.
        public static readonly Font TitleFont = new Font("Segoe UI Semibold", 13f);
        public static readonly Font HeaderFont = new Font("Segoe UI Semibold", 10.5f);
        public static readonly Font BodyFont = new Font("Segoe UI", 9.5f);
        public static readonly Font SmallFont = new Font("Segoe UI", 8.5f);
        public static readonly Font BigValueFont = new Font("Segoe UI", 19f, FontStyle.Bold);

        /// <summary>Color representing how "hot" the usage is.</summary>
        public static Color UsageColor(double percent)
        {
            if (percent >= 85) return Danger;
            if (percent >= 70) return Warn;
            return Good;
        }

        public static void ApplyForm(Form form)
        {
            form.BackColor = Background;
            form.ForeColor = TextPrimary;
            form.Font = BodyFont;
        }

        public static void StylePrimaryButton(Button button)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = Accent;
            button.ForeColor = Color.White;
            button.Font = HeaderFont;
            button.Cursor = Cursors.Hand;
            button.FlatAppearance.MouseOverBackColor = AccentHover;
        }

        public static void StyleSecondaryButton(Button button)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Border;
            button.FlatAppearance.BorderSize = 1;
            button.BackColor = Surface;
            button.ForeColor = TextPrimary;
            button.Font = BodyFont;
            button.Cursor = Cursors.Hand;
            button.FlatAppearance.MouseOverBackColor = SurfaceLight;
        }

        public static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>Clips a borderless form to a rounded rectangle.</summary>
        public static void ApplyRoundedCorners(Form form, int radius = 12)
        {
            using var path = RoundedRect(new Rectangle(0, 0, form.Width, form.Height), radius);
            form.Region = new Region(path);
        }
    }
}
