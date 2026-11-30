namespace WallpaperStudio.Models
{
    public sealed class MonitorInfo
    {
        public string DevicePath { get; set; }
        public string DisplayName { get; set; }
        public int Left { get; set; }
        public int Top { get; set; }
        public int WidthPixels { get; set; }
        public int HeightPixels { get; set; }
        public uint DpiX { get; set; }
        public uint DpiY { get; set; }
        public int ScalePercent { get; set; }
        public bool IsAllDisplays { get; set; }
        public string ResolutionLabel { get { return WidthPixels + " × " + HeightPixels; } }
        public string ScaleLabel { get { return ScalePercent + "%"; } }
        public override string ToString() { return DisplayName; }
    }
}
