using System;
using System.IO;
using System.Text;

namespace WallpaperStudio.Services
{
    /// <summary>
    /// Small, dependency-free diagnostic logger. Each application session gets a
    /// separate, clearly named text log. Logs stay outside the install directory
    /// by default so normal users do not need administrator rights.
    /// </summary>
    internal static class AppLogger
    {
        private static readonly object Sync = new object();
        private static string _logPath;
        private static readonly UTF8Encoding Utf8WithoutBom = new UTF8Encoding(false);

        public static void StartSession()
        {
            try
            {
                lock (Sync)
                {
                    string directory = GetLogDirectory();
                    _logPath = CreateSessionLog(directory);
                    string header = "Log file: " + Path.GetFileName(_logPath) + Environment.NewLine +
                        "Wallpaper Studio application log" + Environment.NewLine +
                        "Started: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz") + Environment.NewLine;
                    File.AppendAllText(_logPath, header, Utf8WithoutBom);
                }

                Write("INFO", "Application session started. Version=" +
                    typeof(App).Assembly.GetName().Version + "; OS=" + Environment.OSVersion +
                    "; 64-bit OS=" + Environment.Is64BitOperatingSystem +
                    "; 64-bit process=" + Environment.Is64BitProcess);
            }
            catch
            {
                // Logging must never prevent the wallpaper manager from opening.
            }
        }

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        public static void Warning(string message)
        {
            Write("WARN", message);
        }

        public static void Error(string context, Exception exception)
        {
            string details = context ?? "Unexpected error";
            if (exception != null)
                details += Environment.NewLine + exception;
            Write("ERROR", details);
        }

        public static void Error(string context)
        {
            Write("ERROR", context ?? "Unexpected error");
        }

        private static void Write(string level, string message)
        {
            try
            {
                lock (Sync)
                {
                    if (string.IsNullOrWhiteSpace(_logPath))
                    {
                        string directory = GetLogDirectory();
                        _logPath = CreateSessionLog(directory);
                        string header = "Log file: " + Path.GetFileName(_logPath) + Environment.NewLine +
                            "Wallpaper Studio application log" + Environment.NewLine +
                            "Started: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz") + Environment.NewLine;
                        File.AppendAllText(_logPath, header, Utf8WithoutBom);
                    }

                    string safeMessage = message ?? string.Empty;
                    string entry = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz") +
                        " [" + level + "] " + safeMessage + Environment.NewLine;
                    File.AppendAllText(_logPath, entry, Utf8WithoutBom);
                }
            }
            catch
            {
                // A log write failure must not crash or block the app.
            }
        }

        private static string GetLogDirectory()
        {
            string directory = Environment.GetEnvironmentVariable("WALLPAPERSTUDIO_LOG_DIR");
            return string.IsNullOrWhiteSpace(directory) ? AppPaths.Logs : directory;
        }

        private static string CreateSessionLog(string directory)
        {
            Directory.CreateDirectory(directory);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            for (int attempt = 0; attempt < 100; attempt++)
            {
                string suffix = attempt == 0 ? string.Empty : "_" + attempt.ToString("00");
                string name = "app_" + stamp + suffix + ".txt";
                string path = Path.Combine(directory, name);
                try
                {
                    using (new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                    {
                    }
                    return path;
                }
                catch (IOException)
                {
                    // Another launch may have created the same second's filename.
                }
            }

            throw new IOException("Could not create a unique application log file.");
        }
    }
}
