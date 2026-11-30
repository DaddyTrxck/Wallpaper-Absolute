using System;
using System.IO;

namespace WallpaperStudio.Services
{
    internal static class AppPaths
    {
        public static readonly string Root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WallpaperStudio");
        public static readonly string Library = Path.Combine(Root, "Library");
        public static readonly string Cache = Path.Combine(Root, "Cache");
        public static readonly string BuiltInCache = Path.Combine(Cache, "Official");
        public static readonly string AppliedCache = Path.Combine(Cache, "Applied");
        public static readonly string ThumbnailCache = Path.Combine(Cache, "Thumbnails");
        public static readonly string TransitionCache = Path.Combine(Cache, "Transitions");
        public static readonly string ImportTemp = Path.Combine(Cache, "ImportTemp");
        public static readonly string Logs = Path.Combine(Root, "Logs");
        public static readonly string Backups = Path.Combine(Root, "Backups");
        public static readonly string FavoritesFile = Path.Combine(Root, "favorites.txt");
        public static readonly string RotationFile = Path.Combine(Root, "rotation.state");
        public static readonly string ScheduledFile = Path.Combine(Root, "scheduled.state");
        public static readonly string ActiveWallpapersFile = Path.Combine(Root, "active-wallpapers.state");
        public static readonly string IntegrityFile = Path.Combine(Root, "library.integrity");
        public static readonly string RecoveryFile = Path.Combine(Root, "recovery.state");
        public static readonly string SettingsFile = Path.Combine(Root, "settings.state");
        public static readonly string CollectionsFile = Path.Combine(Root, "collections.state");
        public static readonly string LibraryIndexFile = Path.Combine(Root, "library.index");

        public static void EnsureCreated()
        {
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(Library);
            Directory.CreateDirectory(Cache);
            Directory.CreateDirectory(BuiltInCache);
            Directory.CreateDirectory(AppliedCache);
            Directory.CreateDirectory(ThumbnailCache);
            Directory.CreateDirectory(TransitionCache);
            Directory.CreateDirectory(ImportTemp);
            Directory.CreateDirectory(Logs);
            Directory.CreateDirectory(Backups);
        }
    }
}
