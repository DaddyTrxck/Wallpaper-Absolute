using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace WallpaperStudio.Models
{
    public sealed class WallpaperItem : INotifyPropertyChanged
    {
        private string _name;
        private bool _isFavorite;
        private ImageSource _preview;

        public string Id { get; set; }
        public string FilePath { get; set; }
        public bool IsBuiltIn { get; set; }
        public string Category { get; set; }
        public string Sha256 { get; set; }
        public long FileSizeBytes { get; set; }
        public int PixelWidth { get; set; }
        public int PixelHeight { get; set; }
        public string FileTypeLabel { get; set; }
        public string CollectionName { get; set; }

        public string Name
        {
            get { return _name; }
            set { _name = value; OnPropertyChanged(); }
        }

        public bool IsFavorite
        {
            get { return _isFavorite; }
            set { _isFavorite = value; OnPropertyChanged(); OnPropertyChanged("FavoriteGlyph"); }
        }

        public ImageSource Preview
        {
            get { return _preview; }
            set { _preview = value; OnPropertyChanged(); }
        }

        public string FavoriteGlyph { get { return IsFavorite ? "★" : "☆"; } }
        public string ResolutionLabel { get { return PixelWidth + " × " + PixelHeight + " pixels"; } }
        public string FileSizeLabel
        {
            get
            {
                double mb = FileSizeBytes / 1048576.0;
                return mb >= 1.0 ? mb.ToString("0.00") + " MB" : (FileSizeBytes / 1024.0).ToString("0") + " KB";
            }
        }
        public string ChecksumLabel
        {
            get { return string.IsNullOrEmpty(Sha256) ? "Unavailable" : Sha256.Substring(0, Math.Min(16, Sha256.Length)).ToUpperInvariant(); }
        }
        public string SourceLabel { get { return IsBuiltIn ? "OFFICIAL WALLPAPERS" : "MY WALLPAPERS"; } }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
