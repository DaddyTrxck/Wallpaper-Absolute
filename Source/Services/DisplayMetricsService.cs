using System;
using System.Runtime.InteropServices;
using WallpaperStudio.Models;

namespace WallpaperStudio.Services
{
    internal sealed class DisplayMetrics
    {
        public int WidthPixels { get; set; }
        public int HeightPixels { get; set; }
        public uint DpiX { get; set; }
        public uint DpiY { get; set; }
        public int ScalePercent { get; set; }
        public string ResolutionLabel { get { return WidthPixels.ToString() + " × " + HeightPixels.ToString(); } }
        public string ScaleLabel { get { return ScalePercent.ToString() + "% display scale"; } }
    }

    internal static class DisplayMetricsService
    {
        private const uint MonitorDefaultToNull = 0;
        private const int MdtEffectiveDpi = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X; public int Y; }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

        public static DisplayMetrics GetPrimaryDisplay()
        {
            return GetForBounds(0, 0, NativePrimaryWidth(), NativePrimaryHeight());
        }

        public static DisplayMetrics GetForMonitor(MonitorInfo monitor)
        {
            if (monitor == null) throw new ArgumentNullException("monitor");
            return GetForBounds(monitor.Left, monitor.Top, monitor.WidthPixels, monitor.HeightPixels);
        }

        public static DisplayMetrics GetForBounds(int left, int top, int width, int height)
        {
            if (width <= 0 || height <= 0 || width > 16000 || height > 16000 || (long)width * height > 50000000L)
                throw new InvalidOperationException("Windows returned an invalid or unsupported display resolution.");

            uint dpiX = 96, dpiY = 96;
            try
            {
                NativePoint center = new NativePoint { X = left + width / 2, Y = top + height / 2 };
                IntPtr handle = MonitorFromPoint(center, MonitorDefaultToNull);
                if (handle != IntPtr.Zero)
                {
                    uint x, y;
                    int result = GetDpiForMonitor(handle, MdtEffectiveDpi, out x, out y);
                    if (result == 0 && x >= 48 && x <= 768 && y >= 48 && y <= 768)
                    {
                        dpiX = x;
                        dpiY = y;
                    }
                }
            }
            catch (DllNotFoundException) { AppLogger.Warning("The optional monitor DPI helper is unavailable; display scale label uses 100%."); }
            catch (EntryPointNotFoundException) { AppLogger.Warning("The optional monitor DPI entry point is unavailable; display scale label uses 100%."); }
            catch (Exception ex) { AppLogger.Warning("A monitor's effective DPI could not be read. " + ex.Message); }

            return new DisplayMetrics
            {
                WidthPixels = width,
                HeightPixels = height,
                DpiX = dpiX,
                DpiY = dpiY,
                ScalePercent = (int)Math.Round((dpiX / 96.0) * 100.0, MidpointRounding.AwayFromZero)
            };
        }

        private static int NativePrimaryWidth()
        {
            return GetSystemMetric(0);
        }
        private static int NativePrimaryHeight()
        {
            return GetSystemMetric(1);
        }
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);
        private static int GetSystemMetric(int index) { return GetSystemMetrics(index); }
    }
}
