using System;
using System.IO;
using System.Linq;
using System.Text;

namespace WallpaperStudio.Services
{
    internal sealed class DiagnosticsReport
    {
        public string Health { get; set; }
        public string Summary { get; set; }
        public string RecentLogText { get; set; }
        public int WarningCount { get; set; }
        public int ErrorCount { get; set; }
        public string LatestLogName { get; set; }
    }

    internal static class DiagnosticsService
    {
        public static DiagnosticsReport Capture(ResourceSnapshot resources)
        {
            AppPaths.EnsureCreated();
            FileInfo[] logs = new DirectoryInfo(AppPaths.Logs).GetFiles("app_*.txt", SearchOption.TopDirectoryOnly)
                .OrderByDescending(x => x.LastWriteTimeUtc).Take(12).ToArray();
            string latestText = logs.Length == 0 ? "No application logs have been created yet." : ReadTail(logs[0].FullName, 80 * 1024);
            int errors = latestText.Split(new[] { "[ERROR]" }, StringSplitOptions.None).Length - 1;
            int warnings = latestText.Split(new[] { "[WARN]" }, StringSplitOptions.None).Length - 1;
            string health = "Healthy";
            if (resources != null && (resources.MemoryUsedPercent >= 92 || resources.ProcessWorkingSetBytes >= 1024L * 1024L * 1024L))
                health = "Attention recommended";
            if (errors > 0) health = "Review recent errors";
            StorageUsageReport storage = StorageManagerService.Capture();
            string summary = "Version " + typeof(App).Assembly.GetName().Version + Environment.NewLine +
                "Operating system: " + Environment.OSVersion + Environment.NewLine +
                "Process: " + (Environment.Is64BitProcess ? "64-bit" : "32-bit") + Environment.NewLine +
                "Memory: " + (resources == null ? "Not available" : resources.Summary + " · Managed " + StorageUsageReport.Format(resources.ManagedBytes)) + Environment.NewLine +
                "Recent session logs: " + logs.Length + Environment.NewLine +
                "Warnings in latest log: " + warnings + Environment.NewLine +
                "Errors in latest log: " + errors + Environment.NewLine +
                "Cache files: " + storage.CacheFiles + " (" + StorageUsageReport.Format(storage.CacheBytes) + ")" + Environment.NewLine +
                "Backups: " + storage.BackupFiles + Environment.NewLine +
                "Latest backup: " + (storage.LatestBackup.HasValue ? storage.LatestBackup.Value.ToString("yyyy-MM-dd HH:mm") : "None") + Environment.NewLine +
                "Data location: " + AppPaths.Root;
            return new DiagnosticsReport
            {
                Health = health,
                Summary = summary,
                RecentLogText = latestText,
                WarningCount = warnings,
                ErrorCount = errors,
                LatestLogName = logs.Length == 0 ? "None" : logs[0].Name
            };
        }

        private static string ReadTail(string path, int maximumBytes)
        {
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start = Math.Max(0, stream.Length - maximumBytes);
                    stream.Position = start;
                    using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true, 4096, true))
                    {
                        string text = reader.ReadToEnd();
                        int firstBreak = text.IndexOf('\n');
                        if (start > 0 && firstBreak >= 0) text = text.Substring(firstBreak + 1);
                        return text.Length == 0 ? "The latest application log is empty." : text;
                    }
                }
            }
            catch (Exception ex) { return "The latest log could not be read. " + ex.Message; }
        }
    }
}
