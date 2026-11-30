using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WallpaperStudio.Services
{
    internal static class ImageFilePolicy
    {
        private static readonly HashSet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpeg", ".jpg", ".png", ".webp", ".bmp", ".tiff",
            ".heif", ".afiv", ".avif", ".heic", ".ico"
        };

        private const long MaximumFileBytes = 150L * 1024L * 1024L;
        private const long MaximumPixels = 50000000L;
        private const int MaximumDimension = 16000;

        public static string DialogFilter
        {
            // Keep technical file suffixes out of the user interface. Selected files
            // are checked against the private allowlist immediately after selection.
            get { return "Wallpaper images|*.*"; }
        }

        public static bool IsAllowed(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && AllowedExtensions.Contains(Path.GetExtension(path));
        }

        public static void CopyWithinLimit(string sourcePath, string destinationPath)
        {
            using (FileStream input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (input.Length <= 0 || input.Length > MaximumFileBytes)
                    throw new InvalidDataException("The selected image is empty or exceeds the supported size limit.");
                using (FileStream output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[1024 * 1024];
                    long total = 0;
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += read;
                        if (total > MaximumFileBytes) throw new InvalidDataException("The selected image exceeds the supported size limit.");
                        output.Write(buffer, 0, read);
                    }
                    output.Flush(true);
                }
            }
        }

        public static void Validate(string path)
        {
            FileInfo info = new FileInfo(path);
            if (!info.Exists || info.Length <= 0 || info.Length > MaximumFileBytes)
                throw new InvalidDataException("The selected image is empty or exceeds the supported size limit.");
            if (!IsAllowed(path)) throw new InvalidDataException("This file cannot be added to the wallpaper library.");

            // Read only decoder metadata first. The pixel and dimension limit is checked
            // before any large pixel buffer is requested from the Windows imaging codec.
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
                if (decoder.Frames == null || decoder.Frames.Count == 0)
                    throw new InvalidDataException("Windows could not read this image or a compatible imaging codec is unavailable.");
                EnsureStillImage(decoder);
                CheckDimensions(decoder.Frames[0].PixelWidth, decoder.Frames[0].PixelHeight);
            }

            // Decode a small sample, not the full-resolution source, to catch corrupt
            // pixel data while bounding import-time memory use.
            BitmapSource sample = LoadPreview(path, 512) as BitmapSource;
            if (sample == null) throw new InvalidDataException("The image decoder returned no pixel data.");
            int bytesPerPixel = Math.Max(1, (sample.Format.BitsPerPixel + 7) / 8);
            int stride = checked(sample.PixelWidth * bytesPerPixel);
            byte[] pixels = new byte[checked(stride * sample.PixelHeight)];
            sample.CopyPixels(pixels, stride, 0);
            if (pixels.Length == 0) throw new InvalidDataException("The image decoder returned no pixel data.");
        }

        public static string ComputeSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return ToHex(sha.ComputeHash(input));
        }

        public static string ComputeSha256(Stream stream)
        {
            using (SHA256 sha = SHA256.Create()) return ToHex(sha.ComputeHash(stream));
        }

        public static void ReadDimensions(string path, out int width, out int height)
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
                if (decoder.Frames == null || decoder.Frames.Count == 0)
                    throw new InvalidDataException("The image has no readable frames.");
                EnsureStillImage(decoder);
                width = decoder.Frames[0].PixelWidth;
                height = decoder.Frames[0].PixelHeight;
                CheckDimensions(width, height);
            }
        }

        public static void CreateDesktopBitmap(string sourcePath, string destinationPath, int targetWidth, int targetHeight)
        {
            ValidateTarget(targetWidth, targetHeight);
            string tempPath = destinationPath + ".creating";
            try
            {
                BitmapSource frame = LoadFrame(sourcePath);
                RenderTargetBitmap exact = RenderFill(frame, targetWidth, targetHeight, 1.0, null);
                SaveBitmap(exact, tempPath);
                ReplaceFile(tempPath, destinationPath);
            }
            catch
            {
                TryDelete(tempPath);
                throw;
            }
        }

        public static void CreateTransitionBitmap(string previousPath, string nextPath, string destinationPath,
            int targetWidth, int targetHeight, double progress)
        {
            ValidateTarget(targetWidth, targetHeight);
            if (progress < 0 || progress > 1) throw new ArgumentOutOfRangeException("progress");
            string tempPath = destinationPath + ".creating";
            try
            {
                BitmapSource next = LoadFrame(nextPath);
                BitmapSource previous = null;
                if (!string.IsNullOrWhiteSpace(previousPath) && File.Exists(previousPath))
                {
                    try { previous = LoadFrame(previousPath); }
                    catch (Exception ex) { AppLogger.Warning("Previous desktop wallpaper could not be decoded for the visual transition; the transition will fade from black. " + ex.Message); }
                }
                RenderTargetBitmap image = RenderFill(next, targetWidth, targetHeight, progress, previous);
                SaveBitmap(image, tempPath);
                ReplaceFile(tempPath, destinationPath);
            }
            catch
            {
                TryDelete(tempPath);
                throw;
            }
        }

        public static ImageSource LoadPreview(string path)
        {
            return LoadPreview(path, 560);
        }

        public static ImageSource LoadLargePreview(string path)
        {
            return LoadPreview(path, 2600);
        }

        public static ImageSource LoadPreview(string path, int maximumDecodeWidth)
        {
            int decodeWidth;
            int decodeHeight;
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                BitmapDecoder metadata = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
                if (metadata.Frames == null || metadata.Frames.Count == 0)
                    throw new InvalidDataException("The selected wallpaper has no readable image frame.");
                int sourceWidth = metadata.Frames[0].PixelWidth;
                int sourceHeight = metadata.Frames[0].PixelHeight;
                CheckDimensions(sourceWidth, sourceHeight);
                decodeWidth = sourceWidth >= sourceHeight ? Math.Max(64, maximumDecodeWidth) : 0;
                decodeHeight = sourceHeight > sourceWidth ? Math.Max(64, maximumDecodeWidth) : 0;
            }

            BitmapImage image = new BitmapImage();
            using (FileStream previewStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
                if (decodeHeight > 0) image.DecodePixelHeight = decodeHeight;
                image.StreamSource = previewStream;
                image.EndInit();
                image.Freeze();
            }
            return image;
        }

        public static BitmapSource LoadFullResolution(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new FileNotFoundException("The original wallpaper file is unavailable.", path);
            return LoadFrame(path);
        }

        private static BitmapSource LoadFrame(string path)
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames == null || decoder.Frames.Count == 0)
                    throw new InvalidDataException("Windows could not decode the wallpaper image.");
                EnsureStillImage(decoder);
                BitmapFrame frame = decoder.Frames[0];
                CheckDimensions(frame.PixelWidth, frame.PixelHeight);
                if (frame.CanFreeze) frame.Freeze();
                return frame;
            }
        }

        private static RenderTargetBitmap RenderFill(BitmapSource next, int width, int height, double opacity, BitmapSource previous)
        {
            DrawingVisual visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (DrawingContext drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
                if (previous != null) DrawFill(drawing, previous, width, height, 1.0);
                DrawFill(drawing, next, width, height, opacity);
            }
            RenderTargetBitmap target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            target.Freeze();
            return target;
        }

        private static void DrawFill(DrawingContext drawing, BitmapSource image, int width, int height, double opacity)
        {
            double scale = Math.Max(width / (double)image.PixelWidth, height / (double)image.PixelHeight);
            double scaledWidth = image.PixelWidth * scale;
            double scaledHeight = image.PixelHeight * scale;
            double left = (width - scaledWidth) / 2.0;
            double top = (height - scaledHeight) / 2.0;
            if (opacity < 0.999) drawing.PushOpacity(opacity);
            drawing.DrawImage(image, new Rect(left, top, scaledWidth, scaledHeight));
            if (opacity < 0.999) drawing.Pop();
        }

        private static void SaveBitmap(BitmapSource bitmap, string path)
        {
            JpegBitmapEncoder encoder = new JpegBitmapEncoder { QualityLevel = 94 };
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (FileStream output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                encoder.Save(output);
                output.Flush(true);
            }
        }

        private static void ReplaceFile(string source, string destination)
        {
            if (File.Exists(destination))
            {
                string backup = destination + ".old";
                try { File.Replace(source, destination, backup, true); }
                finally { TryDelete(backup); }
            }
            else File.Move(source, destination);
        }

        private static void ValidateTarget(int width, int height)
        {
            if (width <= 0 || height <= 0 || width > MaximumDimension || height > MaximumDimension ||
                (long)width * height > MaximumPixels)
                throw new InvalidDataException("Windows reported an unsupported display size.");
        }

        private static void EnsureStillImage(BitmapDecoder decoder)
        {
            if (decoder is GifBitmapDecoder)
                throw new InvalidDataException("Only still images are supported. Please choose a still image.");
            // ICO files commonly contain multiple resolution variants of one static
            // icon. That is still a single, non-animated image, so select its first frame.
            if (decoder.Frames.Count > 1 && !(decoder is IconBitmapDecoder))
                throw new InvalidDataException("Only single-image still files are supported. Please choose a still image rather than a multi-page file.");
        }

        private static void CheckDimensions(int width, int height)
        {
            if (width <= 0 || height <= 0 || width > MaximumDimension || height > MaximumDimension ||
                (long)width * (long)height > MaximumPixels)
                throw new InvalidDataException("This image is larger than the safe processing limit.");
        }

        private static string ToHex(byte[] value)
        {
            return BitConverter.ToString(value).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception ex) { AppLogger.Warning("Temporary image cleanup failed for " + Path.GetFileName(path) + ": " + ex.Message); }
        }
    }
}
