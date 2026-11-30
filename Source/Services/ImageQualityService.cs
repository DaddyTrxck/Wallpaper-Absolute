using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WallpaperStudio.Services
{
    internal sealed class ImageQualityReport
    {
        public string ResolutionAssessment { get; set; }
        public string AspectAssessment { get; set; }
        public string SharpnessAssessment { get; set; }
        public string Summary { get { return "Estimated check: " + ResolutionAssessment + " · " + AspectAssessment + " · " + SharpnessAssessment + ". These are visual-fit estimates, not a guarantee of perceived quality."; } }
    }

    internal static class ImageQualityService
    {
        public static ImageQualityReport Analyze(string path, int targetWidth, int targetHeight)
        {
            int width, height;
            ImageFilePolicy.ReadDimensions(path, out width, out height);
            int targetW = Math.Max(1, targetWidth);
            int targetH = Math.Max(1, targetHeight);
            double ratioDifference = Math.Abs((double)width / height - (double)targetW / targetH) / ((double)targetW / targetH);
            string resolution = width >= targetW && height >= targetH ? "Resolution meets this display" :
                (width * (long)height >= targetW * (long)targetH * 0.65 ? "Suitable with mild upscaling" : "May look soft on this display");
            string aspect = ratioDifference < 0.04 ? "Aspect ratio is a close fit" : ratioDifference < 0.18 ? "Some cropping expected" : "Significant cropping expected";
            string sharpness = "Sharpness not measured";
            try
            {
                BitmapSource preview = ImageFilePolicy.LoadPreview(path, 256) as BitmapSource;
                if (preview != null)
                {
                    FormatConvertedBitmap converted = new FormatConvertedBitmap(preview, PixelFormats.Bgra32, null, 0);
                    int w = converted.PixelWidth, h = converted.PixelHeight, stride = w * 4;
                    byte[] p = new byte[stride * h]; converted.CopyPixels(p, stride, 0);
                    if (w > 4 && h > 4)
                    {
                        double sum = 0, sumSq = 0; int count = 0;
                        for (int y = 1; y < h - 1; y += 2)
                            for (int x = 1; x < w - 1; x += 2)
                            {
                                int i = y * stride + x * 4;
                                double center = Luma(p, i);
                                double lap = Luma(p, i - 4) + Luma(p, i + 4) + Luma(p, i - stride) + Luma(p, i + stride) - 4 * center;
                                sum += lap; sumSq += lap * lap; count++;
                            }
                        double variance = count == 0 ? 0 : sumSq / count - (sum / count) * (sum / count);
                        sharpness = variance < 22 ? "Potentially soft image" : variance < 95 ? "Moderate detail" : "High edge detail";
                    }
                }
            }
            catch (Exception ex) { AppLogger.Warning("Quality sharpness estimate could not be calculated. " + ex.Message); }
            return new ImageQualityReport { ResolutionAssessment = resolution, AspectAssessment = aspect, SharpnessAssessment = sharpness };
        }

        private static double Luma(byte[] p, int i) { return 0.114 * p[i] + 0.587 * p[i + 1] + 0.299 * p[i + 2]; }
    }
}
