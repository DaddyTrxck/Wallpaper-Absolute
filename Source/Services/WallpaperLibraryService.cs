using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using WallpaperStudio.Models;

namespace WallpaperStudio.Services
{
    /// <summary>
    /// Owns both collections locally. Official resources are embedded and verified
    /// against a compiled SHA-256 manifest. Personal images and metadata remain in LocalAppData.
    /// </summary>
    internal sealed class WallpaperLibraryService
    {
        private const string ResourcePrefix = "WallpaperStudio.Assets.Wallpapers.";
        private static readonly object OfficialCacheSync = new object();

        public IList<WallpaperItem> LoadAll()
        {
            AppPaths.EnsureCreated();
            HashSet<string> favorites = LocalStateService.LoadFavorites();
            List<WallpaperItem> result = new List<WallpaperItem>();
            result.AddRange(LoadOfficial(favorites));
            result.AddRange(LoadPersonal(favorites));
            return result.OrderBy(x => x.IsBuiltIn ? 0 : 1)
                .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public IList<WallpaperItem> LoadOfficial()
        {
            AppPaths.EnsureCreated();
            return LoadOfficial(LocalStateService.LoadFavorites())
                .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public IList<WallpaperItem> LoadPersonalCollection()
        {
            AppPaths.EnsureCreated();
            return LoadPersonal(LocalStateService.LoadFavorites())
                .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public IList<WallpaperItem> LoadPersonalPaths(IEnumerable<string> paths)
        {
            AppPaths.EnsureCreated();
            HashSet<string> favorites = LocalStateService.LoadFavorites();
            List<WallpaperItem> result = new List<WallpaperItem>();
            foreach (string path in paths ?? Enumerable.Empty<string>())
            {
                try
                {
                    WallpaperItem item = CreatePersonalItem(path, favorites);
                    if (item != null) result.Add(item);
                }
                catch (Exception ex) { AppLogger.Error("A newly imported wallpaper could not be added to the live collection.", ex); }
            }
            return result;
        }

        private sealed class ImportCandidate
        {
            public string SourcePath;
            public string TemporaryPath;
            public string Hash;
            public string DisplayName;
            public string Extension;
        }

        public IList<string> Import(IEnumerable<string> sourcePaths, IEnumerable<string> knownHashes, bool scanWithDefender = false)
        {
            AppPaths.EnsureCreated();
            List<string> imported = new List<string>();
            List<ImportCandidate> staged = new List<ImportCandidate>();
            HashSet<string> seen = new HashSet<string>(knownHashes ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> integrity = LocalStateService.LoadIntegrityManifest();
            string batchDirectory = Path.Combine(AppPaths.ImportTemp, "batch_" + Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(batchDirectory);
                AppLogger.Info("Private import staging directory created. BatchId=" + Path.GetFileName(batchDirectory) + ".");
                // Stage and validate the complete import selection first. Nothing is
                // committed into My Wallpapers until the optional security scan finishes.
                foreach (string sourcePath in sourcePaths ?? Enumerable.Empty<string>())
                {
                    if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                    {
                        AppLogger.Warning("Import skipped because the selected path was empty or no longer exists.");
                        continue;
                    }
                    if (!ImageFilePolicy.IsAllowed(sourcePath))
                    {
                        AppLogger.Warning("Import skipped because the selected file is outside the accepted still-image set. File=" + Path.GetFileName(sourcePath));
                        continue;
                    }

                    string temporary = Path.Combine(batchDirectory, Guid.NewGuid().ToString("N") + Path.GetExtension(sourcePath).ToLowerInvariant());
                    try
                    {
                        string sourceHash = ImageFilePolicy.ComputeSha256(sourcePath);
                        if (seen.Contains(sourceHash))
                        {
                            AppLogger.Info("Duplicate wallpaper skipped by content hash. File=" + Path.GetFileName(sourcePath) + "; SHA256=" + sourceHash + ".");
                            continue;
                        }

                        ImageFilePolicy.CopyWithinLimit(sourcePath, temporary);
                        ImageFilePolicy.Validate(temporary);
                        string copiedHash = ImageFilePolicy.ComputeSha256(temporary);
                        if (!string.Equals(sourceHash, copiedHash, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("The source image changed while it was being copied. Please import it again.");

                        staged.Add(new ImportCandidate
                        {
                            SourcePath = sourcePath,
                            TemporaryPath = temporary,
                            Hash = copiedHash,
                            DisplayName = CleanDisplayName(Path.GetFileNameWithoutExtension(sourcePath)),
                            Extension = Path.GetExtension(sourcePath).ToLowerInvariant()
                        });
                        seen.Add(copiedHash);
                        AppLogger.Info("Wallpaper staged and validated in the private import workspace. Name=" + Path.GetFileName(sourcePath) +
                            "; Bytes=" + new FileInfo(temporary).Length + "; SHA256=" + copiedHash + ".");
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Error("Wallpaper staging failed. File=" + Path.GetFileName(sourcePath) + ".", ex);
                        TryDelete(temporary);
                    }
                }

                if (staged.Count == 0)
                {
                    AppLogger.Info("Import batch completed without new staged wallpapers.");
                    return imported;
                }

                if (scanWithDefender)
                {
                    AppLogger.Info("Optional Microsoft Defender scan enabled. Scanning the isolated import batch in one elevated custom-scan operation. Count=" + staged.Count + ".");
                    DefenderScanService.ScanOrThrow(staged.Select(x => x.TemporaryPath));
                }

                // Revalidate and hash every staged file after scanning before moving it
                // into the permanent personal library. The original image is never edited.
                foreach (ImportCandidate candidate in staged)
                {
                    ImageFilePolicy.Validate(candidate.TemporaryPath);
                    string finalHash = ImageFilePolicy.ComputeSha256(candidate.TemporaryPath);
                    if (!string.Equals(candidate.Hash, finalHash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("A staged image changed after validation or scanning. The import batch was not committed.");
                }

                foreach (ImportCandidate candidate in staged)
                {
                    string destination = null;
                    bool moved = false;
                    try
                    {
                        int width, height;
                        ImageFilePolicy.ReadDimensions(candidate.TemporaryPath, out width, out height);
                        destination = GetUniqueDestination(candidate.DisplayName, candidate.Extension);
                        File.Move(candidate.TemporaryPath, destination);
                        moved = true;

                        string destinationName = Path.GetFileName(destination);
                        integrity[destinationName] = candidate.Hash;
                        LocalStateService.SaveIntegrityManifest(integrity);
                        LocalIndexService.Update(destination, candidate.Hash, width, height);
                        LocalIndexService.Save();
                        imported.Add(destination);
                        AppLogger.Info("Wallpaper imported into My Wallpapers after all batch checks passed. Name=" + destinationName +
                            "; Bytes=" + new FileInfo(destination).Length + "; SHA256=" + candidate.Hash +
                            "; Category=" + CategoryService.GetPersonalDefaultCategory() + ".");
                    }
                    catch (Exception ex)
                    {
                        // A partial commit must not leave a file which is absent from
                        // the integrity manifest or local index. Roll it back if possible.
                        if (moved && destination != null)
                        {
                            try
                            {
                                if (File.Exists(destination)) File.Delete(destination);
                                string destinationName = Path.GetFileName(destination);
                                integrity.Remove(destinationName);
                                LocalStateService.SaveIntegrityManifest(integrity);
                                LocalIndexService.Remove(destinationName);
                                LocalIndexService.Save();
                            }
                            catch (Exception rollbackError)
                            {
                                AppLogger.Error("Import rollback could not completely clean a failed local commit. File=" + Path.GetFileName(destination) + ".", rollbackError);
                            }
                        }
                        AppLogger.Error("A validated staged wallpaper could not be committed to the local library and was rolled back where possible. File=" + Path.GetFileName(candidate.SourcePath) + ".", ex);
                    }
                }
                return imported;
            }
            catch (Exception ex)
            {
                // A batch-level security failure blocks the complete selection. No
                // source image is changed and any staged copies are discarded below.
                AppLogger.Error("The staged import batch was blocked before it could be committed to My Wallpapers.", ex);
                throw;
            }
            finally
            {
                try { if (Directory.Exists(batchDirectory)) Directory.Delete(batchDirectory, true); }
                catch (Exception cleanupError) { AppLogger.Warning("Temporary import batch cleanup was incomplete. " + cleanupError.Message); }
            }
        }

        public void SetFavorite(WallpaperItem item, bool favorite)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Sha256)) throw new ArgumentException("Wallpaper integrity key is missing.");
            HashSet<string> favorites = LocalStateService.LoadFavorites();
            if (favorite) favorites.Add(item.Sha256);
            else favorites.Remove(item.Sha256);
            LocalStateService.SaveFavorites(favorites);
            item.IsFavorite = favorite;
            AppLogger.Info("Wallpaper favorite changed locally. Name=" + item.Name + "; Favorite=" + favorite + ".");
        }

        public string RenamePersonalWallpaper(WallpaperItem item, string requestedName)
        {
            if (item == null || item.IsBuiltIn || string.IsNullOrWhiteSpace(item.FilePath))
                throw new InvalidOperationException("Only wallpapers in My Wallpapers can be renamed.");
            string candidate = ValidatePersonalPath(item.FilePath);
            string safeName = CleanDisplayName(requestedName);
            string currentName = Path.GetFileNameWithoutExtension(candidate);
            if (string.Equals(safeName, currentName, StringComparison.OrdinalIgnoreCase)) return candidate;

            BackupService.CreateBeforeChange("before-rename");
            string extension = Path.GetExtension(candidate).ToLowerInvariant();
            string destination = GetUniqueDestination(safeName, extension);
            RecoveryService.BeginOperation("rename personal wallpaper " + currentName);
            try
            {
                File.Move(candidate, destination);
                Dictionary<string, string> integrity = LocalStateService.LoadIntegrityManifest();
                integrity.Remove(Path.GetFileName(candidate));
                integrity[Path.GetFileName(destination)] = item.Sha256;
                LocalStateService.SaveIntegrityManifest(integrity);
                LocalIndexService.Remove(Path.GetFileName(candidate));
                int renamedWidth, renamedHeight;
                ImageFilePolicy.ReadDimensions(destination, out renamedWidth, out renamedHeight);
                LocalIndexService.Update(destination, item.Sha256, renamedWidth, renamedHeight);
                LocalIndexService.Save();
                AppLogger.Info("Personal wallpaper renamed locally. OldName=" + currentName + "; NewName=" + Path.GetFileNameWithoutExtension(destination) + ".");
                return destination;
            }
            finally { RecoveryService.EndOperation("rename personal wallpaper"); }
        }

        public void RemovePersonalWallpaper(WallpaperItem item)
        {
            if (item == null || item.IsBuiltIn || string.IsNullOrWhiteSpace(item.FilePath))
                throw new InvalidOperationException("Only wallpapers in My Wallpapers can be removed.");
            string candidate = ValidatePersonalPath(item.FilePath);
            BackupService.CreateBeforeChange("before-remove");
            RecoveryService.BeginOperation("remove personal wallpaper " + item.Name);
            try
            {
                if (File.Exists(candidate)) File.Delete(candidate);
                Dictionary<string, string> integrity = LocalStateService.LoadIntegrityManifest();
                integrity.Remove(Path.GetFileName(candidate));
                LocalStateService.SaveIntegrityManifest(integrity);
                LocalIndexService.Remove(Path.GetFileName(candidate));
                LocalIndexService.Save();
                try { CustomCollectionService.Assign(item.Sha256, "Unassigned"); }
                catch (Exception collectionError) { AppLogger.Warning("Personal collection assignment cleanup failed after wallpaper removal. " + collectionError.Message); }
                HashSet<string> favorites = LocalStateService.LoadFavorites();
                favorites.Remove(item.Sha256);
                LocalStateService.SaveFavorites(favorites);
                ThumbnailCacheService.Remove(item.Sha256);
                AppLogger.Info("Personal wallpaper removed from local storage. Name=" + item.Name + ".");
            }
            finally { RecoveryService.EndOperation("remove personal wallpaper"); }
        }

        public void EnsureAvailableFile(WallpaperItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.FilePath))
                throw new ArgumentNullException("item");
            if (item.IsBuiltIn) EnsureOfficialFile(item);
            else if (!File.Exists(item.FilePath))
                throw new FileNotFoundException("The personal wallpaper file is no longer available.", item.FilePath);
        }

        private static void EnsureOfficialFile(WallpaperItem item)
        {
            lock (OfficialCacheSync) EnsureOfficialFileLocked(item);
        }

        private static void EnsureOfficialFileLocked(WallpaperItem item)
        {
            string fileName = null;
            string officialHash = item.Id != null && item.Id.StartsWith("official:", StringComparison.OrdinalIgnoreCase)
                ? item.Id.Substring("official:".Length) : item.Sha256;
            if (!OfficialWallpaperManifest.FileNamesByHash.TryGetValue(officialHash ?? string.Empty, out fileName))
                fileName = Path.GetFileName(item.FilePath);
            string expectedHash;
            if (!OfficialWallpaperManifest.Hashes.TryGetValue(fileName, out expectedHash) ||
                !string.Equals(expectedHash, item.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The selected official wallpaper is not in the compiled integrity manifest.");

            string resourceName = ResourcePrefix + fileName;
            string cachePath = item.FilePath;
            bool cacheValid = false;
            if (File.Exists(cachePath))
            {
                try { cacheValid = string.Equals(ImageFilePolicy.ComputeSha256(cachePath), expectedHash, StringComparison.OrdinalIgnoreCase); }
                catch (Exception ex) { AppLogger.Warning("The local official wallpaper cache could not be verified and will be rebuilt. " + ex.Message); }
            }
            if (cacheValid) return;

            AppLogger.Info("Materializing official wallpaper from the verified embedded collection. File=" + fileName + ".");
            string temporary = cachePath + "." + Guid.NewGuid().ToString("N") + ".creating";
            try
            {
                using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (resource == null) throw new FileNotFoundException("The embedded official wallpaper resource is missing: " + resourceName);
                    using (FileStream output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        resource.CopyTo(output);
                        output.Flush(true);
                    }
                }
                string actualHash = ImageFilePolicy.ComputeSha256(temporary);
                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The embedded official wallpaper failed its SHA-256 verification.");
                if (File.Exists(cachePath))
                {
                    // Another process may have materialized the same official image while
                    // this copy was being verified. Keep the valid copy if it won the race.
                    try
                    {
                        if (string.Equals(ImageFilePolicy.ComputeSha256(cachePath), expectedHash, StringComparison.OrdinalIgnoreCase))
                        {
                            TryDelete(temporary);
                            return;
                        }
                    }
                    catch (Exception existingCacheError) { AppLogger.Warning("An existing official wallpaper cache was unreadable and will be replaced. " + existingCacheError.Message); }
                    File.Replace(temporary, cachePath, null);
                }
                else
                {
                    try { File.Move(temporary, cachePath); }
                    catch (IOException) when (File.Exists(cachePath))
                    {
                        if (!string.Equals(ImageFilePolicy.ComputeSha256(cachePath), expectedHash, StringComparison.OrdinalIgnoreCase)) throw;
                        TryDelete(temporary);
                    }
                }
                AppLogger.Info("Official wallpaper cache materialized and SHA-256 verified. File=" + fileName + "; Bytes=" + new FileInfo(cachePath).Length + ".");
            }
            catch
            {
                TryDelete(temporary);
                throw;
            }
        }

        public string GetAppliedBitmapPath(WallpaperItem item, DisplayMetrics display)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.FilePath))
                throw new FileNotFoundException("The selected wallpaper is no longer available.");
            if (display == null) throw new ArgumentNullException("display");
            EnsureAvailableFile(item);
            string actualHash = ImageFilePolicy.ComputeSha256(item.FilePath);
            if (!string.Equals(actualHash, item.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                AppLogger.Error("Image integrity check failed before applying a wallpaper. Name=" + item.Name +
                    "; ExpectedSHA256=" + item.Sha256 + "; ActualSHA256=" + actualHash + ".");
                throw new InvalidDataException("This wallpaper has changed since it was loaded. Reload the collection before applying it.");
            }

            string cacheName = actualHash + "_" + display.WidthPixels.ToString() + "x" + display.HeightPixels.ToString() + ".jpg";
            string destination = Path.Combine(AppPaths.AppliedCache, cacheName);
            bool cacheValid = false;
            if (File.Exists(destination) && new FileInfo(destination).Length > 0)
            {
                try { ImageFilePolicy.Validate(destination); cacheValid = true; }
                catch (Exception cacheError)
                {
                    AppLogger.Warning("A cached exact-resolution desktop bitmap failed validation and will be rebuilt. File=" + Path.GetFileName(destination) + "; " + cacheError.Message);
                    TryDelete(destination);
                }
            }
            if (!cacheValid)
            {
                AppLogger.Info("Preparing an exact monitor-sized desktop bitmap. Resolution=" + display.ResolutionLabel +
                    "; Scale=" + display.ScalePercent.ToString() + "%; Source=" + Path.GetFileName(item.FilePath) + ".");
                ImageFilePolicy.CreateDesktopBitmap(item.FilePath, destination, display.WidthPixels, display.HeightPixels);
            }
            return destination;
        }

        private static IEnumerable<WallpaperItem> LoadOfficial(HashSet<string> favorites)
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            HashSet<string> resources = new HashSet<string>(assembly.GetManifestResourceNames(), StringComparer.OrdinalIgnoreCase);
            List<WallpaperItem> results = new List<WallpaperItem>();
            AppLogger.Info("Embedded official wallpaper catalog indexed without decoding image pixels. ManifestCount=" + OfficialWallpaperManifest.Hashes.Count + ".");

            foreach (KeyValuePair<string, string> entry in OfficialWallpaperManifest.Hashes.OrderBy(x => x.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                string fileName = entry.Key;
                string resourceName = ResourcePrefix + fileName;
                Tuple<int, int, long> metadata;
                if (!resources.Contains(resourceName) || !OfficialWallpaperManifest.Metadata.TryGetValue(fileName, out metadata))
                {
                    AppLogger.Error("A compiled official wallpaper resource or metadata entry is missing. File=" + fileName + ".");
                    continue;
                }
                if (!ImageFilePolicy.IsAllowed(fileName))
                {
                    AppLogger.Warning("An embedded official wallpaper has an unsupported still-image type and was ignored. File=" + fileName + ".");
                    continue;
                }
                string extension = Path.GetExtension(fileName).ToLowerInvariant();
                string cachePath = Path.Combine(AppPaths.BuiltInCache, GuidFromText(resourceName) + extension);
                results.Add(new WallpaperItem
                {
                    Id = "official:" + entry.Value,
                    Name = OfficialWallpaperManifest.GetDisplayName(entry.Value, Path.GetFileNameWithoutExtension(fileName)),
                    FilePath = cachePath,
                    IsBuiltIn = true,
                    Category = OfficialWallpaperManifest.GetCategory(entry.Value),
                    Sha256 = entry.Value,
                    FileSizeBytes = metadata.Item3,
                    PixelWidth = metadata.Item1,
                    PixelHeight = metadata.Item2,
                    FileTypeLabel = extension.TrimStart('.').ToUpperInvariant(),
                    IsFavorite = favorites.Contains(entry.Value),
                    Preview = null
                });
            }
            return results;
        }

        private static IEnumerable<WallpaperItem> LoadPersonal(HashSet<string> favorites)
        {
            List<WallpaperItem> results = new List<WallpaperItem>();
            Dictionary<string, string> integrity = LocalStateService.LoadIntegrityManifest();
            bool manifestChanged = false;
            bool indexChanged = false;
            int indexHits = 0;
            int fullVerifications = 0;
            foreach (string file in Directory.EnumerateFiles(AppPaths.Library, "*", SearchOption.TopDirectoryOnly))
            {
                if (!ImageFilePolicy.IsAllowed(file)) continue;
                try
                {
                    string name = Path.GetFileName(file);
                    string hash;
                    int width, height;
                    LocalIndexEntry cached;
                    if (LocalIndexService.TryGet(file, out cached) && integrity.ContainsKey(name))
                    {
                        // The local index avoids re-hashing every unchanged file at each
                        // launch, but the current file is still decoded through strict
                        // format, pixel-count and frame validation before it is exposed.
                        ImageFilePolicy.Validate(file);
                        hash = cached.Hash;
                        width = cached.Width;
                        height = cached.Height;
                        indexHits++;
                    }
                    else
                    {
                        hash = ImageFilePolicy.ComputeSha256(file);
                        string expected;
                        if (integrity.TryGetValue(name, out expected))
                        {
                            if (!string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase))
                            {
                                AppLogger.Error("Personal wallpaper integrity verification failed; the original file was preserved and hidden from the active collection. File=" + name + ".");
                                continue;
                            }
                        }
                        else
                        {
                            ImageFilePolicy.Validate(file);
                            integrity[name] = hash;
                            manifestChanged = true;
                            AppLogger.Info("Legacy local wallpaper validated and added to the integrity manifest. File=" + name + ".");
                        }
                        ImageFilePolicy.ReadDimensions(file, out width, out height);
                        LocalIndexService.Update(file, hash, width, height);
                        indexChanged = true;
                        fullVerifications++;
                    }
                    string recordedHash;
                    if (integrity.TryGetValue(name, out recordedHash) &&
                        !string.Equals(hash, recordedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        AppLogger.Error("Cached local index did not match the trusted integrity record; wallpaper hidden pending a full verification. File=" + name + ".");
                        continue;
                    }
                    results.Add(CreateItem(file, name, false, hash, favorites, width, height));
                }
                catch (Exception ex)
                {
                    AppLogger.Error("A personal local wallpaper was skipped because it could not be verified or decoded. File=" + Path.GetFileName(file) + ".", ex);
                }
            }
            if (manifestChanged) LocalStateService.SaveIntegrityManifest(integrity);
            if (indexChanged) LocalIndexService.Save();
            AppLogger.Info("Personal library local index pass finished. IndexHits=" + indexHits + "; FullVerifications=" + fullVerifications + "; Items=" + results.Count + ". Hashes for indexed files are verified again immediately before applying.");
            return results;
        }

        private static WallpaperItem CreatePersonalItem(string path, HashSet<string> favorites)
        {
            // Imported paths must resolve to files inside the user's private library.
            // Never turn an arbitrary path supplied by a caller into a library item.
            string candidate = ValidatePersonalPath(path);
            string fileName = Path.GetFileName(candidate);

            // Validate the still-image data before publishing it to the live collection.
            // This is intentionally repeated after the secure copy: the destination file,
            // not merely the original import source, is the object being trusted.
            ImageFilePolicy.Validate(candidate);
            string hash = ImageFilePolicy.ComputeSha256(candidate);

            Dictionary<string, string> integrity = LocalStateService.LoadIntegrityManifest();
            string expectedHash;
            if (integrity.TryGetValue(fileName, out expectedHash))
            {
                if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The imported wallpaper does not match its local integrity record.");
            }
            else
            {
                integrity[fileName] = hash;
                LocalStateService.SaveIntegrityManifest(integrity);
            }

            int width, height;
            ImageFilePolicy.ReadDimensions(candidate, out width, out height);
            LocalIndexService.Update(candidate, hash, width, height);
            LocalIndexService.Save();
            return CreateItem(candidate, fileName, false, hash,
                favorites ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase), width, height);
        }

        private static WallpaperItem CreateItem(string path, string fileName, bool official, string hash, HashSet<string> favorites)
        {
            int width, height;
            ImageFilePolicy.ReadDimensions(path, out width, out height);
            return CreateItem(path, fileName, official, hash, favorites, width, height);
        }

        private static WallpaperItem CreateItem(string path, string fileName, bool official, string hash,
            HashSet<string> favorites, int width, int height)
        {
            FileInfo fileInfo = new FileInfo(path);
            return new WallpaperItem
            {
                Id = (official ? "official:" : "personal:") + (official ? fileName : hash),
                Name = Path.GetFileNameWithoutExtension(fileName),
                FilePath = path,
                IsBuiltIn = official,
                Category = official ? OfficialWallpaperManifest.GetCategory(hash) : CategoryService.GetPersonalDefaultCategory(),
                CollectionName = official ? string.Empty : CustomCollectionService.GetCollectionForWallpaper(hash),
                Sha256 = hash,
                FileSizeBytes = fileInfo.Length,
                PixelWidth = width,
                PixelHeight = height,
                FileTypeLabel = Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant(),
                IsFavorite = favorites.Contains(hash),
                Preview = null
            };
        }

        private static string ValidatePersonalPath(string path)
        {
            string libraryRoot = Path.GetFullPath(AppPaths.Library).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(path);
            if (!candidate.StartsWith(libraryRoot, StringComparison.OrdinalIgnoreCase) ||
                !ImageFilePolicy.IsAllowed(candidate) || !File.Exists(candidate))
                throw new InvalidOperationException("The selected file is not a valid item inside My Wallpapers.");
            return candidate;
        }

        private static string GetUniqueDestination(string name, string extension)
        {
            string basePath = Path.Combine(AppPaths.Library, name);
            string candidate = basePath + extension;
            int suffix = 2;
            while (File.Exists(candidate) || File.Exists(candidate + ".pending"))
            {
                candidate = basePath + " (" + suffix.ToString() + ")" + extension;
                suffix++;
            }
            return candidate;
        }

        private static string CleanDisplayName(string value)
        {
            string result = (value ?? string.Empty).Trim();
            foreach (char invalid in Path.GetInvalidFileNameChars()) result = result.Replace(invalid, '_');
            result = result.Trim('.', ' ');
            if (result.Length == 0) result = "Wallpaper";
            if (result.Length > 90) result = result.Substring(0, 90).Trim();
            return result;
        }

        private static string GuidFromText(string value)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(value));
                return BitConverter.ToString(bytes, 0, 12).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception ex) { AppLogger.Warning("Temporary library cleanup failed for " + Path.GetFileName(path) + ": " + ex.Message); }
        }
    }
}
