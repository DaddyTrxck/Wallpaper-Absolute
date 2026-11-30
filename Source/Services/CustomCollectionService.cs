using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace WallpaperStudio.Services
{
    internal static class CustomCollectionService
    {
        private static readonly object Sync = new object();

        public static IList<string> GetCollections()
        {
            lock (Sync) return Read().Collections.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static string GetCollectionForWallpaper(string hash)
        {
            if (string.IsNullOrWhiteSpace(hash)) return string.Empty;
            lock (Sync)
            {
                CollectionState state = Read();
                string value;
                return state.Assignments.TryGetValue(hash, out value) ? value : string.Empty;
            }
        }

        public static void Create(string name)
        {
            string safe = Clean(name);
            if (safe.Length == 0) throw new InvalidOperationException("Enter a collection name.");
            if (string.Equals(safe, "All collections", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(safe, "Unassigned", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("That name is reserved by the collection filter. Choose another name.");
            lock (Sync)
            {
                CollectionState state = Read();
                if (state.Collections.Contains(safe, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException("A collection with that name already exists.");
                state.Collections.Add(safe);
                Write(state);
            }
            AppLogger.Info("Personal wallpaper collection created locally. Name=" + safe + ".");
        }

        public static void Assign(string hash, string collection)
        {
            if (string.IsNullOrWhiteSpace(hash)) throw new ArgumentException("Wallpaper integrity key is missing.");
            lock (Sync)
            {
                CollectionState state = Read();
                string safe = string.IsNullOrWhiteSpace(collection) || collection == "Unassigned" ? string.Empty : Clean(collection);
                if (safe.Length > 0 && !state.Collections.Contains(safe, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Choose an existing personal collection.");
                if (safe.Length == 0) state.Assignments.Remove(hash);
                else state.Assignments[hash] = safe;
                Write(state);
            }
            AppLogger.Info("Personal wallpaper collection assignment saved locally. Collection=" + (collection ?? "Unassigned") + ".");
        }

        private static CollectionState Read()
        {
            CollectionState state = new CollectionState();
            try
            {
                if (!File.Exists(AppPaths.CollectionsFile)) return state;
                foreach (string line in File.ReadAllLines(AppPaths.CollectionsFile))
                {
                    string[] p = line.Split('|');
                    if (p.Length == 2 && p[0] == "c")
                    {
                        string name = LocalStateService.Decode(p[1]);
                        if (!string.IsNullOrWhiteSpace(name) && !state.Collections.Contains(name, StringComparer.OrdinalIgnoreCase)) state.Collections.Add(name);
                    }
                    else if (p.Length == 3 && p[0] == "a")
                    {
                        string hash = LocalStateService.Decode(p[1]);
                        string name = LocalStateService.Decode(p[2]);
                        if (hash.Length == 64 && name.Length > 0) state.Assignments[hash] = name;
                    }
                }
            }
            catch (Exception ex) { AppLogger.Error("Personal collection metadata could not be read.", ex); }
            return state;
        }

        private static void Write(CollectionState state)
        {
            string content = string.Join(Environment.NewLine,
                state.Collections.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).Select(x => "c|" + LocalStateService.Encode(x))) + Environment.NewLine +
                string.Join(Environment.NewLine, state.Assignments.Select(x => "a|" + LocalStateService.Encode(x.Key) + "|" + LocalStateService.Encode(x.Value)));
            AtomicWrite(AppPaths.CollectionsFile, content);
        }

        private static string Clean(string value)
        {
            string clean = (value ?? string.Empty).Trim();
            foreach (char invalid in Path.GetInvalidFileNameChars()) clean = clean.Replace(invalid, ' ');
            clean = string.Join(" ", clean.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            return clean.Length > 48 ? clean.Substring(0, 48).Trim() : clean;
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

        private sealed class CollectionState
        {
            public List<string> Collections = new List<string>();
            public Dictionary<string, string> Assignments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
