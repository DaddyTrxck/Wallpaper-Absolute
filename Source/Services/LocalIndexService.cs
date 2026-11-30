using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;

namespace WallpaperStudio.Services
{
    internal sealed class LocalIndexEntry
    {
        public string FileName;
        public long Length;
        public long LastWriteTicks;
        public string Hash;
        public int Width;
        public int Height;
    }

    internal static class LocalIndexService
    {
        private static readonly object Sync = new object();
        private static Dictionary<string, LocalIndexEntry> _entries;

        public static bool TryGet(string path, out LocalIndexEntry entry)
        {
            EnsureLoaded();
            string name = Path.GetFileName(path);
            FileInfo info = new FileInfo(path);
            lock (Sync)
            {
                if (_entries.TryGetValue(name, out entry) && entry.Length == info.Length && entry.LastWriteTicks == info.LastWriteTimeUtc.Ticks)
                    return true;
            }
            entry = null;
            return false;
        }

        public static void Update(string path, string hash, int width, int height)
        {
            EnsureLoaded();
            FileInfo info = new FileInfo(path);
            lock (Sync)
            {
                _entries[info.Name] = new LocalIndexEntry
                {
                    FileName = info.Name, Length = info.Length, LastWriteTicks = info.LastWriteTimeUtc.Ticks,
                    Hash = hash, Width = width, Height = height
                };
            }
        }

        public static void Remove(string fileName)
        {
            EnsureLoaded();
            lock (Sync) _entries.Remove(fileName ?? string.Empty);
        }

        public static void Save()
        {
            EnsureLoaded();
            lock (Sync)
            {
                string body = string.Join(Environment.NewLine, _entries.Values.OrderBy(x => x.FileName, StringComparer.OrdinalIgnoreCase)
                    .Select(x => string.Join("|", new[]
                    {
                        LocalStateService.Encode(x.FileName),
                        x.Length.ToString(CultureInfo.InvariantCulture),
                        x.LastWriteTicks.ToString(CultureInfo.InvariantCulture),
                        x.Hash,
                        x.Width.ToString(CultureInfo.InvariantCulture),
                        x.Height.ToString(CultureInfo.InvariantCulture)
                    })));
                AtomicWrite(AppPaths.LibraryIndexFile, "version=1" + Environment.NewLine + body);
            }
        }

        private static void EnsureLoaded()
        {
            if (_entries != null) return;
            lock (Sync)
            {
                if (_entries != null) return;
                _entries = new Dictionary<string, LocalIndexEntry>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (!File.Exists(AppPaths.LibraryIndexFile)) return;
                    foreach (string line in File.ReadAllLines(AppPaths.LibraryIndexFile))
                    {
                        string[] p = line.Split('|');
                        if (p.Length != 6) continue;
                        long length, ticks; int width, height;
                        string name = LocalStateService.Decode(p[0]);
                        if (string.IsNullOrWhiteSpace(name) || !long.TryParse(p[1], out length) || !long.TryParse(p[2], out ticks) ||
                            !int.TryParse(p[4], out width) || !int.TryParse(p[5], out height) || p[3].Length != 64) continue;
                        _entries[name] = new LocalIndexEntry { FileName = name, Length = length, LastWriteTicks = ticks, Hash = p[3], Width = width, Height = height };
                    }
                }
                catch (Exception ex) { AppLogger.Error("The local wallpaper index could not be read; a full safe index pass will be performed.", ex); }
            }
        }

        private static void AtomicWrite(string path, string content)
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                string backup = path + ".bak";
                try { File.Replace(temp, path, backup, true); }
                finally { try { if (File.Exists(backup)) File.Delete(backup); } catch { } }
            }
            else File.Move(temp, path);
        }
    }
}
