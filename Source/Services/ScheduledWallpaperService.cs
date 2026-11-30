using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using WallpaperStudio.Models;

namespace WallpaperStudio.Services
{
    internal sealed class ScheduledWallpaper
    {
        public string Id { get; set; }
        public string WallpaperId { get; set; }
        public string Sha256 { get; set; }
        public string Name { get; set; }
        public DateTime RunAtLocal { get; set; }
    }

    /// <summary>
    /// One-time wallpaper schedules. Each schedule is stored locally and registered
    /// as a limited-privilege, interactive Task Scheduler item for the current user.
    /// No Windows service, driver, elevation, or network connection is used.
    /// </summary>
    internal static class ScheduledWallpaperService
    {
        private const string TaskPrefix = "WallpaperStudio_Scheduled_";
        private static readonly TimeSpan TaskTimeout = TimeSpan.FromSeconds(20);

        public static ScheduledWallpaper FindForWallpaper(string wallpaperId)
        {
            return LoadAll().FirstOrDefault(x => string.Equals(x.WallpaperId, wallpaperId, StringComparison.OrdinalIgnoreCase));
        }

        public static IList<ScheduledWallpaper> LoadAll()
        {
            AppPaths.EnsureCreated();
            List<ScheduledWallpaper> result = new List<ScheduledWallpaper>();
            if (!File.Exists(AppPaths.ScheduledFile)) return result;
            try
            {
                foreach (string line in File.ReadAllLines(AppPaths.ScheduledFile))
                {
                    string[] parts = line.Split('|');
                    if (parts.Length != 5) continue;
                    DateTime parsed;
                    if (!DateTime.TryParseExact(parts[3], "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out parsed)) continue;
                    ScheduledWallpaper entry = new ScheduledWallpaper
                    {
                        Id = parts[0],
                        WallpaperId = Decode(parts[1]),
                        Sha256 = parts[2],
                        RunAtLocal = DateTime.SpecifyKind(parsed, DateTimeKind.Local),
                        Name = Decode(parts[4])
                    };
                    if (IsSafeId(entry.Id) && !string.IsNullOrWhiteSpace(entry.WallpaperId) &&
                        entry.Sha256.Length == 64 && entry.Sha256.All(Uri.IsHexDigit))
                        result.Add(entry);
                }
            }
            catch (Exception ex) { AppLogger.Error("The local scheduled-wallpaper list could not be read.", ex); }
            return result;
        }

        public static ScheduledWallpaper Schedule(WallpaperItem wallpaper, DateTime runAtLocal)
        {
            if (wallpaper == null || string.IsNullOrWhiteSpace(wallpaper.FilePath))
                throw new InvalidOperationException("The selected wallpaper is no longer available.");
            new WallpaperLibraryService().EnsureAvailableFile(wallpaper);
            if (!File.Exists(wallpaper.FilePath)) throw new InvalidOperationException("The selected wallpaper is no longer available.");
            DateTime local = DateTime.SpecifyKind(runAtLocal, DateTimeKind.Local);
            if (local <= DateTime.Now.AddMinutes(1))
                throw new ArgumentOutOfRangeException("runAtLocal", "Choose a time at least two minutes in the future.");
            string actualHash = ImageFilePolicy.ComputeSha256(wallpaper.FilePath);
            if (!string.Equals(actualHash, wallpaper.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The selected wallpaper failed its local integrity check and cannot be scheduled.");

            List<ScheduledWallpaper> entries = LoadAll().ToList();
            ScheduledWallpaper existing = entries.FirstOrDefault(x =>
                string.Equals(x.WallpaperId, wallpaper.Id, StringComparison.OrdinalIgnoreCase));
            if (existing != null) Cancel(existing.Id);

            ScheduledWallpaper entry = new ScheduledWallpaper
            {
                Id = Guid.NewGuid().ToString("N"),
                WallpaperId = wallpaper.Id,
                Sha256 = actualHash,
                Name = wallpaper.Name,
                RunAtLocal = local
            };
            entries = LoadAll().ToList();
            entries.Add(entry);
            SaveAll(entries);
            try
            {
                RegisterTask(entry);
                AppLogger.Info("A one-time local wallpaper schedule was created. ScheduleId=" + entry.Id +
                    "; Name=" + entry.Name + "; LocalTime=" + entry.RunAtLocal.ToString("yyyy-MM-dd HH:mm") +
                    "; TimeZone=" + TimeZoneInfo.Local.Id + "; IsOfficial=" + wallpaper.IsBuiltIn + ".");
                return entry;
            }
            catch
            {
                SaveAll(LoadAll().Where(x => x.Id != entry.Id).ToList());
                TryDeleteTask(entry.Id);
                throw;
            }
        }

        public static void Cancel(string scheduleId)
        {
            if (!IsSafeId(scheduleId)) return;
            List<ScheduledWallpaper> entries = LoadAll().Where(x => x.Id != scheduleId).ToList();
            SaveAll(entries);
            TryDeleteTask(scheduleId);
            AppLogger.Info("A one-time wallpaper schedule was cancelled locally. ScheduleId=" + scheduleId + ".");
        }

        public static void SyncTasksToCurrentExecutable()
        {
            foreach (ScheduledWallpaper entry in LoadAll().Where(x => x.RunAtLocal > DateTime.Now))
            {
                try { RegisterTask(entry); }
                catch (Exception ex) { AppLogger.Error("A future one-time wallpaper task could not be re-registered for the current executable path. ScheduleId=" + entry.Id + ".", ex); }
            }
        }

        public static void RunDue()
        {
            foreach (ScheduledWallpaper entry in LoadAll().Where(x => x.RunAtLocal <= DateTime.Now).OrderBy(x => x.RunAtLocal).ToArray())
            {
                try { RunScheduled(entry.Id); }
                catch (Exception ex) { AppLogger.Error("A due wallpaper schedule could not be completed during startup catch-up. ScheduleId=" + entry.Id + ".", ex); }
            }
        }

        public static void RunScheduled(string scheduleId)
        {
            if (!IsSafeId(scheduleId)) throw new ArgumentException("The scheduled wallpaper identifier is invalid.", "scheduleId");
            bool mutexTaken = false;
            using (Mutex mutex = new Mutex(false, "Local\\WallpaperStudio_WallpaperChange"))
            {
                try
                {
                    try { mutexTaken = mutex.WaitOne(TimeSpan.FromSeconds(30)); }
                    catch (AbandonedMutexException) { mutexTaken = true; AppLogger.Warning("An abandoned scheduled-wallpaper lock was recovered. ScheduleId=" + scheduleId + "."); }
                    if (!mutexTaken) throw new TimeoutException("The scheduled wallpaper is already being processed.");

                    ScheduledWallpaper entry = LoadAll().FirstOrDefault(x => x.Id == scheduleId);
                    if (entry == null)
                    {
                        AppLogger.Info("Scheduled task invocation ignored because its local schedule record no longer exists. ScheduleId=" + scheduleId + ".");
                        TryDeleteTask(scheduleId);
                        return;
                    }
                    if (DateTime.Now < entry.RunAtLocal.AddSeconds(-10))
                    {
                        AppLogger.Warning("A scheduled wallpaper task started early and was ignored. ScheduleId=" + scheduleId + "; RunAt=" + entry.RunAtLocal.ToString("o") + ".");
                        return;
                    }

                    WallpaperLibraryService library = new WallpaperLibraryService();
                    WallpaperItem item = library.LoadAll().FirstOrDefault(x =>
                        string.Equals(x.Id, entry.WallpaperId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(x.Sha256, entry.Sha256, StringComparison.OrdinalIgnoreCase));
                    if (item == null)
                        throw new InvalidDataException("The scheduled image is no longer in the local wallpaper library or its integrity check failed. The schedule was retained for troubleshooting.");

                    IList<MonitorInfo> monitors = MonitorService.GetMonitors();
                    List<WallpaperApplyTarget> targets = new List<WallpaperApplyTarget>();
                    foreach (MonitorInfo monitor in monitors)
                    {
                        DisplayMetrics metrics = DisplayMetricsService.GetForMonitor(monitor);
                        targets.Add(new WallpaperApplyTarget
                        {
                            Monitor = monitor,
                            BitmapPath = library.GetAppliedBitmapPath(item, metrics)
                        });
                    }
                    if (targets.Count == 0) throw new InvalidOperationException("Windows did not report any connected displays.");

                    RecoveryService.BeginOperation("scheduled wallpaper " + item.Name);
                    try { WindowsWallpaperService.ApplyWithFade(targets, true); }
                    finally { RecoveryService.EndOperation("scheduled wallpaper"); }

                    if (item.IsBuiltIn) RotationService.RecordScheduledOfficialWallpaper(item.Id);
                    else RotationService.Disable();
                    SaveAll(LoadAll().Where(x => x.Id != scheduleId).ToList());
                    TryDeleteTask(scheduleId);
                    AppLogger.Info("One-time wallpaper schedule completed successfully. ScheduleId=" + scheduleId +
                        "; Name=" + item.Name + "; TargetCount=" + targets.Count + "; LocalTime=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ".");
                }
                finally { if (mutexTaken) mutex.ReleaseMutex(); }
            }
        }

        private static void RegisterTask(ScheduledWallpaper entry)
        {
            string executable = Assembly.GetEntryAssembly() == null ? null : Assembly.GetEntryAssembly().Location;
            if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
                throw new InvalidOperationException("The current application executable could not be located. Build and run WallpaperStudio.exe before scheduling a wallpaper.");
            string schtasks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe");
            if (!File.Exists(schtasks)) schtasks = "schtasks.exe";
            string taskRunArgument = "\"\\\"" + executable + "\\\" --scheduled " + entry.Id + "\"";
            // schtasks documents /SD as inapplicable to ONCE in some Windows versions.
            // Use a daily time trigger with a local date guard in RunScheduled instead.
            // It no-ops on earlier days and deletes itself immediately after the one-time apply.
            string time = entry.RunAtLocal.ToString("HH:mm", CultureInfo.InvariantCulture);
            string taskName = TaskPrefix + entry.Id;
            string arguments = "/Create /SC DAILY /ST " + time +
                " /TN \"" + taskName + "\" /TR " + taskRunArgument + " /F /IT /RL LIMITED";
            RunTaskScheduler(schtasks, arguments, "register");
        }

        private static void TryDeleteTask(string scheduleId)
        {
            try
            {
                string schtasks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe");
                if (!File.Exists(schtasks)) schtasks = "schtasks.exe";
                RunTaskScheduler(schtasks, "/Delete /TN \"" + TaskPrefix + scheduleId + "\" /F", "remove");
            }
            catch (Exception ex) { AppLogger.Warning("The one-time scheduled task could not be removed. Its command remains harmless because the local record is removed. " + ex.Message); }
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
                    throw new TimeoutException("Windows Task Scheduler timed out while attempting to " + action + " a one-time wallpaper task.");
                }
                System.Threading.Tasks.Task.WaitAll(stdoutTask, stderrTask);
                string output = (stdoutTask.Result + " " + stderrTask.Result).Trim();
                AppLogger.Info("One-time Task Scheduler command finished. Action=" + action + "; ExitCode=" + process.ExitCode + "; Output=" + output + ".");
                if (process.ExitCode != 0 && !(action == "remove" && output.IndexOf("cannot find", StringComparison.OrdinalIgnoreCase) >= 0))
                    throw new InvalidOperationException("Windows Task Scheduler could not " + action + " the one-time wallpaper task. " + output);
            }
        }

        private static void SaveAll(IEnumerable<ScheduledWallpaper> entries)
        {
            AppPaths.EnsureCreated();
            string text = string.Join(Environment.NewLine, (entries ?? Enumerable.Empty<ScheduledWallpaper>()).Select(x =>
                x.Id + "|" + Encode(x.WallpaperId) + "|" + x.Sha256.ToLowerInvariant() + "|" +
                x.RunAtLocal.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "|" + Encode(x.Name)));
            string temp = AppPaths.ScheduledFile + ".tmp";
            File.WriteAllText(temp, text, new System.Text.UTF8Encoding(false));
            if (File.Exists(AppPaths.ScheduledFile)) File.Replace(temp, AppPaths.ScheduledFile, null);
            else File.Move(temp, AppPaths.ScheduledFile);
            AppLogger.Info("Local scheduled wallpaper records saved. Count=" + (entries == null ? 0 : entries.Count()) + ".");
        }

        private static string Encode(string value) { return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value ?? string.Empty)); }
        private static string Decode(string value)
        {
            try { return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(value ?? string.Empty)); }
            catch { return string.Empty; }
        }
        private static bool IsSafeId(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && value.Length == 32 && value.All(Uri.IsHexDigit);
        }
    }
}
