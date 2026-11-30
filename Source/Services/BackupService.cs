using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace WallpaperStudio.Services
{
    internal static class BackupService
    {
        private static readonly string[] StateFiles =
        {
            AppPaths.FavoritesFile, AppPaths.RotationFile, AppPaths.ScheduledFile, AppPaths.IntegrityFile, AppPaths.CollectionsFile, AppPaths.LibraryIndexFile, AppPaths.SettingsFile
        };

        public static void CreateDailyBackup()
        {
            CreateBackup("daily");
        }

        public static void CreateBeforeChange(string reason)
        {
            CreateBackup(reason ?? "before-change");
        }

        private static void CreateBackup(string reason)
        {
            try
            {
                AppPaths.EnsureCreated();
                string[] personal = Directory.GetFiles(AppPaths.Library, "*", SearchOption.TopDirectoryOnly);
                bool hasState = StateFiles.Any(File.Exists);
                if (personal.Length == 0 && !hasState) return;

                bool daily = string.Equals(reason, "daily", StringComparison.OrdinalIgnoreCase);
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string destination = Path.Combine(AppPaths.Backups,
                    daily ? "backup_" + DateTime.Now.ToString("yyyyMMdd") + ".zip" : "backup_" + stamp + ".zip");
                if (daily && File.Exists(destination)) return;
                string temporary = destination + ".tmp";
                using (FileStream file = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                using (ZipArchive archive = new ZipArchive(file, ZipArchiveMode.Create, false))
                {
                    foreach (string path in personal)
                    {
                        string entry = "My Wallpapers/" + Path.GetFileName(path);
                        archive.CreateEntryFromFile(path, entry, CompressionLevel.Fastest);
                    }
                    foreach (string path in StateFiles)
                    {
                        if (File.Exists(path))
                            archive.CreateEntryFromFile(path, "Settings/" + Path.GetFileName(path), CompressionLevel.Fastest);
                    }
                    var readme = archive.CreateEntry("BACKUP-INFO.txt", CompressionLevel.Optimal);
                    using (StreamWriter writer = new StreamWriter(readme.Open()))
                    {
                        writer.WriteLine("Wallpaper Studio local backup");
                        writer.WriteLine("Created: " + DateTime.Now.ToString("o"));
                        writer.WriteLine("Reason: " + reason);
                        writer.WriteLine("This archive contains local wallpapers and local application settings only.");
                    }
                }
                if (File.Exists(destination)) File.Delete(destination);
                File.Move(temporary, destination);
                AppLogger.Info("Local backup created. Reason=" + reason + "; File=" + Path.GetFileName(destination) +
                    "; WallpaperCount=" + personal.Length + ".");
                PruneOldBackups(7);
            }
            catch (Exception ex) { AppLogger.Error("A local backup could not be created. The original library was not modified by the backup operation.", ex); }
        }

        private static void PruneOldBackups(int keep)
        {
            try
            {
                FileInfo[] files = new DirectoryInfo(AppPaths.Backups).GetFiles("backup_*.zip")
                    .OrderByDescending(x => x.CreationTimeUtc).ToArray();
                foreach (FileInfo file in files.Skip(keep))
                {
                    try { file.Delete(); }
                    catch (Exception ex) { AppLogger.Warning("An old local backup could not be pruned. File=" + file.Name + "; " + ex.Message); }
                }
            }
            catch (Exception ex) { AppLogger.Warning("Old local backups could not be pruned. " + ex.Message); }
        }
    }
}
