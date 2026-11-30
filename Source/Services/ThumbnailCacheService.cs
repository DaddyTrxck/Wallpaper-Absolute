using System;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;

namespace WallpaperStudio.Services
{
    internal static class ThumbnailCacheService
    {
        private const long MaximumCacheBytes = 192L * 1024L * 1024L;
        private static readonly object Sync = new object();

        public static System.Windows.Media.ImageSource LoadOrCreate(string sourcePath, string sha256)
        {
            string key = (sha256 ?? ImageFilePolicy.ComputeSha256(sourcePath)).Substring(0, 32);
            string cachePath = Path.Combine(AppPaths.ThumbnailCache, key + ".png");
            lock (Sync)
            {
                if (File.Exists(cachePath) && new FileInfo(cachePath).Length > 0)
                {
                    try
                    {
                        System.Windows.Media.ImageSource cached = ImageFilePolicy.LoadPreview(cachePath, 500);
                        try { File.SetLastWriteTimeUtc(cachePath, DateTime.UtcNow); } catch { }
                        PruneCache();
                        return cached;
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Warning("A cached thumbnail was invalid and will be regenerated. File=" + Path.GetFileName(cachePath) + "; " + ex.Message);
                        try { File.Delete(cachePath); } catch { }
                    }
                }
            }

            System.Windows.Media.ImageSource preview = ImageFilePolicy.LoadPreview(sourcePath, 500);
            BitmapSource bitmap = preview as BitmapSource;
            if (bitmap == null) return preview;

            string temporary = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                PngBitmapEncoder encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (FileStream output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    encoder.Save(output);
                    output.Flush(true);
                }
                lock (Sync)
                {
                    if (File.Exists(cachePath)) File.Delete(temporary);
                    else File.Move(temporary, cachePath);
                    PruneCache();
                }
                AppLogger.Info("Wallpaper thumbnail cache created. Key=" + key + "; CacheLimitMB=" + (MaximumCacheBytes / 1048576L) + ".");
            }
            catch (Exception ex)
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
                AppLogger.Warning("Thumbnail caching failed; the in-memory preview will still be used. " + ex.Message);
            }
            return preview;
        }

        public static void Remove(string sha256)
        {
            if (string.IsNullOrWhiteSpace(sha256)) return;
            string path = Path.Combine(AppPaths.ThumbnailCache, sha256.Substring(0, 32) + ".png");
            try { lock (Sync) { if (File.Exists(path)) File.Delete(path); } }
            catch (Exception ex) { AppLogger.Warning("An obsolete thumbnail could not be removed. " + ex.Message); }
        }

        private static void PruneCache()
        {
            if (!Directory.Exists(AppPaths.ThumbnailCache)) return;
            FileInfo[] files = new DirectoryInfo(AppPaths.ThumbnailCache).GetFiles("*.png", SearchOption.TopDirectoryOnly)
                .OrderBy(x => x.LastWriteTimeUtc).ToArray();
            long total = files.Sum(x => x.Length);
            if (total <= MaximumCacheBytes) return;
            int removed = 0;
            foreach (FileInfo file in files)
            {
                if (total <= MaximumCacheBytes) break;
                try
                {
                    long bytes = file.Length;
                    file.Delete();
                    total -= bytes;
                    removed++;
                }
                catch (Exception ex) { AppLogger.Warning("An old thumbnail cache entry could not be removed. File=" + file.Name + "; " + ex.Message); }
            }
            if (removed > 0) AppLogger.Info("Thumbnail disk cache trimmed. Removed=" + removed + "; RemainingBytes=" + total + "; LimitBytes=" + MaximumCacheBytes + ".");
        }
    }
}
