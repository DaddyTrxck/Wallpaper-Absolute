using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using WallpaperStudio.Models;

namespace WallpaperStudio.Services
{
    /// <summary>Uses the native Windows desktop wallpaper COM interface (Windows 8+).</summary>
    internal static class WindowsWallpaperService
    {
        private const int CoInitMultithreaded = 0x0;
        private const int RpcEChangedMode = unchecked((int)0x80010106);
        private const int FillPosition = 4;
        private const int TransitionSteps = 5;
        private const int TransitionDelayMilliseconds = 72;

        [DllImport("ole32.dll", PreserveSig = true)]
        private static extern int CoInitializeEx(IntPtr reserved, int coInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        public static void ApplyWithFade(IList<WallpaperApplyTarget> targets, bool transition)
        {
            if (targets == null || targets.Count == 0)
                throw new ArgumentException("At least one target display is required.", "targets");
            foreach (WallpaperApplyTarget target in targets)
            {
                if (target == null || target.Monitor == null || string.IsNullOrWhiteSpace(target.BitmapPath) || !File.Exists(target.BitmapPath))
                    throw new FileNotFoundException("A monitor-sized wallpaper bitmap is missing.");
            }

            int initResult = CoInitializeEx(IntPtr.Zero, CoInitMultithreaded);
            bool initializedHere = initResult >= 0;
            if (initResult < 0 && initResult != RpcEChangedMode) Marshal.ThrowExceptionForHR(initResult);

            MonitorService.IDesktopWallpaper desktop = null;
            Dictionary<string, string> previous = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<string> transitionFiles = new List<string>();
            int previousPosition = FillPosition;
            bool previousPositionRead = false;
            try
            {
                desktop = MonitorService.CreateDesktopWallpaper();
                try { desktop.GetPosition(out previousPosition); previousPositionRead = true; }
                catch (Exception ex) { AppLogger.Warning("The previous Windows wallpaper placement could not be read; a failed operation may leave the Fill placement active. " + ex.Message); }
                foreach (WallpaperApplyTarget target in targets)
                {
                    string key = target.Monitor.DevicePath ?? string.Empty;
                    string current = string.Empty;
                    try { current = desktop.GetWallpaper(target.Monitor.DevicePath); }
                    catch (Exception ex) { AppLogger.Warning("Current wallpaper path could not be read for " + target.DisplayName + ". " + ex.Message); }
                    previous[key] = current;
                }

                // Fill mode is appropriate because each target bitmap has already been rendered
                // to that monitor's exact physical pixel aspect ratio.
                desktop.SetPosition(FillPosition);
                if (transition)
                {
                    for (int step = 1; step <= TransitionSteps; step++)
                    {
                        double progress = step / (double)TransitionSteps;
                        foreach (WallpaperApplyTarget target in targets)
                        {
                            string previousPath;
                            previous.TryGetValue(target.Monitor.DevicePath ?? string.Empty, out previousPath);
                            string framePath = Path.Combine(AppPaths.TransitionCache,
                                Guid.NewGuid().ToString("N") + "_" + step.ToString("00") + ".jpg");
                            ImageFilePolicy.CreateTransitionBitmap(previousPath, target.BitmapPath, framePath,
                                target.Monitor.WidthPixels, target.Monitor.HeightPixels, progress);
                            transitionFiles.Add(framePath);
                            desktop.SetWallpaper(target.Monitor.DevicePath, framePath);
                        }
                        Thread.Sleep(TransitionDelayMilliseconds);
                    }
                }

                foreach (WallpaperApplyTarget target in targets)
                    desktop.SetWallpaper(target.Monitor.DevicePath, target.BitmapPath);

                AppliedCacheService.RefreshActiveFromWindows(desktop);
                AppLogger.Info("Windows desktop wallpaper updated through IDesktopWallpaper. MonitorCount=" + targets.Count +
                    "; Transition=" + transition + "; Displays=" + string.Join("; ", TargetLabels(targets)) + ".");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Native desktop wallpaper update failed. Attempting to restore each affected monitor's previous wallpaper.", ex);
                if (desktop != null)
                {
                    foreach (WallpaperApplyTarget target in targets)
                    {
                        string oldPath;
                        if (previous.TryGetValue(target.Monitor.DevicePath ?? string.Empty, out oldPath) &&
                            !string.IsNullOrWhiteSpace(oldPath) && File.Exists(oldPath))
                        {
                            try { desktop.SetWallpaper(target.Monitor.DevicePath, oldPath); }
                            catch (Exception rollbackEx) { AppLogger.Error("A monitor's previous wallpaper could not be restored. Display=" + target.DisplayName + ".", rollbackEx); }
                        }
                    }
                    if (previousPositionRead)
                    {
                        try { desktop.SetPosition(previousPosition); }
                        catch (Exception positionRollbackEx) { AppLogger.Error("Windows wallpaper placement could not be restored after a failed wallpaper change.", positionRollbackEx); }
                    }
                }
                throw;
            }
            finally
            {
                if (desktop != null) MonitorService.ReleaseDesktopWallpaper(desktop);
                if (initializedHere) CoUninitialize();
                // Keep the final transition frame briefly; Explorer may still be reading it.
                foreach (string frame in transitionFiles)
                {
                    try { File.SetLastWriteTimeUtc(frame, DateTime.UtcNow.AddDays(-2)); }
                    catch (Exception ex) { AppLogger.Warning("A transition frame could not be marked for cache cleanup. " + ex.Message); }
                }
            }
        }

        private static IEnumerable<string> TargetLabels(IList<WallpaperApplyTarget> targets)
        {
            foreach (WallpaperApplyTarget target in targets) yield return target.DisplayName + "=" + target.Monitor.ResolutionLabel;
        }
    }
}
