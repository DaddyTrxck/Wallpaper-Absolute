using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using WallpaperStudio.Models;

namespace WallpaperStudio.Services
{
    internal static class RotationService
    {
        private const string TaskName = "WallpaperStudio_DailyRotation";
        private static readonly TimeSpan TaskTimeout = TimeSpan.FromSeconds(20);

        public static bool IsEnabled()
        {
            return LocalStateService.LoadRotation().Enabled;
        }

        public static void Enable()
        {
            RotationState state = LocalStateService.LoadRotation();
            state.Enabled = true;
            state.LastRotationDate = DateTime.Today;
            LocalStateService.SaveRotation(state);
            try
            {
                RegisterTask();
                AppLogger.Info("Daily wallpaper rotation enabled. Next scheduled local-time run is midnight.");
            }
            catch
            {
                state.Enabled = false;
                LocalStateService.SaveRotation(state);
                TryDeleteTask();
                throw;
            }
        }

        public static void Disable()
        {
            RotationState state = LocalStateService.LoadRotation();
            state.Enabled = false;
            LocalStateService.SaveRotation(state);
            TryDeleteTask();
            AppLogger.Info("Daily wallpaper rotation disabled locally.");
        }

        public static void SyncTaskToCurrentExecutable()
        {
            RotationState state = LocalStateService.LoadRotation();
            if (!state.Enabled) return;
            try
            {
                RegisterTask();
                if (!LocalStateService.LoadRotation().Enabled)
                {
                    TryDeleteTask();
                    AppLogger.Info("Daily rotation was disabled during task synchronization; the stale task was removed.");
                }
            }
            catch (Exception ex) { AppLogger.Error("The daily rotation task could not be refreshed to the current application path.", ex); }
        }

        public static void RecordManualOfficialWallpaper(string wallpaperId)
        {
            RotationState state = LocalStateService.LoadRotation();
            if (string.IsNullOrWhiteSpace(wallpaperId)) return;
            state.CurrentWallpaperId = wallpaperId;
            state.UsedWallpaperIds.Add(wallpaperId);
            LocalStateService.SaveRotation(state);
            AppLogger.Info("Manually applied official wallpaper added to the current non-repeat rotation cycle. Id=" + wallpaperId + ".");
        }

        public static void RecordScheduledOfficialWallpaper(string wallpaperId)
        {
            if (string.IsNullOrWhiteSpace(wallpaperId)) return;
            RotationState state = LocalStateService.LoadRotation();
            state.CurrentWallpaperId = wallpaperId;
            state.UsedWallpaperIds.Add(wallpaperId);
            state.LastRotationDate = DateTime.Now.Date;
            LocalStateService.SaveRotation(state);
            AppLogger.Info("A one-time scheduled official wallpaper was applied and added to the non-repeat rotation cycle. Id=" + wallpaperId + ".");
        }

        public static void RunIfDue()
        {
            bool mutexTaken = false;
            using (Mutex mutex = new Mutex(false, "Local\\WallpaperStudio_WallpaperChange"))
            {
                try
                {
                    try { mutexTaken = mutex.WaitOne(TimeSpan.FromSeconds(30)); }
                    catch (AbandonedMutexException) { mutexTaken = true; AppLogger.Warning("A previous rotation process ended unexpectedly; the abandoned rotation lock was recovered."); }
                    if (!mutexTaken) throw new TimeoutException("The daily rotation lock could not be acquired.");

                    RotationState state = LocalStateService.LoadRotation();
                    DateTime today = DateTime.Now.Date;
                    ScheduledWallpaper pendingOneTime = ScheduledWallpaperService.LoadAll()
                        .FirstOrDefault(x => x.RunAtLocal.Date <= today && x.RunAtLocal <= DateTime.Now.AddMinutes(2));
                    if (pendingOneTime != null)
                    {
                        AppLogger.Info("Daily rotation deferred because a one-time wallpaper schedule is due or overdue. ScheduleId=" + pendingOneTime.Id + "; Name=" + pendingOneTime.Name + ".");
                        return;
                    }
                    if (!state.Enabled)
                    {
                        AppLogger.Info("Scheduled rotation invocation ignored because the local toggle is disabled.");
                        return;
                    }
                    if (state.LastRotationDate.HasValue && state.LastRotationDate.Value.Date >= today)
                    {
                        AppLogger.Info("Scheduled rotation invocation ignored because today's wallpaper has already been selected.");
                        return;
                    }

                    AppLogger.Info("Daily rotation due. LocalDate=" + today.ToString("yyyy-MM-dd") +
                        "; TimeZone=" + TimeZoneInfo.Local.Id + "; LocalTime=" + DateTime.Now.ToString("HH:mm:ss") + ".");
                    WallpaperLibraryService library = new WallpaperLibraryService();
                    IList<WallpaperItem> official = library.LoadOfficial();
                    if (official.Count == 0) throw new InvalidOperationException("No verified official wallpapers are available for daily rotation.");

                    WallpaperItem selected = ChooseNext(official, state);
                    IList<MonitorInfo> monitors = MonitorService.GetMonitors();
                    List<WallpaperApplyTarget> targets = new List<WallpaperApplyTarget>();
                    foreach (MonitorInfo monitor in monitors)
                    {
                        DisplayMetrics display = DisplayMetricsService.GetForMonitor(monitor);
                        string bitmap = library.GetAppliedBitmapPath(selected, display);
                        targets.Add(new WallpaperApplyTarget { Monitor = monitor, BitmapPath = bitmap });
                    }

                    RecoveryService.BeginOperation("daily official wallpaper rotation " + selected.Name);
                    try
                    {
                        WindowsWallpaperService.ApplyWithFade(targets, true);
                        state.UsedWallpaperIds.Add(selected.Id);
                        state.CurrentWallpaperId = selected.Id;
                        state.LastRotationDate = today;
                        LocalStateService.SaveRotation(state);
                        AppLogger.Info("Daily rotation completed successfully. Selected=" + selected.Name +
                            "; Category=" + selected.Category + "; CycleUsed=" + state.UsedWallpaperIds.Count +
                            "; OfficialTotal=" + official.Count + ".");
                    }
                    finally { RecoveryService.EndOperation("daily wallpaper rotation"); }
                }
                finally
                {
                    if (mutexTaken) mutex.ReleaseMutex();
                }
            }
        }

        private static WallpaperItem ChooseNext(IList<WallpaperItem> official, RotationState state)
        {
            List<WallpaperItem> remaining = official.Where(x => !state.UsedWallpaperIds.Contains(x.Id)).ToList();
            if (remaining.Count == 0)
            {
                state.UsedWallpaperIds.Clear();
                if (!string.IsNullOrWhiteSpace(state.CurrentWallpaperId)) state.UsedWallpaperIds.Add(state.CurrentWallpaperId);
                remaining = official.Where(x => !string.Equals(x.Id, state.CurrentWallpaperId, StringComparison.OrdinalIgnoreCase)).ToList();
                if (remaining.Count == 0) remaining = official.ToList();
                AppLogger.Info("The official rotation cycle is complete. A new random cycle has started without repeating the immediately previous wallpaper.");
            }
            int index = RandomIndex(remaining.Count);
            WallpaperItem selected = remaining[index];
            AppLogger.Info("Random rotation choice selected. CandidateCount=" + remaining.Count + "; Selected=" + selected.Name + ".");
            return selected;
        }

        private static int RandomIndex(int max)
        {
            if (max <= 1) return 0;
            byte[] bytes = new byte[4];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            uint value = BitConverter.ToUInt32(bytes, 0);
            return (int)(value % (uint)max);
        }

        private static void RegisterTask()
        {
            string executable = Assembly.GetEntryAssembly() == null ? null : Assembly.GetEntryAssembly().Location;
            if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
                throw new InvalidOperationException("The current application executable path could not be determined. Build and run WallpaperStudio.exe before enabling rotation.");
            string schtasks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe");
            if (!File.Exists(schtasks)) schtasks = "schtasks.exe";
            string taskRunArgument = "\"\\\"" + executable + "\\\" --rotate\"";
            string arguments = "/Create /SC DAILY /ST 00:00 /TN \"" + TaskName + "\" /TR " + taskRunArgument + " /F /IT /RL LIMITED";
            RunTaskScheduler(schtasks, arguments, "register");
        }

        private static void TryDeleteTask()
        {
            try
            {
                string schtasks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe");
                if (!File.Exists(schtasks)) schtasks = "schtasks.exe";
                RunTaskScheduler(schtasks, "/Delete /TN \"" + TaskName + "\" /F", "remove");
            }
            catch (Exception ex) { AppLogger.Warning("The local daily rotation task could not be removed; it will no-op because the local rotation setting is disabled. " + ex.Message); }
        }

        private static void RunTaskScheduler(string executable, string arguments, string action)
        {
            ProcessStartInfo info = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using (Process process = Process.Start(info))
            {
                if (process == null) throw new InvalidOperationException("Windows Task Scheduler could not be started.");
                System.Threading.Tasks.Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
                System.Threading.Tasks.Task<string> stderrTask = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit((int)TaskTimeout.TotalMilliseconds))
                {
                    try { process.Kill(); } catch { }
                    throw new TimeoutException("The Windows Task Scheduler command timed out while attempting to " + action + " the local rotation task.");
                }
                System.Threading.Tasks.Task.WaitAll(stdoutTask, stderrTask);
                string stdout = stdoutTask.Result;
                string stderr = stderrTask.Result;
                AppLogger.Info("Windows Task Scheduler command completed. Action=" + action + "; ExitCode=" + process.ExitCode +
                    "; Output=" + (stdout + " " + stderr).Trim());
                if (process.ExitCode != 0 && !(action == "remove" && (stdout + stderr).IndexOf("cannot find", StringComparison.OrdinalIgnoreCase) >= 0))
                    throw new InvalidOperationException("Windows Task Scheduler could not " + action + " the daily wallpaper rotation task. " + (stderr + " " + stdout).Trim());
            }
        }
    }
}
