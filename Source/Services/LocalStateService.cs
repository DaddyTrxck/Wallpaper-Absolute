using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace WallpaperStudio.Services
{
    internal sealed class RotationState
    {
        public bool Enabled { get; set; }
        public DateTime? LastRotationDate { get; set; }
        public string CurrentWallpaperId { get; set; }
        public HashSet<string> UsedWallpaperIds { get; set; }

        public RotationState()
        {
            UsedWallpaperIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    internal static class LocalStateService
    {
        public static HashSet<string> LoadFavorites()
        {
            AppPaths.EnsureCreated();
            try
            {
                return new HashSet<string>(File.Exists(AppPaths.FavoritesFile)
                    ? File.ReadAllLines(AppPaths.FavoritesFile).Where(x => !string.IsNullOrWhiteSpace(x))
                    : Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Favorite state could not be read. Favorites will be treated as empty.", ex);
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        public static void SaveFavorites(IEnumerable<string> hashes)
        {
            AtomicWrite(AppPaths.FavoritesFile, string.Join(Environment.NewLine,
                (hashes ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)));
            AppLogger.Info("Favorite state saved locally. Favorite count=" + (hashes == null ? 0 : hashes.Count()) + ".");
        }

        public static RotationState LoadRotation()
        {
            AppPaths.EnsureCreated();
            RotationState state = new RotationState();
            try
            {
                if (!File.Exists(AppPaths.RotationFile)) return state;
                foreach (string line in File.ReadAllLines(AppPaths.RotationFile))
                {
                    int split = line.IndexOf('=');
                    if (split <= 0) continue;
                    string key = line.Substring(0, split);
                    string value = line.Substring(split + 1);
                    if (key == "enabled") state.Enabled = value == "1";
                    else if (key == "lastDate")
                    {
                        DateTime parsed;
                        if (DateTime.TryParseExact(value, "yyyy-MM-dd", null,
                            System.Globalization.DateTimeStyles.None, out parsed)) state.LastRotationDate = parsed.Date;
                    }
                    else if (key == "current") state.CurrentWallpaperId = Decode(value);
                    else if (key == "used" && value.Length > 0)
                    {
                        foreach (string entry in value.Split(';'))
                        {
                            string decoded = Decode(entry);
                            if (!string.IsNullOrEmpty(decoded)) state.UsedWallpaperIds.Add(decoded);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Daily rotation state could not be read; rotation remains disabled until repaired.", ex);
                state.Enabled = false;
            }
            return state;
        }

        public static void SaveRotation(RotationState state)
        {
            if (state == null) throw new ArgumentNullException("state");
            string used = string.Join(";", state.UsedWallpaperIds.Select(Encode));
            string content = "version=1" + Environment.NewLine +
                "enabled=" + (state.Enabled ? "1" : "0") + Environment.NewLine +
                "lastDate=" + (state.LastRotationDate.HasValue ? state.LastRotationDate.Value.ToString("yyyy-MM-dd") : string.Empty) + Environment.NewLine +
                "current=" + Encode(state.CurrentWallpaperId ?? string.Empty) + Environment.NewLine +
                "used=" + used + Environment.NewLine;
            AtomicWrite(AppPaths.RotationFile, content);
            AppLogger.Info("Daily rotation state saved locally. Enabled=" + state.Enabled +
                "; UsedOfficialCount=" + state.UsedWallpaperIds.Count + ".");
        }

        public static Dictionary<string, string> LoadIntegrityManifest()
        {
            AppPaths.EnsureCreated();
            Dictionary<string, string> records = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(AppPaths.IntegrityFile)) return records;
                foreach (string line in File.ReadAllLines(AppPaths.IntegrityFile))
                {
                    string[] parts = line.Split('|');
                    if (parts.Length != 2) continue;
                    string name = Decode(parts[0]);
                    if (!string.IsNullOrWhiteSpace(name) && parts[1].Length == 64)
                        records[name] = parts[1].ToLowerInvariant();
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("The local image integrity manifest could not be read.", ex);
            }
            return records;
        }

        public static void SaveIntegrityManifest(IDictionary<string, string> records)
        {
            string content = string.Join(Environment.NewLine, (records ?? new Dictionary<string, string>())
                .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                .Select(x => Encode(x.Key) + "|" + x.Value.ToLowerInvariant()));
            AtomicWrite(AppPaths.IntegrityFile, content);
        }

        public static string Encode(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));
        }

        public static string Decode(string value)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(value ?? string.Empty)); }
            catch { return string.Empty; }
        }

        private static void AtomicWrite(string path, string content)
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, content ?? string.Empty, new UTF8Encoding(false));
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
