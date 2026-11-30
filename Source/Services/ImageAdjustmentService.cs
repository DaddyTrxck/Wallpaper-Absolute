using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WallpaperStudio.Services
{
    internal static class ImageAdjustmentService
    {
        public static BitmapSource Adjust(BitmapSource source, double brightness, double contrast, double saturation)
        {
            if (source == null) throw new ArgumentNullException("source");
            FormatConvertedBitmap converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int width = converted.PixelWidth, height = converted.PixelHeight, stride = width * 4;
            byte[] pixels = new byte[checked(stride * height)];
            converted.CopyPixels(pixels, stride, 0);
            double contrastFactor = (100.0 + contrast) / 100.0;
            contrastFactor *= contrastFactor;
            double saturationFactor = Math.Max(0, (100.0 + saturation) / 100.0);
            double brightnessOffset = brightness * 2.55;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                double b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                double luminance = 0.114 * b + 0.587 * g + 0.299 * r;
                b = luminance + (b - luminance) * saturationFactor;
                g = luminance + (g - luminance) * saturationFactor;
                r = luminance + (r - luminance) * saturationFactor;
                pixels[i] = Clamp(((b / 255.0 - 0.5) * contrastFactor + 0.5) * 255.0 + brightnessOffset);
                pixels[i + 1] = Clamp(((g / 255.0 - 0.5) * contrastFactor + 0.5) * 255.0 + brightnessOffset);
                pixels[i + 2] = Clamp(((r / 255.0 - 0.5) * contrastFactor + 0.5) * 255.0 + brightnessOffset);
            }
            BitmapSource adjusted = BitmapSource.Create(width, height, converted.DpiX, converted.DpiY,
                PixelFormats.Bgra32, null, pixels, stride);
            adjusted.Freeze();
            return adjusted;
        }

        public static void SavePng(BitmapSource image, string path)
        {
            if (image == null) throw new ArgumentNullException("image");
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (FileStream output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                encoder.Save(output);
                output.Flush(true);
            }
        }

        private static byte Clamp(double value) { return (byte)Math.Max(0, Math.Min(255, Math.Round(value))); }
    }
}
