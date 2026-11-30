using System;
using System.Windows;
using System.Windows.Media;

namespace WallpaperStudio.Services
{
    internal static class ThemeService
    {
        private static readonly Color DefaultAccent = Color.FromRgb(124, 156, 255);
        private static Color _ambientColor = DefaultAccent;
        private static Color _canvasColor = Color.FromRgb(11, 14, 20);
        private static Color _sidebarColor = Color.FromRgb(15, 20, 30);
        private static bool _ambientEnabled;
        private static bool _lightTheme;

        public static void Apply(string theme, Color? accent)
        {
            Apply(theme, accent, _ambientEnabled);
        }

        public static void Apply(string theme, Color? accent, bool ambientEnabled)
        {
            _lightTheme = string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase);
            _ambientEnabled = ambientEnabled;
            _canvasColor = _lightTheme ? Color.FromRgb(241, 244, 249) : Color.FromRgb(11, 14, 20);
            _sidebarColor = _lightTheme ? Color.FromRgb(250, 251, 253) : Color.FromRgb(15, 20, 30);
            Set("CanvasBrush", _canvasColor);
            Set("SidebarBrush", _sidebarColor);
            Set("PanelBrush", _lightTheme ? Color.FromRgb(255, 255, 255) : Color.FromRgb(18, 23, 34));
            Set("PanelRaisedBrush", _lightTheme ? Color.FromRgb(247, 249, 252) : Color.FromRgb(23, 30, 43));
            Set("CardBrush", _lightTheme ? Color.FromRgb(255, 255, 255) : Color.FromRgb(20, 27, 39));
            Set("CardBorderBrush", _lightTheme ? Color.FromRgb(215, 222, 232) : Color.FromRgb(39, 51, 70));
            Set("InputBrush", _lightTheme ? Color.FromRgb(255, 255, 255) : Color.FromRgb(21, 28, 40));
            Set("PopupBrush", _lightTheme ? Color.FromRgb(255, 255, 255) : Color.FromRgb(21, 28, 40));
            Set("BorderBrushSoft", _lightTheme ? Color.FromRgb(210, 218, 230) : Color.FromRgb(38, 50, 68));
            Set("TextBrush", _lightTheme ? Color.FromRgb(25, 34, 48) : Color.FromRgb(243, 246, 252));
            Set("BodyTextBrush", _lightTheme ? Color.FromRgb(54, 66, 84) : Color.FromRgb(220, 229, 245));
            Set("MutedBrush", _lightTheme ? Color.FromRgb(99, 111, 129) : Color.FromRgb(146, 157, 176));
            Set("SubtleTextBrush", _lightTheme ? Color.FromRgb(108, 120, 139) : Color.FromRgb(119, 134, 159));
            Color baseAccent = accent ?? DefaultAccent;
            Set("AccentBrush", baseAccent);
            Set("AccentHoverBrush", Lighten(baseAccent, 0.13));
            Set("NavHoverBrush", _lightTheme ? Color.FromRgb(235, 240, 248) : Color.FromRgb(28, 38, 54));
            Set("NavPressedBrush", _lightTheme ? Color.FromRgb(222, 231, 244) : Color.FromRgb(37, 51, 74));
            Set("SecondaryHoverBrush", _lightTheme ? Color.FromRgb(232, 238, 247) : Color.FromRgb(42, 55, 75));
            Set("SecondaryPressedBrush", _lightTheme ? Color.FromRgb(220, 229, 242) : Color.FromRgb(32, 46, 67));
            Set("ComboHoverBrush", _lightTheme ? Color.FromRgb(241, 245, 251) : Color.FromRgb(26, 37, 53));
            Set("ComboPressedBrush", _lightTheme ? Color.FromRgb(229, 236, 247) : Color.FromRgb(32, 46, 67));
            Set("ComboItemHoverBrush", _lightTheme ? Color.FromRgb(231, 238, 248) : Color.FromRgb(38, 54, 77));
            Set("ComboItemSelectedBrush", _lightTheme ? Color.FromRgb(216, 229, 247) : Color.FromRgb(48, 69, 101));
            Set("ComboItemHoverForegroundBrush", _lightTheme ? Color.FromRgb(30, 43, 63) : Color.FromRgb(255, 255, 255));
            Set("ComboItemSelectedForegroundBrush", _lightTheme ? Color.FromRgb(25, 39, 60) : Color.FromRgb(255, 255, 255));
            Set("NavHoverForegroundBrush", _lightTheme ? Color.FromRgb(25, 34, 48) : Color.FromRgb(255, 255, 255));
            Set("DialogOverlayBrush", Color.FromArgb(178, 0, 0, 0));
            if (accent.HasValue) _ambientColor = accent.Value;
            ApplyAmbientBrushes();
        }

        public static void SetDynamicAccent(Color color)
        {
            Application app = Application.Current;
            if (app == null) return;
            if (!app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.BeginInvoke(new Action(() => SetDynamicAccent(color)));
                return;
            }
            app.Resources["AccentBrush"] = new SolidColorBrush(color);
            app.Resources["AccentHoverBrush"] = new SolidColorBrush(Lighten(color, 0.13));
            _ambientColor = color;
            ApplyAmbientBrushes();
        }

        public static void SetAmbientColor(Color color)
        {
            Application app = Application.Current;
            if (app == null) return;
            if (!app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.BeginInvoke(new Action(() => SetAmbientColor(color)));
                return;
            }
            _ambientColor = color;
            ApplyAmbientBrushes();
        }

        private static void ApplyAmbientBrushes()
        {
            Application app = Application.Current;
            if (app == null) return;
            if (!_ambientEnabled)
            {
                app.Resources["AmbientCanvasBrush"] = new SolidColorBrush(_canvasColor);
                app.Resources["AmbientSidebarBrush"] = new SolidColorBrush(_sidebarColor);
                return;
            }

            Color canvasTint = Blend(_canvasColor, _ambientColor, _lightTheme ? 0.045 : 0.075);
            Color sidebarTint = Blend(_sidebarColor, _ambientColor, _lightTheme ? 0.055 : 0.09);
            LinearGradientBrush canvas = new LinearGradientBrush();
            canvas.StartPoint = new Point(0, 0);
            canvas.EndPoint = new Point(1, 1);
            canvas.GradientStops.Add(new GradientStop(canvasTint, 0));
            canvas.GradientStops.Add(new GradientStop(_canvasColor, 0.56));
            canvas.GradientStops.Add(new GradientStop(Blend(_canvasColor, _ambientColor, 0.025), 1));
            LinearGradientBrush sidebar = new LinearGradientBrush();
            sidebar.StartPoint = new Point(0, 0);
            sidebar.EndPoint = new Point(1, 1);
            sidebar.GradientStops.Add(new GradientStop(sidebarTint, 0));
            sidebar.GradientStops.Add(new GradientStop(_sidebarColor, 1));
            canvas.Freeze();
            sidebar.Freeze();
            app.Resources["AmbientCanvasBrush"] = canvas;
            app.Resources["AmbientSidebarBrush"] = sidebar;
        }

        private static void Set(string key, Color color)
        {
            if (Application.Current == null) return;
            SolidColorBrush brush = Application.Current.Resources[key] as SolidColorBrush;
            if (brush == null || brush.IsFrozen)
            {
                brush = new SolidColorBrush(color);
                Application.Current.Resources[key] = brush;
            }
            else brush.Color = color;
        }

        private static Color Blend(Color baseColor, Color overlay, double amount)
        {
            amount = Math.Max(0, Math.Min(1, amount));
            return Color.FromRgb(
                (byte)Math.Round(baseColor.R * (1 - amount) + overlay.R * amount),
                (byte)Math.Round(baseColor.G * (1 - amount) + overlay.G * amount),
                (byte)Math.Round(baseColor.B * (1 - amount) + overlay.B * amount));
        }

        private static Color Lighten(Color color, double amount)
        {
            return Color.FromRgb((byte)(color.R + (255 - color.R) * amount),
                (byte)(color.G + (255 - color.G) * amount), (byte)(color.B + (255 - color.B) * amount));
        }
    }
}
