using System;
using System.IO;
using System.Linq;
using System.Text;

namespace WallpaperStudio.Services
{
    public sealed class AppSettingsState
    {
        public string Theme { get; set; }
        public bool DynamicAccent { get; set; }
        public bool AmbientInterface { get; set; }
        public string GalleryLayout { get; set; }
        public bool ScanImportsWithDefender { get; set; }
        public bool ResourceMonitoring { get; set; }

        public AppSettingsState()
        {
            Theme = "Dark";
            DynamicAccent = false;
            AmbientInterface = false;
            GalleryLayout = "Comfortable";
            ScanImportsWithDefender = false;
            ResourceMonitoring = true;
        }
    }

    internal static class AppSettingsService
    {
        public static AppSettingsState Load()
        {
            AppSettingsState state = new AppSettingsState();
            AppPaths.EnsureCreated();
            try
            {
                if (!File.Exists(AppPaths.SettingsFile)) return state;
                foreach (string line in File.ReadAllLines(AppPaths.SettingsFile))
                {
                    int split = line.IndexOf('=');
                    if (split <= 0) continue;
                    string key = line.Substring(0, split).Trim();
                    string value = line.Substring(split + 1).Trim();
                    if (key == "theme" && (value == "Dark" || value == "Light")) state.Theme = value;
                    else if (key == "dynamicAccent") state.DynamicAccent = value == "1";
                    else if (key == "ambientInterface") state.AmbientInterface = value == "1";
                    else if (key == "galleryLayout" && new[] { "Compact", "Comfortable", "Spacious" }.Contains(value)) state.GalleryLayout = value;
                    else if (key == "scanImportsWithDefender") state.ScanImportsWithDefender = value == "1";
                    else if (key == "resourceMonitoring") state.ResourceMonitoring = value != "0";
                }
            }
            catch (Exception ex) { AppLogger.Error("Application settings could not be loaded; safe defaults are being used.", ex); }
            return state;
        }

        public static void Save(AppSettingsState state)
        {
            if (state == null) throw new ArgumentNullException("state");
            AppPaths.EnsureCreated();
            string content = "version=2" + Environment.NewLine +
                "theme=" + (state.Theme == "Light" ? "Light" : "Dark") + Environment.NewLine +
                "dynamicAccent=" + (state.DynamicAccent ? "1" : "0") + Environment.NewLine +
                "ambientInterface=" + (state.AmbientInterface ? "1" : "0") + Environment.NewLine +
                "galleryLayout=" + (new[] { "Compact", "Comfortable", "Spacious" }.Contains(state.GalleryLayout) ? state.GalleryLayout : "Comfortable") + Environment.NewLine +
                "scanImportsWithDefender=" + (state.ScanImportsWithDefender ? "1" : "0") + Environment.NewLine +
                "resourceMonitoring=" + (state.ResourceMonitoring ? "1" : "0") + Environment.NewLine;
            AtomicWrite(AppPaths.SettingsFile, content);
            AppLogger.Info("Local app settings saved. Theme=" + state.Theme + "; DynamicAccent=" + state.DynamicAccent +
                "; AmbientInterface=" + state.AmbientInterface + "; GalleryLayout=" + state.GalleryLayout + "; DefenderScan=" + state.ScanImportsWithDefender +
                "; ResourceMonitoring=" + state.ResourceMonitoring + ".");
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
