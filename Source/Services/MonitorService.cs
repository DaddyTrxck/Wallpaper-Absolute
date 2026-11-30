using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using WallpaperStudio.Models;

namespace WallpaperStudio.Services
{
    internal static class MonitorService
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IDesktopWallpaper
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID,
                [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
            [return: MarshalAs(UnmanagedType.LPWStr)]
            string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
            [return: MarshalAs(UnmanagedType.LPWStr)]
            string GetMonitorDevicePathAt(uint monitorIndex);
            [return: MarshalAs(UnmanagedType.U4)]
            uint GetMonitorDevicePathCount();
            void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID, out NativeRect displayRect);
            void SetBackgroundColor([MarshalAs(UnmanagedType.U4)] uint color);
            [return: MarshalAs(UnmanagedType.U4)]
            uint GetBackgroundColor();
            void SetPosition([MarshalAs(UnmanagedType.I4)] int position);
            void GetPosition(out int position);
        }

        [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
        private class DesktopWallpaperCom { }

        [DllImport("ole32.dll", PreserveSig = true)]
        private static extern int CoInitializeEx(IntPtr reserved, int coInit);
        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        public static IList<MonitorInfo> GetMonitors()
        {
            List<MonitorInfo> monitors = new List<MonitorInfo>();
            IDesktopWallpaper desktop = null;
            int initResult = CoInitializeEx(IntPtr.Zero, 0);
            bool initializedHere = initResult >= 0;
            if (initResult < 0 && initResult != unchecked((int)0x80010106)) Marshal.ThrowExceptionForHR(initResult);
            try
            {
                desktop = (IDesktopWallpaper)new DesktopWallpaperCom();
                uint count = desktop.GetMonitorDevicePathCount();
                if (count == 0 || count > 16) throw new InvalidOperationException("Windows returned an unexpected monitor count.");
                for (uint index = 0; index < count; index++)
                {
                    string id = desktop.GetMonitorDevicePathAt(index);
                    NativeRect rect;
                    desktop.GetMonitorRECT(id, out rect);
                    int width = rect.Right - rect.Left;
                    int height = rect.Bottom - rect.Top;
                    DisplayMetrics metrics = DisplayMetricsService.GetForBounds(rect.Left, rect.Top, width, height);
                    monitors.Add(new MonitorInfo
                    {
                        DevicePath = id,
                        DisplayName = "Display " + (index + 1).ToString() + " · " + metrics.ResolutionLabel,
                        Left = rect.Left,
                        Top = rect.Top,
                        WidthPixels = width,
                        HeightPixels = height,
                        DpiX = metrics.DpiX,
                        DpiY = metrics.DpiY,
                        ScalePercent = metrics.ScalePercent
                    });
                }
                AppLogger.Info("Physical monitor inventory detected. Count=" + monitors.Count + "; Monitors=" +
                    string.Join("; ", monitors.ConvertAll(x => x.DisplayName)) + ".");
                return monitors;
            }
            catch (Exception ex)
            {
                AppLogger.Error("The per-monitor desktop interface could not enumerate displays. Wallpaper application is disabled rather than guessing a monitor target.", ex);
                return new List<MonitorInfo>();
            }
            finally
            {
                if (desktop != null && Marshal.IsComObject(desktop))
                {
                    try { Marshal.FinalReleaseComObject(desktop); }
                    catch (Exception ex) { AppLogger.Warning("Desktop monitor COM cleanup failed. " + ex.Message); }
                }
                if (initializedHere) CoUninitialize();
            }
        }

        internal static IDesktopWallpaper CreateDesktopWallpaper()
        {
            return (IDesktopWallpaper)new DesktopWallpaperCom();
        }

        internal static void ReleaseDesktopWallpaper(IDesktopWallpaper desktop)
        {
            if (desktop != null && Marshal.IsComObject(desktop))
            {
                try { Marshal.FinalReleaseComObject(desktop); }
                catch (Exception ex) { AppLogger.Warning("Desktop wallpaper COM cleanup failed. " + ex.Message); }
            }
        }
    }
}
