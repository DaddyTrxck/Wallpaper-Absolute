namespace WallpaperStudio.Models
{
    internal sealed class WallpaperApplyTarget
    {
        public MonitorInfo Monitor { get; set; }
        public string BitmapPath { get; set; }
        public string DisplayName { get { return Monitor == null ? "Unknown display" : Monitor.DisplayName; } }
    }
}
