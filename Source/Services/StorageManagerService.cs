using System;
using System.IO;
using System.Linq;

namespace WallpaperStudio.Services
{
    internal sealed class StorageUsageReport
    {
        public long LibraryBytes { get; set; }
        public long CacheBytes { get; set; }
        public long BackupBytes { get; set; }
        public long LogBytes { get; set; }
        public long TotalBytes { get; set; }
        public int WallpaperFiles { get; set; }
        public int CacheFiles { get; set; }
        public int BackupFiles { get; set; }
        public int LogFiles { get; set; }
        public DateTime? LatestBackup { get; set; }

        public string LibraryText { get { return Format(LibraryBytes) + " · " + WallpaperFiles + " files"; } }
        public string CacheText { get { return Format(CacheBytes) + " · " + CacheFiles + " files"; } }
        public string BackupText { get { return Format(BackupBytes) + " · " + BackupFiles + " archives"; } }
        public string LogsText { get { return Format(LogBytes) + " · " + LogFiles + " logs"; } }
        public string TotalText { get { return Format(TotalBytes); } }

        public static string Format(long bytes)
        {
            if (bytes < 0) bytes = 0;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
            return value.ToString(value >= 100 || unit == 0 ? "0" : "0.0") + " " + units[unit];
        }
    }

    internal static class StorageManagerService
    {
        public static StorageUsageReport Capture()
        {
            AppPaths.EnsureCreated();
            DirectoryInfo library = new DirectoryInfo(AppPaths.Library);
            DirectoryInfo cache = new DirectoryInfo(AppPaths.Cache);
            DirectoryInfo backups = new DirectoryInfo(AppPaths.Backups);
            DirectoryInfo logs = new DirectoryInfo(AppPaths.Logs);
            FileInfo[] backupFiles = backups.GetFiles("*.zip", SearchOption.TopDirectoryOnly);
            return new StorageUsageReport
            {
                LibraryBytes = Measure(library),
                CacheBytes = Measure(cache),
                BackupBytes = backupFiles.Sum(x => SafeLength(x)),
                LogBytes = Measure(logs),
                TotalBytes = Measure(new DirectoryInfo(AppPaths.Root)),
                WallpaperFiles = library.GetFiles("*", SearchOption.TopDirectoryOnly).Length,
                CacheFiles = CountFiles(cache),
                BackupFiles = backupFiles.Length,
                LogFiles = logs.GetFiles("*.txt", SearchOption.TopDirectoryOnly).Length,
                LatestBackup = backupFiles.OrderByDescending(x => x.LastWriteTimeUtc).Select(x => (DateTime?)x.LastWriteTime).FirstOrDefault()
            };
        }

        private static int CountFiles(DirectoryInfo directory)
        {
            int count = 0;
            if (!directory.Exists) return 0;
            try
            {
                count += directory.GetFiles("*", SearchOption.TopDirectoryOnly).Length;
                foreach (DirectoryInfo child in directory.GetDirectories())
                {
                    if ((child.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    count += CountFiles(child);
                }
            }
            catch (Exception ex) { AppLogger.Warning("A local cache file count could not be completed. " + ex.Message); }
            return count;
        }

        private static long Measure(DirectoryInfo directory)
        {
            if (!directory.Exists) return 0;
            long total = 0;
            try
            {
                foreach (FileInfo file in directory.GetFiles("*", SearchOption.TopDirectoryOnly)) total += SafeLength(file);
                foreach (DirectoryInfo child in directory.GetDirectories())
                {
                    if ((child.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    total += Measure(child);
                }
            }
            catch (Exception ex) { AppLogger.Warning("A local storage folder could not be fully measured. Folder=" + directory.FullName + "; " + ex.Message); }
            return total;
        }

        private static long SafeLength(FileInfo file)
        {
            try { return file.Length; }
            catch { return 0; }
        }
    }
}
