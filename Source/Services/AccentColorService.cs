using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WallpaperStudio.Services
{
    internal static class AccentColorService
    {
        private static readonly Color DefaultAccent = Color.FromRgb(124, 156, 255);
        private const int MaximumSampleDimension = 96;
        private const int MaximumSampleBytes = 1024 * 1024;

        public static bool TryExtractAccent(string path, out Color accent)
        {
            accent = DefaultAccent;
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;

                // Decode a very small, frozen WPF image. Freezing every imaging object
                // before pixel access makes the sample safe for background-thread use.
                BitmapSource source = ImageFilePolicy.LoadPreview(path, MaximumSampleDimension) as BitmapSource;
                if (source == null) return false;
                if (source.CanFreeze && !source.IsFrozen) source.Freeze();
                if (source.PixelWidth <= 0 || source.PixelHeight <= 0 ||
                    source.PixelWidth > MaximumSampleDimension || source.PixelHeight > MaximumSampleDimension)
                    return false;

                FormatConvertedBitmap converted = new FormatConvertedBitmap();
                converted.BeginInit();
                converted.Source = source;
                converted.DestinationFormat = PixelFormats.Bgra32;
                converted.EndInit();
                if (converted.CanFreeze) converted.Freeze();

                int stride = checked(converted.PixelWidth * 4);
                int byteCount = checked(stride * converted.PixelHeight);
                if (byteCount <= 0 || byteCount > MaximumSampleBytes) return false;
                byte[] pixels = new byte[byteCount];
                converted.CopyPixels(pixels, stride, 0);

                int[] hueCounts = new int[24];
                double[] saturationSums = new double[24];
                int samples = 0;
                for (int i = 0; i + 3 < pixels.Length; i += 4)
                {
                    double b = pixels[i] / 255.0;
                    double g = pixels[i + 1] / 255.0;
                    double r = pixels[i + 2] / 255.0;
                    double max = Math.Max(r, Math.Max(g, b));
                    double min = Math.Min(r, Math.Min(g, b));
                    double delta = max - min;
                    double saturation = max <= 0.001 ? 0 : delta / max;
                    if (saturation < 0.28 || max < 0.20 || max > 0.98) continue;

                    double hue;
                    if (delta < 0.0001) hue = 0;
                    else if (max == r) hue = 60 * (((g - b) / delta) % 6);
                    else if (max == g) hue = 60 * (((b - r) / delta) + 2);
                    else hue = 60 * (((r - g) / delta) + 4);
                    if (hue < 0) hue += 360;
                    int bucket = (int)Math.Floor(hue / 15.0) % 24;
                    if (bucket < 0 || bucket >= hueCounts.Length) continue;
                    hueCounts[bucket]++;
                    saturationSums[bucket] += saturation;
                    samples++;
                }

                if (samples < 8) { accent = DefaultAccent; return true; }
                int selected = 0;
                for (int i = 1; i < hueCounts.Length; i++)
                    if (hueCounts[i] > hueCounts[selected]) selected = i;
                double chosenHue = selected * 15.0 + 7.5;
                double chosenSaturation = hueCounts[selected] == 0 ? 0.62 : saturationSums[selected] / hueCounts[selected];
                chosenSaturation = Math.Max(0.48, Math.Min(0.76, chosenSaturation * 0.78));
                accent = HslToRgb(chosenHue, chosenSaturation, 0.66);
                return true;
            }
            catch (Exception ex)
            {
                // Accent extraction is strictly decorative. A decoding, codec, or
                // allocation error must never be able to interrupt wallpaper preview.
                AppLogger.Warning("Dynamic accent sampling failed safely; the current theme accent will be retained. " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        private static Color HslToRgb(double h, double s, double l)
        {
            double c = (1 - Math.Abs(2 * l - 1)) * s;
            double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
            double m = l - c / 2;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; }
            else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; }
            else { r = c; b = x; }
            return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }
    }
}
