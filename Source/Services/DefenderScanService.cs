using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace WallpaperStudio.Services
{
    internal static class DefenderScanService
    {
        public static void ScanOrThrow(IEnumerable<string> imagePaths)
        {
            string[] files = (imagePaths ?? Enumerable.Empty<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x)).Select(Path.GetFullPath).ToArray();
            if (files.Length == 0) return;
            foreach (string file in files)
                if (!File.Exists(file)) throw new FileNotFoundException("A staged image to scan could not be found.", file);

            string scanDirectory = Path.GetDirectoryName(files[0]);
            if (files.Any(x => !string.Equals(Path.GetDirectoryName(x), scanDirectory, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("The Defender scan batch must be isolated in one temporary directory.");

            string scanner = FindScanner();
            if (scanner == null)
                throw new InvalidOperationException("Microsoft Defender command-line scanning is not available on this PC. The images were not imported. Turn off the optional Defender import scan in Settings or restore Microsoft Defender.");

            Dictionary<string, string> hashes = files.ToDictionary(x => x, ImageFilePolicy.ComputeSha256, StringComparer.OrdinalIgnoreCase);
            AppLogger.Info("Starting local Microsoft Defender custom scan for an isolated import batch. Count=" + files.Length +
                "; The scan is non-remediating; any detection or scan error blocks the complete batch.");
            using (Process process = new Process())
            {
                process.StartInfo = new ProcessStartInfo
                {
                    FileName = scanner,
                    // Scan the private per-import directory once. -DisableRemediation
                    // reports detections rather than changing temporary import files.
                    Arguments = "-Scan -ScanType 3 -File \"" + scanDirectory.Replace("\"", "") + "\" -DisableRemediation",
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                try
                {
                    if (!process.Start()) throw new InvalidOperationException("Microsoft Defender could not start the requested scan.");
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    AppLogger.Warning("Defender elevation was declined or could not be started. The import batch is blocked.");
                    throw new InvalidOperationException("Windows administrator approval is required for this Defender scan. The images were not imported.", ex);
                }
                if (!process.WaitForExit(300000))
                {
                    try { process.Kill(); } catch { }
                    throw new TimeoutException("Microsoft Defender did not finish scanning this import batch within five minutes. None of the images were imported.");
                }
                AppLogger.Info("Microsoft Defender batch scan finished. ExitCode=" + process.ExitCode + "; Files=" + files.Length + ".");
                if (process.ExitCode != 0)
                    throw new InvalidDataException("Microsoft Defender reported a threat or scan error (exit code " + process.ExitCode + "). None of the images were imported. Check Windows Security for details.");
            }

            foreach (KeyValuePair<string, string> item in hashes)
            {
                if (!File.Exists(item.Key))
                    throw new InvalidDataException("A staged image changed or disappeared during Defender scanning. None of the images were imported.");
                string afterHash = ImageFilePolicy.ComputeSha256(item.Key);
                if (!string.Equals(item.Value, afterHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("A staged image changed during Defender scanning. None of the images were imported.");
            }
            AppLogger.Info("Defender clean-scan result verified. Every staged image remains byte-for-byte unchanged.");
        }

        private static string FindScanner()
        {
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string fixedPath = Path.Combine(programFiles, "Windows Defender", "MpCmdRun.exe");
            if (File.Exists(fixedPath)) return fixedPath;
            try
            {
                string platform = Path.Combine(programData, "Microsoft", "Windows Defender", "Platform");
                if (Directory.Exists(platform))
                {
                    string found = Directory.GetDirectories(platform)
                        .OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase)
                        .Select(x => Path.Combine(x, "MpCmdRun.exe"))
                        .FirstOrDefault(File.Exists);
                    if (found != null) return found;
                }
            }
            catch (Exception ex) { AppLogger.Warning("Defender scanner discovery failed. " + ex.Message); }
            return null;
        }
    }
}
