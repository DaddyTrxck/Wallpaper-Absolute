using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using WallpaperStudio.Models;

namespace WallpaperStudio.Services
{
    internal static class AppliedCacheService
    {
        private const long MaximumCacheBytes = 512L * 1024L * 1024L;
        private static readonly object Sync = new object();

        public static void RefreshActiveFromWindows(MonitorService.IDesktopWallpaper desktop)
        {
            if (desktop == null) return;
            try
            {
                lock (Sync)
                {
                    Dictionary<string, string> active = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    uint count = desktop.GetMonitorDevicePathCount();
                    if (count == 0 || count > 16) throw new InvalidOperationException("Windows returned an unsupported monitor count during applied-cache tracking.");
                    for (uint index = 0; index < count; index++)
                    {
                        string monitorId = desktop.GetMonitorDevicePathAt(index);
                        string path = desktop.GetWallpaper(monitorId);
                        if (!string.IsNullOrWhiteSpace(path)) active[monitorId] = Path.GetFullPath(path);
                    }
                    SaveActive(active);
                    Prune(active.Values.ToHashSetPath());
                }
            }
            catch (Exception ex)
            {
                // Cache accounting must never turn a successful Windows wallpaper change into a failure.
                AppLogger.Warning("Applied-image cache maintenance failed. Active wallpaper files were preserved. " + ex.Message);
            }
        }

        private static Dictionary<string, string> LoadActive()
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(AppPaths.ActiveWallpapersFile)) return result;
            foreach (string line in File.ReadAllLines(AppPaths.ActiveWallpapersFile))
            {
                string[] parts = line.Split('|');
                if (parts.Length != 2) continue;
                string key = Decode(parts[0]);
                string path = Decode(parts[1]);
                if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(path)) result[key] = path;
            }
            return result;
        }

        private static void SaveActive(IDictionary<string, string> active)
        {
            string content = string.Join(Environment.NewLine, active.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                .Select(x => Encode(x.Key) + "|" + Encode(x.Value)));
            string temp = AppPaths.ActiveWallpapersFile + ".tmp";
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            if (File.Exists(AppPaths.ActiveWallpapersFile)) File.Replace(temp, AppPaths.ActiveWallpapersFile, null);
            else File.Move(temp, AppPaths.ActiveWallpapersFile);
        }

        private static void Prune(HashSet<string> activePaths)
        {
            if (!Directory.Exists(AppPaths.AppliedCache)) return;
            string[] patterns = { "*.jpg", "*.jpeg", "*.bmp" };
            List<FileInfo> files = patterns.SelectMany(pattern => new DirectoryInfo(AppPaths.AppliedCache).GetFiles(pattern, SearchOption.TopDirectoryOnly))
                .GroupBy(x => x.FullName, StringComparer.OrdinalIgnoreCase).Select(x => x.First())
                .OrderBy(x => x.LastWriteTimeUtc).ToList();
            long total = files.Sum(x => x.Length);
            if (total <= MaximumCacheBytes) return;
            int removed = 0;
            foreach (FileInfo file in files)
            {
                if (total <= MaximumCacheBytes) break;
                if (activePaths.Contains(Path.GetFullPath(file.FullName))) continue;
                try
                {
                    long size = file.Length;
                    file.Delete();
                    total -= size;
                    removed++;
                }
                catch (Exception ex) { AppLogger.Warning("A non-active applied-image cache file could not be removed. File=" + file.Name + "; " + ex.Message); }
            }
            AppLogger.Info("Applied-image cache limit checked. Removed=" + removed + "; RemainingBytes=" + total + "; ActiveFilesProtected=" + activePaths.Count + ".");
        }

        private static string Encode(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty)); }
        private static string Decode(string value)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(value ?? string.Empty)); }
            catch { return string.Empty; }
        }
    }

    internal static class PathSetExtensions
    {
        public static HashSet<string> ToHashSetPath(this IEnumerable<string> paths)
        {
            return new HashSet<string>((paths ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        }
    }
}
