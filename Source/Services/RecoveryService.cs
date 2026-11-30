using System;
using System.IO;

namespace WallpaperStudio.Services
{
    internal static class RecoveryService
    {
        private static readonly TimeSpan StaleTemporaryAge = TimeSpan.FromHours(6);
        private static readonly TimeSpan StaleJournalAge = TimeSpan.FromHours(1);

        public static void BeginOperation(string operation)
        {
            try
            {
                AppPaths.EnsureCreated();
                string value = DateTime.Now.ToString("o") + "|" + (operation ?? "Unknown operation");
                string temp = AppPaths.RecoveryFile + ".tmp";
                File.WriteAllText(temp, value);
                if (File.Exists(AppPaths.RecoveryFile)) File.Replace(temp, AppPaths.RecoveryFile, null);
                else File.Move(temp, AppPaths.RecoveryFile);
                AppLogger.Info("Operation journal opened. Operation=" + operation + ".");
            }
            catch (Exception ex) { AppLogger.Error("Could not write the local recovery journal.", ex); }
        }

        public static void EndOperation(string operation)
        {
            try
            {
                if (File.Exists(AppPaths.RecoveryFile)) File.Delete(AppPaths.RecoveryFile);
                if (File.Exists(AppPaths.RecoveryFile + ".tmp")) File.Delete(AppPaths.RecoveryFile + ".tmp");
                AppLogger.Info("Operation journal closed. Operation=" + operation + ".");
            }
            catch (Exception ex) { AppLogger.Error("Could not clear the local recovery journal.", ex); }
        }

        public static void Recover()
        {
            AppPaths.EnsureCreated();
            try
            {
                if (File.Exists(AppPaths.RecoveryFile))
                {
                    string interrupted = File.ReadAllText(AppPaths.RecoveryFile);
                    DateTime operationStarted;
                    string first = interrupted.Split('|')[0];
                    bool hasTimestamp = DateTime.TryParse(first, null, System.Globalization.DateTimeStyles.RoundtripKind, out operationStarted);
                    if (hasTimestamp && DateTime.Now - operationStarted > StaleJournalAge)
                    {
                        AppLogger.Warning("A previous session appears to have ended during an operation. The journal is stale; temporary cleanup will proceed. Journal=" + interrupted);
                        File.Delete(AppPaths.RecoveryFile);
                    }
                    else
                    {
                        AppLogger.Info("A recent operation journal was found and retained to avoid interfering with another active Wallpaper Studio process.");
                    }
                }

                DateTime cutoff = DateTime.UtcNow - StaleTemporaryAge;
                int removed = 0;
                removed += DeleteStale(AppPaths.ImportTemp, "*", cutoff);
                removed += DeleteStale(AppPaths.Cache, "*.creating", cutoff);
                removed += DeleteStale(AppPaths.Cache, "*.tmp", cutoff);
                removed += DeleteStale(AppPaths.TransitionCache, "*.jpg", DateTime.UtcNow - TimeSpan.FromHours(6));
                if (removed > 0) AppLogger.Info("Crash recovery removed stale temporary files. Count=" + removed + "; AgeThresholdHours=" + StaleTemporaryAge.TotalHours + ".");
            }
            catch (Exception ex) { AppLogger.Error("Startup recovery encountered an error. The existing library was left intact.", ex); }
        }

        private static int DeleteStale(string root, string pattern, DateTime cutoffUtc)
        {
            int removed = 0;
            if (!Directory.Exists(root)) return 0;
            foreach (string file in Directory.GetFiles(root, pattern, SearchOption.AllDirectories))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) >= cutoffUtc) continue;
                    File.Delete(file);
                    removed++;
                }
                catch (Exception ex) { AppLogger.Warning("Stale temporary file could not be removed. File=" + Path.GetFileName(file) + "; " + ex.Message); }
            }
            return removed;
        }
    }
}
