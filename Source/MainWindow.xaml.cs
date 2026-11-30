using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WallpaperStudio.Models;
using WallpaperStudio.Services;

namespace WallpaperStudio
{
    public partial class MainWindow : Window
    {
        private readonly WallpaperLibraryService _library;
        private readonly List<WallpaperItem> _allWallpapers;
        private readonly ObservableCollection<WallpaperItem> _visibleWallpapers;
        private readonly DispatcherTimer _toastTimer;
        private IList<MonitorInfo> _monitors;
        private WallpaperItem _selectedWallpaper;
        private string _scope = "official";
        private bool _initializing;
        private bool _isApplying;
        private readonly CancellationTokenSource _thumbnailCancellation = new CancellationTokenSource();
        private readonly object _thumbnailSync = new object();
        private readonly Queue<WallpaperItem> _thumbnailQueue = new Queue<WallpaperItem>();
        private readonly HashSet<string> _thumbnailQueuedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _thumbnailWorkerRunning;
        private int _thumbnailKeepStart;
        private int _thumbnailKeepEnd = 48;
        private bool _personalCollectionLoaded;
        private Task<IList<WallpaperItem>> _personalLoadTask;
        private int _navigationVersion;
        private AppSettingsState _settings;
        private readonly DispatcherTimer _resourceMonitorTimer;
        private ResourceSnapshot _latestResourceSnapshot;
        private DateTime _lastResourceWarningUtc = DateTime.MinValue;
        private DateTime _lastAdaptiveMemorySampleUtc = DateTime.MinValue;
        private SettingsWindow _settingsWindow;
        private DispatcherTimer _editorRefreshTimer;
        private BitmapSource _editorBaseImage;
        private int _editorRevision;
        private int _accentRequestVersion;
        private bool _previewPanActive;
        private Point _previewPanStart;
        private double _previewTranslateStartX;
        private double _previewTranslateStartY;

        public event EventHandler InitialCollectionReady;

        public MainWindow()
        {
            InitializeComponent();
            _settings = ((App)Application.Current).Settings ?? AppSettingsService.Load();
            ThemeService.Apply(_settings.Theme, null, _settings.AmbientInterface);
            _library = new WallpaperLibraryService();
            _allWallpapers = new List<WallpaperItem>();
            _visibleWallpapers = new ObservableCollection<WallpaperItem>();
            Cards.ItemsSource = _visibleWallpapers;

            _toastTimer = new DispatcherTimer(DispatcherPriority.Background);
            _toastTimer.Interval = TimeSpan.FromSeconds(3);
            _toastTimer.Tick += ToastTimer_Tick;
            _resourceMonitorTimer = new DispatcherTimer(DispatcherPriority.Background);
            _resourceMonitorTimer.Interval = TimeSpan.FromSeconds(15);
            _resourceMonitorTimer.Tick += ResourceMonitorTimer_Tick;
            if (_settings.ResourceMonitoring) _resourceMonitorTimer.Start();
            _editorRefreshTimer = new DispatcherTimer(DispatcherPriority.Background);
            _editorRefreshTimer.Interval = TimeSpan.FromMilliseconds(240);
            _editorRefreshTimer.Tick += EditorRefreshTimer_Tick;
            AppLogger.Info("Main window constructed. Collection loading is deferred to a background worker. Theme=" + _settings.Theme +
                "; DynamicAccent=" + _settings.DynamicAccent + "; AmbientInterface=" + _settings.AmbientInterface + "; GalleryLayout=" + _settings.GalleryLayout + ".");
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _initializing = true;
            RotationToggle.IsEnabled = false;
            ApplyButton.IsEnabled = false;
            try
            {
                _scope = "official";
                try { _latestResourceSnapshot = ResourceMonitorService.Capture(); }
                catch (Exception resourceError) { AppLogger.Warning("Initial local resource snapshot unavailable. " + resourceError.Message); }
                CollectionTitle.Text = "Official Wallpapers";
                RotationToggle.IsChecked = RotationService.IsEnabled();
                UpdatePageControls();
                LoadingPanel.Visibility = Visibility.Visible;
                EmptyPanel.Visibility = Visibility.Collapsed;
                CountLabel.Text = "Preparing collection…";
                await Dispatcher.Yield(DispatcherPriority.Render);

                AppLogger.Info("Beginning asynchronous local collection metadata load.");
                // The default view is the embedded official collection. Load its small
                // metadata catalog first; personal-library hashing is deferred until the
                // user opens My Wallpapers so a large private library cannot delay startup.
                IList<WallpaperItem> loaded = await Task.Run(() => _library.LoadOfficial());
                _allWallpapers.Clear();
                _allWallpapers.AddRange(loaded);
                _personalCollectionLoaded = false;
                AppLogger.Info("Initial official catalog indexed. Official=" + _allWallpapers.Count +
                    "; Personal collection indexing deferred until the user opens My Wallpapers.");

                UpdateCategories();
                LoadingPanel.Visibility = Visibility.Collapsed;
                RefreshCards();
                _initializing = false;
                RotationToggle.IsEnabled = true;
                AppLogger.Info("First wallpaper collection frame displayed. Personal-library indexing, thumbnail generation and monitor discovery are deferred/background work.");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                InitialCollectionReady?.Invoke(this, EventArgs.Empty);

                // RefreshCards queued only the first visible thumbnail region. Additional
                // regions are decoded lazily as the user scrolls, keeping memory bounded.
                AppLogger.Info("Starting deferred background recovery, monitor discovery, schedule synchronization and backup tasks.");
                await Task.Run(() =>
                {
                    try { RecoveryService.Recover(); }
                    catch (Exception ex) { AppLogger.Error("Background crash recovery failed.", ex); }
                    try
                    {
                        IList<MonitorInfo> found = MonitorService.GetMonitors();
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            _monitors = found;
                            PopulateMonitorTargets();
                            ApplyButton.IsEnabled = found != null && found.Count > 0;
                            RefreshDisplayInfo();
                            UpdatePreviewFrame();
                        }));
                    }
                    catch (Exception ex) { AppLogger.Error("Background monitor discovery failed. Wallpaper application will remain disabled until displays are detected.", ex); }

                    try { RotationService.SyncTaskToCurrentExecutable(); }
                    catch (Exception ex) { AppLogger.Error("Daily rotation task synchronization failed.", ex); }
                    try { ScheduledWallpaperService.SyncTasksToCurrentExecutable(); }
                    catch (Exception ex) { AppLogger.Error("One-time scheduled wallpaper task synchronization failed.", ex); }
                    try { ScheduledWallpaperService.RunDue(); }
                    catch (Exception ex) { AppLogger.Error("Due one-time wallpaper schedule catch-up failed.", ex); }
                    try { BackupService.CreateDailyBackup(); }
                    catch (Exception ex) { AppLogger.Error("Background daily backup failed.", ex); }
                    try { RotationService.RunIfDue(); }
                    catch (Exception ex) { AppLogger.Error("Missed daily rotation catch-up failed.", ex); }
                });
                AppLogger.Info("Deferred background initialization tasks completed.");
            }
            catch (Exception ex)
            {
                _initializing = false;
                LoadingPanel.Visibility = Visibility.Collapsed;
                RotationToggle.IsEnabled = false;
                AppLogger.Error("Asynchronous application initialization failed.", ex);
                MessageBox.Show("Wallpaper Studio could not finish loading the local wallpaper library. Your files have not been changed.\n\n" + ex.Message,
                    "Wallpaper library unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void StartThumbnailLoading(IEnumerable<WallpaperItem> wallpapers)
        {
            QueueThumbnailItems(wallpapers, true);
        }

        private void QueueThumbnailItems(IEnumerable<WallpaperItem> wallpapers, bool retryPreviouslyQueued)
        {
            if (_thumbnailCancellation.IsCancellationRequested) return;
            int added = 0;
            bool startWorker = false;
            lock (_thumbnailSync)
            {
                foreach (WallpaperItem item in wallpapers ?? Enumerable.Empty<WallpaperItem>())
                {
                    if (item == null || item.Preview != null) continue;
                    string key = ThumbnailKey(item);
                    if (retryPreviouslyQueued) _thumbnailQueuedIds.Remove(key);
                    if (_thumbnailQueuedIds.Add(key))
                    {
                        _thumbnailQueue.Enqueue(item);
                        added++;
                    }
                }
                if (!_thumbnailWorkerRunning && _thumbnailQueue.Count > 0)
                {
                    _thumbnailWorkerRunning = true;
                    startWorker = true;
                }
            }
            if (added > 0) AppLogger.Info("Thumbnail items queued. Added=" + added + "; QueueDepth=" + GetThumbnailQueueDepth() + ".");
            if (startWorker) Task.Run(ProcessThumbnailQueue);
        }

        private void QueueThumbnailRange(int startIndex, int endIndex)
        {
            if (_thumbnailCancellation.IsCancellationRequested) return;
            _thumbnailKeepStart = Math.Max(0, startIndex);
            _thumbnailKeepEnd = Math.Max(_thumbnailKeepStart, endIndex);
            int added = 0;
            bool startWorker = false;
            lock (_thumbnailSync)
            {
                int start = Math.Max(0, startIndex);
                int end = Math.Min(_visibleWallpapers.Count, Math.Max(start, endIndex));
                for (int index = start; index < end; index++)
                {
                    WallpaperItem item = _visibleWallpapers[index];
                    if (item == null || item.Preview != null) continue;
                    if (_thumbnailQueuedIds.Add(ThumbnailKey(item)))
                    {
                        _thumbnailQueue.Enqueue(item);
                        added++;
                    }
                }
                if (!_thumbnailWorkerRunning && _thumbnailQueue.Count > 0)
                {
                    _thumbnailWorkerRunning = true;
                    startWorker = true;
                }
            }
            if (added > 0) AppLogger.Info("Visible thumbnail range queued. StartIndex=" + startIndex + "; EndIndex=" + endIndex + "; Added=" + added + ".");
            if (startWorker) Task.Run(ProcessThumbnailQueue);
        }

        private void ProcessThumbnailQueue()
        {
            int completed = 0;
            int failed = 0;
            CancellationToken token = _thumbnailCancellation.Token;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    WallpaperItem item;
                    lock (_thumbnailSync)
                    {
                        if (_thumbnailQueue.Count == 0) break;
                        item = _thumbnailQueue.Dequeue();
                    }
                    try
                    {
                        _library.EnsureAvailableFile(item);
                        System.Windows.Media.ImageSource preview = ThumbnailCacheService.LoadOrCreate(item.FilePath, item.Sha256);
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (token.IsCancellationRequested) return;
                            int currentIndex = _visibleWallpapers.IndexOf(item);
                            int keepStart = Math.Max(0, _thumbnailKeepStart - 16);
                            int keepEnd = Math.Min(_visibleWallpapers.Count, _thumbnailKeepEnd + 16);
                            if (currentIndex >= keepStart && currentIndex < keepEnd && item.Preview == null)
                                item.Preview = preview;
                        }));
                        completed++;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        AppLogger.Error("Background thumbnail generation failed. Wallpaper=" + item.Name + ".", ex);
                    }
                }
            }
            finally
            {
                bool restartWorker = false;
                lock (_thumbnailSync)
                {
                    _thumbnailWorkerRunning = false;
                    if (!token.IsCancellationRequested && _thumbnailQueue.Count > 0)
                    {
                        _thumbnailWorkerRunning = true;
                        restartWorker = true;
                    }
                }
                AppLogger.Info("Background thumbnail batch finished. Completed=" + completed + "; Failed=" + failed +
                    "; RemainingQueue=" + GetThumbnailQueueDepth() + ".");
                if (restartWorker) Task.Run(ProcessThumbnailQueue);
            }
        }

        private int GetThumbnailQueueDepth()
        {
            lock (_thumbnailSync) return _thumbnailQueue.Count;
        }

        private static string ThumbnailKey(WallpaperItem item)
        {
            return item.Id ?? item.Sha256 ?? item.FilePath ?? item.Name ?? Guid.NewGuid().ToString("N");
        }

        private void WallpaperScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            ScrollViewer viewer = sender as ScrollViewer;
            if (viewer == null || _visibleWallpapers == null || _visibleWallpapers.Count == 0) return;
            double fraction = viewer.ScrollableHeight <= 0 ? 0.0 :
                Math.Max(0.0, Math.Min(1.0, viewer.VerticalOffset / viewer.ScrollableHeight));
            RefreshAdaptiveMemorySnapshot();
            int center = (int)Math.Round(fraction * Math.Max(0, _visibleWallpapers.Count - 1));
            int margin = ResourceMonitorService.RecommendedThumbnailMargin(_latestResourceSnapshot);
            int rangeStart = Math.Max(0, center - margin);
            int rangeEnd = Math.Min(_visibleWallpapers.Count, center + margin * 3);
            QueueThumbnailRange(rangeStart, rangeEnd);
            TrimThumbnailMemory(rangeStart, rangeEnd);
        }

        private void RefreshAdaptiveMemorySnapshot()
        {
            // Even when the optional live monitor panel is disabled, sample memory
            // occasionally while scrolling so thumbnail look-ahead adapts to current
            // available RAM without polling continuously on every scroll event.
            if (DateTime.UtcNow - _lastAdaptiveMemorySampleUtc < TimeSpan.FromSeconds(5)) return;
            _lastAdaptiveMemorySampleUtc = DateTime.UtcNow;
            try { _latestResourceSnapshot = ResourceMonitorService.Capture(); }
            catch (Exception ex) { AppLogger.Warning("Adaptive thumbnail memory sample was unavailable; the last safe sample remains in use. " + ex.Message); }
        }

        private void TrimThumbnailMemory(int rangeStart, int rangeEnd)
        {
            int margin = ResourceMonitorService.RecommendedThumbnailMargin(_latestResourceSnapshot);
            int keepStart = Math.Max(0, rangeStart - margin);
            int keepEnd = Math.Min(_visibleWallpapers.Count, rangeEnd + margin);
            HashSet<string> keep = new HashSet<string>(
                _visibleWallpapers.Skip(keepStart).Take(Math.Max(0, keepEnd - keepStart)).Select(ThumbnailKey),
                StringComparer.OrdinalIgnoreCase);
            int released = 0;
            foreach (WallpaperItem item in _allWallpapers)
            {
                if (item.Preview == null || keep.Contains(ThumbnailKey(item))) continue;
                item.Preview = null;
                lock (_thumbnailSync) _thumbnailQueuedIds.Remove(ThumbnailKey(item));
                released++;
            }
            if (released > 0) AppLogger.Info("Off-screen thumbnail memory released. Count=" + released + "; KeptRange=" + keepStart + "-" + keepEnd + ".");
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.T || Keyboard.Modifiers != ModifierKeys.None) return;
            if (PreviewOverlay.Visibility == Visibility.Visible || EditorOverlay.Visibility == Visibility.Visible ||
                CollectionDialog.Visibility == Visibility.Visible || RenameDialog.Visibility == Visibility.Visible ||
                ScheduleDialog.Visibility == Visibility.Visible) return;

            IInputElement focused = Keyboard.FocusedElement;
            if (focused is TextBoxBase || focused is PasswordBox || focused is ComboBox) return;
            if (SearchBox == null || SearchBox.Visibility != Visibility.Visible || !SearchBox.IsEnabled) return;

            SearchBox.Focus();
            SearchBox.CaretIndex = SearchBox.Text == null ? 0 : SearchBox.Text.Length;
            e.Handled = true;
            AppLogger.Info("Keyboard shortcut used: T focused the wallpaper search field.");
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _toastTimer.Stop();
            _resourceMonitorTimer.Stop();
            _editorRefreshTimer.Stop();
            _thumbnailCancellation.Cancel();
            _thumbnailCancellation.Dispose();
            PreviewImage.Source = null;
            EditorImage.Source = null;
            foreach (WallpaperItem item in _allWallpapers) item.Preview = null;
            AppLogger.Info("Main window is closing. Preview image references released; process shutdown requested.");
        }

        private void ShowOfficial_Click(object sender, RoutedEventArgs e)
        {
            _navigationVersion++;
            LoadingPanel.Visibility = Visibility.Collapsed;
            ClosePreview();
            _scope = "official";
            CollectionTitle.Text = "Official Wallpapers";
            UpdatePageControls();
            UpdateCategories();
            RefreshCards();
            AppLogger.Info("Collection navigation changed. Collection=Official Wallpapers.");
        }

        private async void ShowLibrary_Click(object sender, RoutedEventArgs e)
        {
            int navigationRequest = ++_navigationVersion;
            ClosePreview();
            if (!_personalCollectionLoaded)
            {
                LoadingStatus.Text = "Opening your private wallpaper library";
                LoadingPanel.Visibility = Visibility.Visible;
                MyWallpapersButton.IsEnabled = false;
                AppLogger.Info("Personal library opened for the first time; beginning deferred integrity verification and indexing.");
                try
                {
                    if (_personalLoadTask == null)
                        _personalLoadTask = Task.Run(() => _library.LoadPersonalCollection());
                    IList<WallpaperItem> personal = await _personalLoadTask;
                    foreach (WallpaperItem item in personal)
                    {
                        if (!_allWallpapers.Any(existing => string.Equals(existing.Id, item.Id, StringComparison.OrdinalIgnoreCase)))
                            _allWallpapers.Add(item);
                    }
                    _personalCollectionLoaded = true;
                    AppLogger.Info("Deferred personal library indexing completed. VerifiedPersonalCount=" + personal.Count + ".");
                }
                catch (Exception ex)
                {
                    _personalLoadTask = null;
                    AppLogger.Error("Deferred personal library indexing failed. Existing local files were not modified.", ex);
                    MessageBox.Show("Wallpaper Studio could not load your local wallpaper library. Your files have not been changed.\n\n" + ex.Message,
                        "Library unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                finally
                {
                    LoadingPanel.Visibility = Visibility.Collapsed;
                    MyWallpapersButton.IsEnabled = true;
                }
            }

            if (navigationRequest != _navigationVersion) return;
            _scope = "personal";
            CollectionTitle.Text = "My Wallpapers";
            UpdatePageControls();
            UpdateCategories();
            RefreshCards();
            AppLogger.Info("Collection navigation changed. Collection=My Wallpapers.");
        }

        private void UpdatePageControls()
        {
            bool personal = _scope == "personal";
            ImportButton.Visibility = personal ? Visibility.Visible : Visibility.Collapsed;
            EmptyImportButton.Visibility = personal ? Visibility.Visible : Visibility.Collapsed;
            PersonalCollectionToolbar.Visibility = personal ? Visibility.Visible : Visibility.Collapsed;
            bool light = _settings != null && _settings.Theme == "Light";
            Brush selectedBackground = new SolidColorBrush(light ? Color.FromRgb(224, 232, 244) : Color.FromRgb(39, 53, 74));
            Brush inactiveForeground = new SolidColorBrush(light ? Color.FromRgb(78, 90, 108) : Color.FromRgb(180, 190, 208));
            Brush selectedForeground = light ? new SolidColorBrush(Color.FromRgb(28, 39, 56)) : Brushes.White;
            MyWallpapersButton.Background = personal ? selectedBackground : Brushes.Transparent;
            MyWallpapersButton.Foreground = personal ? selectedForeground : inactiveForeground;
            OfficialWallpapersButton.Background = personal ? Brushes.Transparent : selectedBackground;
            OfficialWallpapersButton.Foreground = personal ? inactiveForeground : selectedForeground;
            SettingsButton.Foreground = light ? new SolidColorBrush(Color.FromRgb(78, 90, 108)) : new SolidColorBrush(Color.FromRgb(180, 190, 208));
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_visibleWallpapers != null) RefreshCards();
        }

        private void CategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateCategoryChips();
            if (_initializing || _visibleWallpapers == null) return;
            RefreshCards();
            AppLogger.Info("Wallpaper category filter changed. Category=" + (CategoryCombo.SelectedItem ?? "All categories") + ".");
        }

        private void CategoryChip_Click(object sender, RoutedEventArgs e)
        {
            Button chip = sender as Button;
            if (chip == null) return;
            string category = chip.Tag as string;
            if (string.IsNullOrWhiteSpace(category)) return;
            if (!string.Equals(CategoryCombo.SelectedItem as string, category, StringComparison.OrdinalIgnoreCase))
                CategoryCombo.SelectedItem = category;
            else
                UpdateCategoryChips();
        }

        private void UpdateCategoryChips()
        {
            if (CategoryChipsPanel == null || CategoryCombo == null) return;
            CategoryChipsPanel.Children.Clear();
            IEnumerable<string> categories = CategoryCombo.ItemsSource as IEnumerable<string>;
            if (categories == null) return;
            List<WallpaperItem> scoped = (_allWallpapers ?? new List<WallpaperItem>())
                .Where(x => _scope == "personal" ? !x.IsBuiltIn : x.IsBuiltIn).ToList();
            string selected = CategoryCombo.SelectedItem as string ?? "All categories";
            foreach (string category in categories)
            {
                int count = string.Equals(category, "All categories", StringComparison.OrdinalIgnoreCase)
                    ? scoped.Count
                    : scoped.Count(x => string.Equals(x.Category, category, StringComparison.OrdinalIgnoreCase));
                Button chip = new Button
                {
                    Tag = category,
                    Content = (category == "All categories" ? "All wallpapers" : category) + "  ·  " + count.ToString(),
                    Style = (Style)FindResource("CategoryChipButton"),
                    MinHeight = 34,
                    MinWidth = 0
                };
                if (string.Equals(category, selected, StringComparison.OrdinalIgnoreCase))
                {
                    chip.Background = new SolidColorBrush(Color.FromRgb(31, 44, 64));
                    chip.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
                    chip.Foreground = Brushes.White;
                }
                chip.Click += CategoryChip_Click;
                CategoryChipsPanel.Children.Add(chip);
            }
        }

        private void FavoriteFilter_Changed(object sender, RoutedEventArgs e)
        {
            if (_initializing || _visibleWallpapers == null) return;
            RefreshCards();
            AppLogger.Info("Favorite-only filter changed. Enabled=" + (FavoriteFilter.IsChecked == true) + ".");
        }

        private void UpdateCategories()
        {
            string selected = CategoryCombo.SelectedItem as string;
            List<string> categories = new List<string> { "All categories" };
            IEnumerable<WallpaperItem> scopedWallpapers = (_allWallpapers ?? new List<WallpaperItem>())
                .Where(x => _scope == "personal" ? !x.IsBuiltIn : x.IsBuiltIn);
            categories.AddRange(CategoryService.GetAvailableCategories(scopedWallpapers.Select(x => x.Category)));
            CategoryCombo.ItemsSource = categories;
            CategoryCombo.SelectedItem = categories.Contains(selected) ? selected : "All categories";
            UpdateCategoryChips();
            UpdateCollectionFilters();
        }

        private void WallpaperCard_Click(object sender, RoutedEventArgs e)
        {
            Button card = sender as Button;
            if (card == null) return;
            SelectWallpaper(card.Tag as WallpaperItem);
        }

        private void CardFavorite_Click(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            if (button == null) return;
            WallpaperItem item = button.Tag as WallpaperItem;
            e.Handled = true;
            ToggleFavorite(item);
        }

        private void SelectWallpaper(WallpaperItem item)
        {
            if (item == null) return;
            try
            {
                _selectedWallpaper = item;
                PreviewImage.Source = item.Preview;
                PreviewScale.ScaleX = 1.0;
                PreviewScale.ScaleY = 1.0;
                PreviewTranslate.X = 0;
                PreviewTranslate.Y = 0;
                PreviewZoomSlider.Value = 1.0;
                Dispatcher.BeginInvoke(new Action(UpdatePreviewFrame), DispatcherPriority.Loaded);
                if (_settings.DynamicAccent || _settings.AmbientInterface) QueueDynamicAccent(item, "preview");
                SelectedName.Text = item.Name;
                PreviewSource.Text = item.SourceLabel;
                RenameButton.Visibility = item.IsBuiltIn ? Visibility.Collapsed : Visibility.Visible;
                RemoveButton.Visibility = item.IsBuiltIn ? Visibility.Collapsed : Visibility.Visible;
                FavoriteButton.Content = item.IsFavorite ? "★ Favorited" : "☆ Favorite";
                ScheduleButton.Content = ScheduledWallpaperService.FindForWallpaper(item.Id) == null ? "Schedule" : "Cancel schedule";
                DetailsCard.Visibility = Visibility.Collapsed;
                DetailsPanel.Visibility = Visibility.Visible;
                DetailsButton.Content = "Details";
                PersonalCollectionPanel.Visibility = item.IsBuiltIn ? Visibility.Collapsed : Visibility.Visible;
                PopulateWallpaperCollectionCombo(item);
                DetailQuality.Text = "Open Details to inspect display fit and image detail.";
                DetailCategory.Text = item.Category;
                DetailResolution.Text = item.ResolutionLabel;
                DetailSize.Text = item.FileSizeLabel;
                DetailChecksum.Text = item.ChecksumLabel;
                RefreshDisplayInfo();

                DpiScale uiScale = VisualTreeHelper.GetDpi(this);
                double scaleX = uiScale.DpiScaleX > 0 ? uiScale.DpiScaleX : 1.0;
                double scaleY = uiScale.DpiScaleY > 0 ? uiScale.DpiScaleY : 1.0;
                PreviewOverlay.Margin = new Thickness(50.0 / scaleX, 50.0 / scaleY, 50.0 / scaleX, 50.0 / scaleY);
                PreviewOverlay.Visibility = Visibility.Visible;
                AppLogger.Info("Large wallpaper preview opened. Name=" + item.Name + "; Category=" + item.Category +
                    "; Official=" + item.IsBuiltIn + "; Resolution=" + item.ResolutionLabel + ".");

                string selectedPath = item.FilePath;
                Task.Run(() =>
                {
                    _library.EnsureAvailableFile(item);
                    return ImageFilePolicy.LoadLargePreview(selectedPath);
                }).ContinueWith(task =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_selectedWallpaper == null || !string.Equals(_selectedWallpaper.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase)) return;
                        if (task.Status == TaskStatus.RanToCompletion)
                        {
                            PreviewImage.Source = task.Result;
                        }
                        else if (task.Exception != null)
                        {
                            AppLogger.Error("High-resolution preview decode failed; the cached thumbnail remains visible.", task.Exception.Flatten());
                        }
                    }));
                });
            }
            catch (Exception ex)
            {
                _selectedWallpaper = null;
                AppLogger.Error("Wallpaper preview could not be opened. Name=" + item.Name + ".", ex);
                MessageBox.Show("This wallpaper could not be previewed. It has not been changed.\n\n" + ex.Message,
                    "Preview unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void QueueDynamicAccent(WallpaperItem item, string reason)
        {
            if ((!_settings.DynamicAccent && !_settings.AmbientInterface) || item == null) return;
            int requestVersion = Interlocked.Increment(ref _accentRequestVersion);
            string itemId = item.Id;
            string path = item.FilePath;
            try
            {
                AppLogger.Info("Dynamic accent request queued. Reason=" + reason + "; Wallpaper=" + item.Name + "; Request=" + requestVersion + ".");
                Color? accent = await Task.Run(() =>
                {
                    _library.EnsureAvailableFile(item);
                    Color sampled;
                    return AccentColorService.TryExtractAccent(path, out sampled) ? (Color?)sampled : null;
                });

                if (!accent.HasValue || (!_settings.DynamicAccent && !_settings.AmbientInterface) || requestVersion != Interlocked.CompareExchange(ref _accentRequestVersion, 0, 0) ||
                    _selectedWallpaper == null || !string.Equals(_selectedWallpaper.Id, itemId, StringComparison.Ordinal))
                    return;

                try
                {
                    if (_settings.DynamicAccent) ThemeService.SetDynamicAccent(accent.Value);
                    if (_settings.AmbientInterface) ThemeService.SetAmbientColor(accent.Value);
                    AppLogger.Info("Wallpaper-derived interface colour applied safely. DynamicAccent=" + _settings.DynamicAccent +
                        "; AmbientInterface=" + _settings.AmbientInterface + "; Wallpaper=" + item.Name + "; Request=" + requestVersion + ".");
                }
                catch (Exception applyError)
                {
                    AppLogger.Error("Applying a sampled dynamic accent failed safely; the default theme accent is being restored.", applyError);
                    try { ThemeService.Apply(_settings.Theme, null, _settings.AmbientInterface); }
                    catch (Exception resetError) { AppLogger.Error("Default accent recovery also failed; existing application colours were left unchanged.", resetError); }
                }
            }
            catch (Exception ex)
            {
                // This method intentionally catches every failure so the optional
                // accent feature can never close or interrupt the main application.
                AppLogger.Warning("Dynamic accent request failed safely. Reason=" + reason + "; Wallpaper=" + item.Name + "; " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private void PopulateMonitorTargets()
        {
            List<MonitorInfo> choices = new List<MonitorInfo>
            {
                new MonitorInfo { IsAllDisplays = true, DisplayName = "All displays" }
            };
            if (_monitors != null) choices.AddRange(_monitors);
            MonitorComboBox.ItemsSource = choices;
            MonitorComboBox.SelectedIndex = 0;
            AppLogger.Info("Wallpaper target selector populated. Selectable targets=" + choices.Count + ".");
        }

        private void MonitorComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (MonitorComboBox == null || _selectedWallpaper == null) return;
            RefreshDisplayInfo();
            UpdatePreviewFrame();
        }

        private void PreviewSurface_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdatePreviewFrame();
        }

        private void UpdatePreviewFrame()
        {
            if (PreviewSurface == null || PreviewMonitorFrame == null || PreviewSurface.ActualWidth < 50 || PreviewSurface.ActualHeight < 50)
                return;

            MonitorInfo target = MonitorComboBox == null ? null : MonitorComboBox.SelectedItem as MonitorInfo;
            if (target == null || target.IsAllDisplays)
                target = _monitors != null && _monitors.Count > 0 ? _monitors[0] : null;
            double aspect = target != null && target.WidthPixels > 0 && target.HeightPixels > 0
                ? target.WidthPixels / (double)target.HeightPixels : 16.0 / 9.0;

            double maxWidth = Math.Max(160, PreviewSurface.ActualWidth - 24);
            double maxHeight = Math.Max(120, PreviewSurface.ActualHeight - 24);
            double width = maxWidth;
            double height = width / aspect;
            if (height > maxHeight)
            {
                height = maxHeight;
                width = height * aspect;
            }
            PreviewMonitorFrame.Width = Math.Max(160, width);
            PreviewMonitorFrame.Height = Math.Max(120, height);
            ClampPreviewPan();
            AppLogger.Info("Advanced preview viewport recalculated for the selected monitor. Aspect=" + aspect.ToString("0.000") +
                "; Viewport=" + PreviewMonitorFrame.Width.ToString("0") + "x" + PreviewMonitorFrame.Height.ToString("0") + ".");
        }

        private void RefreshDisplayInfo()
        {
            MonitorInfo selected = MonitorComboBox == null ? null : MonitorComboBox.SelectedItem as MonitorInfo;
            if (selected == null || selected.IsAllDisplays)
            {
                DisplayInfoLabel.Text = "All displays · preview uses the primary monitor · each display is applied at its own resolution and DPI scale";
                return;
            }
            DisplayInfoLabel.Text = selected.ResolutionLabel + " · " + selected.ScaleLabel + " · " + selected.DisplayName;
        }

        private void ClosePreview_Click(object sender, RoutedEventArgs e) { ClosePreview(); }

        private void ClosePreview()
        {
            Interlocked.Increment(ref _accentRequestVersion);
            PreviewOverlay.Visibility = Visibility.Collapsed;
            RenameDialog.Visibility = Visibility.Collapsed;
            ScheduleDialog.Visibility = Visibility.Collapsed;
            DetailsPanel.Visibility = Visibility.Collapsed;
            _selectedWallpaper = null;
            _previewPanActive = false;
            PreviewImage.Source = null;
            PreviewMonitorFrame.Width = 1000;
            PreviewMonitorFrame.Height = 562;
            PreviewScale.ScaleX = 1.0;
            PreviewScale.ScaleY = 1.0;
            PreviewTranslate.X = 0;
            PreviewTranslate.Y = 0;
            _editorBaseImage = null;
            EditorOverlay.Visibility = Visibility.Collapsed;
            AppLogger.Info("Wallpaper preview closed; the high-resolution image reference was released.");
        }

        private async void Import_Click(object sender, RoutedEventArgs e)
        {
            if (_scope != "personal") return;
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "Import wallpapers",
                Filter = ImageFilePolicy.DialogFilter,
                Multiselect = true,
                CheckFileExists = true,
                CheckPathExists = true,
                RestoreDirectory = true
            };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                ImportButton.IsEnabled = false;
                AppLogger.Info("Local import dialog accepted. SelectedCount=" + dialog.FileNames.Length + ".");
                RecoveryService.BeginOperation("import personal wallpapers");
                IList<string> imported;
                try
                {
                    string[] knownHashes = _allWallpapers.Select(x => x.Sha256).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
                    imported = await Task.Run(() => _library.Import(dialog.FileNames, knownHashes, _settings.ScanImportsWithDefender));
                    IList<WallpaperItem> newItems = await Task.Run(() => _library.LoadPersonalPaths(imported));
                    foreach (WallpaperItem item in newItems)
                        if (!_allWallpapers.Any(x => string.Equals(x.Sha256, item.Sha256, StringComparison.OrdinalIgnoreCase)))
                            _allWallpapers.Add(item);
                    StartThumbnailLoading(newItems);
                }
                finally { RecoveryService.EndOperation("import personal wallpapers"); }

                _allWallpapers.Sort((left, right) =>
                {
                    int group = left.IsBuiltIn == right.IsBuiltIn ? 0 : (left.IsBuiltIn ? -1 : 1);
                    return group != 0 ? group : StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name);
                });
                _scope = "personal";
                CollectionTitle.Text = "My Wallpapers";
                SearchBox.Text = string.Empty;
                UpdatePageControls();
                UpdateCategories();
                RefreshCards();

                if (imported.Count > 0)
                {
                    ShowImportToast(imported.Count);
                    AppLogger.Info("Import UI updated immediately after the local copy and validation completed. Added=" + imported.Count + ".");
                }
                else
                {
                    AppLogger.Warning("The import selection produced no new library items. Items may have been duplicates or failed validation.");
                    MessageBox.Show("No new wallpapers were added. Identical images are only stored once; unsupported, damaged or oversized files are skipped.",
                        "Nothing new to import", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("The local wallpaper import workflow failed.", ex);
                MessageBox.Show("Wallpaper Studio could not complete this import. Existing library items have been preserved.\n\n" + ex.Message,
                    "Import failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { ImportButton.IsEnabled = true; }
        }

        private void ShowImportToast(int count)
        {
            _toastTimer.Stop();
            ToastText.Text = count == 1
                ? "Added 1 wallpaper to your library"
                : "Added " + count.ToString() + " wallpapers to your library";
            ToastPanel.Visibility = Visibility.Visible;
            _toastTimer.Start();
        }

        private void ToastTimer_Tick(object sender, EventArgs e)
        {
            _toastTimer.Stop();
            ToastPanel.Visibility = Visibility.Collapsed;
            AppLogger.Info("Import confirmation toast dismissed after its three-second display interval.");
        }

        private void Favorite_Click(object sender, RoutedEventArgs e)
        {
            ToggleFavorite(_selectedWallpaper);
        }

        private void ToggleFavorite(WallpaperItem item)
        {
            if (item == null) return;
            try
            {
                // WallpaperItem implements INotifyPropertyChanged. Updating IsFavorite
                // refreshes the star glyph in-place, so there is no reason to clear and
                // rebuild the ItemsControl (which can reset the user's scroll position).
                _library.SetFavorite(item, !item.IsFavorite);
                if (_selectedWallpaper != null && string.Equals(_selectedWallpaper.Id, item.Id, StringComparison.OrdinalIgnoreCase))
                    FavoriteButton.Content = item.IsFavorite ? "★ Favorited" : "☆ Favorite";

                if (FavoriteFilter.IsChecked == true && !item.IsFavorite)
                {
                    // The item no longer belongs in the active favorites-only view.
                    // Removing just this row preserves the rest of the visual tree and
                    // avoids jumping to the beginning of the official collection.
                    _visibleWallpapers.Remove(item);
                    CountLabel.Text = _visibleWallpapers.Count.ToString() +
                        (_visibleWallpapers.Count == 1 ? " wallpaper" : " wallpapers");
                    EmptyPanel.Visibility = _visibleWallpapers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                    if (_visibleWallpapers.Count == 0)
                    {
                        EmptyTitle.Text = "No favorites here yet";
                        EmptyDescription.Text = "Mark a wallpaper as a favorite to find it here.";
                    }
                }
                AppLogger.Info("Favorite toggled in-place without rebuilding the gallery or changing its scroll offset. Name=" + item.Name +
                    "; Favorite=" + item.IsFavorite + "; Scope=" + _scope + ".");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Changing wallpaper favorite state failed.", ex);
                MessageBox.Show("The favorite setting could not be saved locally.\n\n" + ex.Message,
                    "Favorite not saved", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Schedule_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedWallpaper == null) return;
            ScheduledWallpaper existing = ScheduledWallpaperService.FindForWallpaper(_selectedWallpaper.Id);
            if (existing != null)
            {
                MessageBoxResult answer = MessageBox.Show(
                    "Cancel the scheduled change for this wallpaper?",
                    "Cancel scheduled wallpaper", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes) return;
                try
                {
                    ScheduledWallpaperService.Cancel(existing.Id);
                    ScheduleButton.Content = "Schedule";
                    ShowToast("Scheduled wallpaper cancelled");
                }
                catch (Exception ex)
                {
                    AppLogger.Error("A scheduled wallpaper could not be cancelled.", ex);
                    MessageBox.Show("The scheduled change could not be cancelled.\n\n" + ex.Message,
                        "Schedule not cancelled", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return;
            }

            DateTime suggested = DateTime.Now.AddMinutes(10);
            ScheduleDatePicker.SelectedDate = suggested.Date;
            ScheduleDatePicker.DisplayDateStart = DateTime.Today;
            ScheduleTimeBox.Text = suggested.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            ScheduleDialog.Visibility = Visibility.Visible;
            ScheduleTimeBox.Focus();
            ScheduleTimeBox.SelectAll();
            AppLogger.Info("One-time local wallpaper schedule dialog opened. Name=" + _selectedWallpaper.Name + ".");
        }

        private void CancelScheduleDialog_Click(object sender, RoutedEventArgs e)
        {
            ScheduleDialog.Visibility = Visibility.Collapsed;
            AppLogger.Info("One-time wallpaper schedule dialog cancelled.");
        }

        private void SaveSchedule_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedWallpaper == null) return;
            try
            {
                if (!ScheduleDatePicker.SelectedDate.HasValue)
                    throw new InvalidOperationException("Choose the day when this wallpaper should be applied.");
                TimeSpan time;
                if (!TimeSpan.TryParseExact((ScheduleTimeBox.Text ?? string.Empty).Trim(), "hh\\:mm",
                    System.Globalization.CultureInfo.InvariantCulture, out time) || time.TotalHours >= 24)
                    throw new InvalidOperationException("Enter a valid local time in 24-hour HH:mm format.");
                DateTime day = ScheduleDatePicker.SelectedDate.Value;
                DateTime scheduled = DateTime.SpecifyKind(new DateTime(day.Year, day.Month, day.Day, time.Hours, time.Minutes, 0), DateTimeKind.Local);
                ScheduledWallpaperService.Schedule(_selectedWallpaper, scheduled);
                ScheduleDialog.Visibility = Visibility.Collapsed;
                ScheduleButton.Content = "Cancel schedule";
                ShowToast("Wallpaper scheduled for " + scheduled.ToString("ddd, d MMM · HH:mm", System.Globalization.CultureInfo.CurrentCulture));
                AppLogger.Info("Wallpaper schedule created from preview. Name=" + _selectedWallpaper.Name + "; RunAt=" + scheduled.ToString("o") + ".");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Creating a one-time wallpaper schedule failed.", ex);
                MessageBox.Show("Wallpaper Studio could not create this schedule. Your current desktop wallpaper has not been changed.\n\n" + ex.Message,
                    "Schedule unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ShowToast(string message)
        {
            _toastTimer.Stop();
            ToastText.Text = message ?? string.Empty;
            ToastPanel.Visibility = Visibility.Visible;
            _toastTimer.Start();
        }

        private void Details_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedWallpaper == null) return;
            bool show = DetailsCard.Visibility != Visibility.Visible;
            DetailsCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            DetailsPanel.Visibility = Visibility.Visible;
            DetailsButton.Content = show ? "Hide details" : "Details";
            if (show)
            {
                WallpaperItem selected = _selectedWallpaper;
                MonitorInfo target = MonitorComboBox.SelectedItem as MonitorInfo;
                int targetWidth = target == null || target.IsAllDisplays ? 1920 : target.WidthPixels;
                int targetHeight = target == null || target.IsAllDisplays ? 1080 : target.HeightPixels;
                DetailQuality.Text = "Inspecting resolution, crop fit and image detail…";
                Task.Run(() => { _library.EnsureAvailableFile(selected); return ImageQualityService.Analyze(selected.FilePath, targetWidth, targetHeight); }).ContinueWith(t =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_selectedWallpaper == null || _selectedWallpaper.Id != selected.Id) return;
                        if (t.Status == TaskStatus.RanToCompletion)
                        {
                            DetailQuality.Text = t.Result.Summary;
                            AppLogger.Info("Wallpaper quality assessment completed. Name=" + selected.Name + "; Result=" + t.Result.Summary + ".");
                        }
                        else if (t.Exception != null)
                        {
                            DetailQuality.Text = "Quality inspection unavailable for this image.";
                            AppLogger.Error("Wallpaper quality assessment failed. Name=" + selected.Name + ".", t.Exception.Flatten());
                        }
                    }));
                });
            }
            AppLogger.Info("Wallpaper detail panel toggled. Visible=" + show + "; Name=" + _selectedWallpaper.Name + ".");
        }

        private async void Apply_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedWallpaper == null || _isApplying) return;
            WallpaperItem item = _selectedWallpaper;
            MonitorInfo selection = MonitorComboBox.SelectedItem as MonitorInfo;
            IList<MonitorInfo> selectedMonitors = selection != null && !selection.IsAllDisplays
                ? (IList<MonitorInfo>)new List<MonitorInfo> { selection }
                : (_monitors ?? MonitorService.GetMonitors());
            if (selectedMonitors.Count == 0)
            {
                MessageBox.Show("Windows did not report any active displays. No wallpaper was changed.",
                    "No displays found", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _isApplying = true;
            ApplyButton.IsEnabled = false;
            RotationToggle.IsEnabled = false;
            ApplyButton.Content = "Applying…";
            AppLogger.Info("Desktop wallpaper apply requested. Name=" + item.Name + "; IsOfficial=" + item.IsBuiltIn +
                "; TargetCount=" + selectedMonitors.Count + "; Target=" + (selection == null ? "All displays" : selection.DisplayName) + ".");
            try
            {
                await Task.Run(() =>
                {
                    bool mutexTaken = false;
                    bool journalOpened = false;
                    using (Mutex wallpaperMutex = new Mutex(false, "Local\\WallpaperStudio_WallpaperChange"))
                    {
                        try
                        {
                            try { mutexTaken = wallpaperMutex.WaitOne(TimeSpan.FromSeconds(45)); }
                            catch (AbandonedMutexException) { mutexTaken = true; AppLogger.Warning("An abandoned desktop-change lock was recovered before applying a wallpaper from the main window."); }
                            if (!mutexTaken) throw new TimeoutException("Another scheduled wallpaper change is still running. Please try applying this wallpaper again in a moment.");
                            RecoveryService.BeginOperation("apply wallpaper " + item.Name);
                            journalOpened = true;

                            List<WallpaperApplyTarget> targets = new List<WallpaperApplyTarget>();
                            foreach (MonitorInfo monitor in selectedMonitors)
                            {
                                DisplayMetrics metrics = DisplayMetricsService.GetForMonitor(monitor);
                                string exactBitmap = _library.GetAppliedBitmapPath(item, metrics);
                                targets.Add(new WallpaperApplyTarget { Monitor = monitor, BitmapPath = exactBitmap });
                            }
                            WindowsWallpaperService.ApplyWithFade(targets, true);

                            // Update rotation state before releasing the same lock used by scheduled changes.
                            if (item.IsBuiltIn) RotationService.RecordManualOfficialWallpaper(item.Id);
                            else if (RotationService.IsEnabled()) RotationService.Disable();
                        }
                        finally
                        {
                            if (journalOpened) RecoveryService.EndOperation("apply wallpaper");
                            if (mutexTaken) wallpaperMutex.ReleaseMutex();
                        }
                    }
                });

                if (!item.IsBuiltIn && RotationService.IsEnabled() == false)
                {
                    _initializing = true;
                    RotationToggle.IsChecked = false;
                    _initializing = false;
                    AppLogger.Info("Daily rotation is disabled after a personal wallpaper was applied, as requested.");
                }

                DisplayInfoLabel.Text = "Applied successfully · " + selectedMonitors.Count +
                    (selectedMonitors.Count == 1 ? " display" : " displays");
                AppLogger.Info("Desktop wallpaper apply workflow succeeded. Name=" + item.Name + "; TargetCount=" + selectedMonitors.Count + ".");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Desktop wallpaper apply workflow failed. The native service attempted to restore previous monitor wallpapers.", ex);
                MessageBox.Show("Windows could not apply this wallpaper. Wallpaper Studio attempted to restore the previous wallpaper on every affected display.\n\n" + ex.Message,
                    "Wallpaper not changed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                ApplyButton.IsEnabled = _monitors != null && _monitors.Count > 0;
                RotationToggle.IsEnabled = true;
                ApplyButton.Content = "Set as desktop wallpaper";
                _isApplying = false;
            }
        }

        private void RotationToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_initializing || RotationToggle == null) return;
            try
            {
                if (RotationToggle.IsChecked == true)
                {
                    int officialCount = _allWallpapers.Count(x => x.IsBuiltIn);
                    if (officialCount == 0) throw new InvalidOperationException("There are no verified official wallpapers available for daily rotation.");
                    RotationService.Enable();
                    AppLogger.Info("Daily rotation toggle switched on by the user. OfficialWallpaperCount=" + officialCount + ".");
                }
                else
                {
                    RotationService.Disable();
                    AppLogger.Info("Daily rotation toggle switched off by the user.");
                }
            }
            catch (Exception ex)
            {
                _initializing = true;
                RotationToggle.IsChecked = false;
                _initializing = false;
                AppLogger.Error("Daily rotation setting could not be changed.", ex);
                MessageBox.Show("Windows could not enable daily rotation. Your existing wallpaper and local library have not been changed.\n\n" + ex.Message,
                    "Daily rotation unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Rename_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedWallpaper == null || _selectedWallpaper.IsBuiltIn) return;
            RenameTextBox.Text = _selectedWallpaper.Name;
            RenameDialog.Visibility = Visibility.Visible;
            RenameTextBox.Focus();
            RenameTextBox.SelectAll();
            AppLogger.Info("Personal wallpaper rename dialog opened. CurrentName=" + _selectedWallpaper.Name + ".");
        }

        private void CancelRename_Click(object sender, RoutedEventArgs e)
        {
            RenameDialog.Visibility = Visibility.Collapsed;
            AppLogger.Info("Personal wallpaper rename dialog cancelled.");
        }

        private void SaveRename_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedWallpaper == null || _selectedWallpaper.IsBuiltIn) return;
            string requestedName = (RenameTextBox.Text ?? string.Empty).Trim();
            if (requestedName.Length == 0)
            {
                MessageBox.Show("Enter a name for this wallpaper.", "Name required", MessageBoxButton.OK, MessageBoxImage.Information);
                RenameTextBox.Focus();
                return;
            }
            try
            {
                WallpaperItem selected = _selectedWallpaper;
                RecoveryService.BeginOperation("rename personal wallpaper " + selected.Name);
                string newPath;
                try { newPath = _library.RenamePersonalWallpaper(selected, requestedName); }
                finally { RecoveryService.EndOperation("rename personal wallpaper"); }
                selected.FilePath = newPath;
                selected.Name = System.IO.Path.GetFileNameWithoutExtension(newPath);
                selected.Id = "personal:" + selected.Sha256;
                selected.Preview = null;
                StartThumbnailLoading(new[] { selected });
                SelectedName.Text = selected.Name;
                DetailCategory.Text = selected.Category;
                RenameDialog.Visibility = Visibility.Collapsed;
                UpdateCategories();
                _allWallpapers.Sort((left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name));
                RefreshCards();
                AppLogger.Info("Personal wallpaper display name updated. Its existing user category/collection was preserved. NewName=" + selected.Name + "; Category=" + selected.Category + ".");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Renaming a personal wallpaper failed. The original item was preserved where possible.", ex);
                MessageBox.Show("The wallpaper name could not be changed. The original item has been kept.\n\n" + ex.Message,
                    "Rename failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedWallpaper == null || _selectedWallpaper.IsBuiltIn) return;
            MessageBoxResult answer = MessageBox.Show(
                "Remove this wallpaper from My Wallpapers? A local backup is created before the file is removed. The desktop wallpaper currently in use will not be changed.",
                "Remove wallpaper", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            try
            {
                WallpaperItem removed = _selectedWallpaper;
                ScheduledWallpaper pendingSchedule = ScheduledWallpaperService.FindForWallpaper(removed.Id);
                if (pendingSchedule != null)
                {
                    ScheduledWallpaperService.Cancel(pendingSchedule.Id);
                    AppLogger.Info("A pending one-time schedule was cancelled because its personal wallpaper was removed. ScheduleId=" + pendingSchedule.Id + "; Name=" + removed.Name + ".");
                }
                RecoveryService.BeginOperation("remove personal wallpaper " + removed.Name);
                try { _library.RemovePersonalWallpaper(removed); }
                finally { RecoveryService.EndOperation("remove personal wallpaper"); }
                _allWallpapers.Remove(removed);
                ClosePreview();
                UpdateCategories();
                RefreshCards();
                AppLogger.Info("Personal wallpaper removed from the visible collection. Name=" + removed.Name + ".");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Removing a personal wallpaper failed.", ex);
                MessageBox.Show("The wallpaper could not be removed.\n\n" + ex.Message,
                    "Remove failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }


        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ResourceSnapshot snapshot = null;
                try { snapshot = ResourceMonitorService.Capture(); _latestResourceSnapshot = snapshot; }
                catch (Exception ex) { AppLogger.Warning("Resource snapshot unavailable while opening settings. " + ex.Message); }
                SettingsWindow dialog = new SettingsWindow(_settings, snapshot == null ? null : snapshot.Summary);
                dialog.Owner = this;
                _settingsWindow = dialog;
                bool? saved = dialog.ShowDialog();
                _settingsWindow = null;
                if (saved != true || dialog.Result == null) return;

                AppSettingsService.Save(dialog.Result);
                _settings = dialog.Result;
                ThemeService.Apply(_settings.Theme, null, _settings.AmbientInterface);
                UpdatePageControls();
                UpdateCategoryChips();
                if ((_settings.DynamicAccent || _settings.AmbientInterface) && _selectedWallpaper != null)
                    QueueDynamicAccent(_selectedWallpaper, "settings saved");
                if (_settings.ResourceMonitoring) _resourceMonitorTimer.Start();
                else _resourceMonitorTimer.Stop();
                ApplyGalleryLayout();
                AppLogger.Info("Settings applied and saved. Theme=" + _settings.Theme + "; DynamicAccent=" + _settings.DynamicAccent +
                    "; AmbientInterface=" + _settings.AmbientInterface + "; GalleryLayout=" + _settings.GalleryLayout + "; DefenderScan=" + _settings.ScanImportsWithDefender +
                    "; ResourceMonitoring=" + _settings.ResourceMonitoring + ".");
                ShowToast("Settings saved on this PC");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Settings window could not be opened or saved.", ex);
                MessageBox.Show("Settings could not be saved. Previous settings have been retained.\n\n" + ex.Message,
                    "Settings unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ResourceMonitorTimer_Tick(object sender, EventArgs e)
        {
            if (!_settings.ResourceMonitoring) return;
            try
            {
                _latestResourceSnapshot = ResourceMonitorService.Capture();
                if (_settingsWindow != null) _settingsWindow.UpdateResourceStatus(_latestResourceSnapshot.Summary);
                if ((_latestResourceSnapshot.MemoryUsedPercent >= 90 || _latestResourceSnapshot.ProcessWorkingSetBytes >= 900L * 1024L * 1024L) &&
                    DateTime.UtcNow - _lastResourceWarningUtc > TimeSpan.FromMinutes(2))
                {
                    _lastResourceWarningUtc = DateTime.UtcNow;
                    AppLogger.Warning("Elevated resource usage detected. " + _latestResourceSnapshot.Summary +
                        "; Thumbnail queue=" + GetThumbnailQueueDepth() + ". Adaptive thumbnail retention has been reduced where possible.");
                    TrimThumbnailMemory(_thumbnailKeepStart, _thumbnailKeepEnd);
                }
            }
            catch (Exception ex) { AppLogger.Warning("Local resource monitoring sample failed. " + ex.Message); }
        }

        private void UpdateCollectionFilters()
        {
            if (CollectionFilterCombo == null) return;
            string selected = CollectionFilterCombo.SelectedItem as string;
            List<string> entries = new List<string> { "All collections", "Unassigned" };
            entries.AddRange(CustomCollectionService.GetCollections());
            CollectionFilterCombo.ItemsSource = entries;
            CollectionFilterCombo.SelectedItem = entries.Contains(selected) ? selected : "All collections";
        }

        private void PopulateWallpaperCollectionCombo(WallpaperItem item)
        {
            if (WallpaperCollectionCombo == null) return;
            List<string> entries = new List<string> { "Unassigned" };
            entries.AddRange(CustomCollectionService.GetCollections());
            WallpaperCollectionCombo.ItemsSource = entries;
            string selected = item == null ? "Unassigned" : item.CollectionName;
            WallpaperCollectionCombo.SelectedItem = !string.IsNullOrWhiteSpace(selected) && entries.Contains(selected)
                ? selected : "Unassigned";
        }

        private void CollectionFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_initializing || _scope != "personal" || _visibleWallpapers == null) return;
            RefreshCards();
            AppLogger.Info("Personal collection filter changed. Collection=" + (CollectionFilterCombo.SelectedItem ?? "All collections") + ".");
        }

        private void CreateCollection_Click(object sender, RoutedEventArgs e)
        {
            CollectionNameBox.Text = string.Empty;
            CollectionDialog.Visibility = Visibility.Visible;
            CollectionNameBox.Focus();
            AppLogger.Info("Personal collection creation dialog opened.");
        }

        private void CancelCollection_Click(object sender, RoutedEventArgs e)
        {
            CollectionDialog.Visibility = Visibility.Collapsed;
            AppLogger.Info("Personal collection creation cancelled.");
        }

        private void SaveCollection_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string name = (CollectionNameBox.Text ?? string.Empty).Trim();
                CustomCollectionService.Create(name);
                CollectionDialog.Visibility = Visibility.Collapsed;
                UpdateCollectionFilters();
                if (_selectedWallpaper != null && !_selectedWallpaper.IsBuiltIn) PopulateWallpaperCollectionCombo(_selectedWallpaper);
                ShowToast("Collection created");
            }
            catch (Exception ex)
            {
                AppLogger.Warning("Personal collection could not be created. " + ex.Message);
                MessageBox.Show(ex.Message, "Collection not created", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void SaveWallpaperCollection_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedWallpaper == null || _selectedWallpaper.IsBuiltIn) return;
            try
            {
                string selected = WallpaperCollectionCombo.SelectedItem as string ?? "Unassigned";
                CustomCollectionService.Assign(_selectedWallpaper.Sha256, selected);
                _selectedWallpaper.CollectionName = selected == "Unassigned" ? string.Empty : selected;
                string assignedCollection = _selectedWallpaper.CollectionName;
                double offset = WallpaperScrollViewer.VerticalOffset;
                RefreshCards(false);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    WallpaperScrollViewer.ScrollToVerticalOffset(Math.Min(offset, WallpaperScrollViewer.ScrollableHeight));
                }), DispatcherPriority.Loaded);
                ShowToast(string.IsNullOrWhiteSpace(assignedCollection) ? "Removed from collection" : "Added to " + assignedCollection);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Personal wallpaper collection assignment failed.", ex);
                MessageBox.Show("The collection assignment could not be saved locally.\n\n" + ex.Message,
                    "Collection not saved", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ApplyGalleryLayout()
        {
            if (Cards == null || _settings == null) return;
            double cardWidth = _settings.GalleryLayout == "Compact" ? 216 : (_settings.GalleryLayout == "Spacious" ? 278 : 246);
            double imageHeight = _settings.GalleryLayout == "Compact" ? 118 : (_settings.GalleryLayout == "Spacious" ? 164 : 142);
            Cards.UpdateLayout();
            for (int i = 0; i < Cards.Items.Count; i++)
            {
                ContentPresenter presenter = Cards.ItemContainerGenerator.ContainerFromIndex(i) as ContentPresenter;
                if (presenter == null) continue;
                Grid cardRoot = FindNamedElement<Grid>(presenter, "CardRoot");
                Border imageBorder = FindNamedElement<Border>(presenter, "CardImageBorder");
                if (cardRoot != null) cardRoot.Width = cardWidth;
                if (imageBorder != null) imageBorder.Height = imageHeight;
            }
        }

        private static T FindNamedElement<T>(DependencyObject root, string name) where T : FrameworkElement
        {
            if (root == null) return null;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                T element = child as T;
                if (element != null && element.Name == name) return element;
                T nested = FindNamedElement<T>(child, name);
                if (nested != null) return nested;
            }
            return null;
        }

        private void PreviewZoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (PreviewScale == null) return;
            double zoom = Math.Max(1.0, Math.Min(2.8, e.NewValue));
            PreviewScale.ScaleX = zoom;
            PreviewScale.ScaleY = zoom;
            ClampPreviewPan();
            if (PreviewImage != null) PreviewImage.Cursor = zoom > 1.02 ? System.Windows.Input.Cursors.SizeAll : System.Windows.Input.Cursors.Arrow;
        }

        private void ClampPreviewPan()
        {
            if (PreviewMonitorFrame == null || PreviewScale == null || PreviewTranslate == null) return;
            double zoom = Math.Max(1.0, PreviewScale.ScaleX);
            double width = Math.Max(PreviewMonitorFrame.ActualWidth, PreviewMonitorFrame.Width);
            double height = Math.Max(PreviewMonitorFrame.ActualHeight, PreviewMonitorFrame.Height);
            double maxX = Math.Max(0.0, width * (zoom - 1.0) / 2.0);
            double maxY = Math.Max(0.0, height * (zoom - 1.0) / 2.0);
            PreviewTranslate.X = Math.Max(-maxX, Math.Min(maxX, PreviewTranslate.X));
            PreviewTranslate.Y = Math.Max(-maxY, Math.Min(maxY, PreviewTranslate.Y));
        }

        private void ResetPreviewView_Click(object sender, RoutedEventArgs e)
        {
            PreviewZoomSlider.Value = 1.0;
            PreviewTranslate.X = 0;
            PreviewTranslate.Y = 0;
            ClampPreviewPan();
        }

        private void PreviewImage_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (PreviewZoomSlider.Value <= 1.01) return;
            _previewPanActive = true;
            _previewPanStart = e.GetPosition(PreviewOverlay);
            _previewTranslateStartX = PreviewTranslate.X;
            _previewTranslateStartY = PreviewTranslate.Y;
            PreviewImage.CaptureMouse();
            e.Handled = true;
        }

        private void PreviewImage_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (!_previewPanActive) return;
            Point current = e.GetPosition(PreviewOverlay);
            PreviewTranslate.X = _previewTranslateStartX + current.X - _previewPanStart.X;
            PreviewTranslate.Y = _previewTranslateStartY + current.Y - _previewPanStart.Y;
            ClampPreviewPan();
        }

        private void PreviewImage_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (!_previewPanActive) return;
            _previewPanActive = false;
            PreviewImage.ReleaseMouseCapture();
        }

        private void EditWallpaper_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedWallpaper == null) return;
            WallpaperItem item = _selectedWallpaper;
            EditorOverlay.Visibility = Visibility.Visible;
            BrightnessSlider.Value = 0;
            ContrastSlider.Value = 0;
            SaturationSlider.Value = 0;
            EditorImage.Source = PreviewImage.Source;
            int revision = ++_editorRevision;
            string path = item.FilePath;
            Task.Run(() =>
            {
                _library.EnsureAvailableFile(item);
                return ImageFilePolicy.LoadLargePreview(path) as BitmapSource;
            }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (revision != _editorRevision || EditorOverlay.Visibility != Visibility.Visible) return;
                if (t.Status == TaskStatus.RanToCompletion)
                {
                    _editorBaseImage = t.Result;
                    QueueEditorPreview();
                }
                else if (t.Exception != null)
                {
                    AppLogger.Error("Image editor source image could not be decoded.", t.Exception.Flatten());
                    EditorOverlay.Visibility = Visibility.Collapsed;
                }
            })));
            AppLogger.Info("Non-destructive wallpaper editor opened. Name=" + item.Name + ".");
        }

        private void CloseEditor_Click(object sender, RoutedEventArgs e)
        {
            _editorRevision++;
            _editorRefreshTimer.Stop();
            EditorOverlay.Visibility = Visibility.Collapsed;
            EditorImage.Source = null;
            _editorBaseImage = null;
        }

        private void EditorSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded || _editorBaseImage == null || EditorOverlay.Visibility != Visibility.Visible) return;
            _editorRefreshTimer.Stop();
            _editorRefreshTimer.Start();
        }

        private void QueueEditorPreview()
        {
            _editorRefreshTimer.Stop();
            _editorRefreshTimer.Start();
        }

        private void EditorRefreshTimer_Tick(object sender, EventArgs e)
        {
            _editorRefreshTimer.Stop();
            if (_editorBaseImage == null || EditorOverlay.Visibility != Visibility.Visible) return;
            int revision = ++_editorRevision;
            BitmapSource baseImage = _editorBaseImage;
            double brightness = BrightnessSlider.Value;
            double contrast = ContrastSlider.Value;
            double saturation = SaturationSlider.Value;
            Task.Run(() => ImageAdjustmentService.Adjust(baseImage, brightness, contrast, saturation)).ContinueWith(t =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (revision != _editorRevision || EditorOverlay.Visibility != Visibility.Visible) return;
                    if (t.Status == TaskStatus.RanToCompletion) EditorImage.Source = t.Result;
                    else if (t.Exception != null) AppLogger.Error("Non-destructive image adjustment preview failed.", t.Exception.Flatten());
                }));
            });
        }

        private void ResetEditor_Click(object sender, RoutedEventArgs e)
        {
            BrightnessSlider.Value = 0;
            ContrastSlider.Value = 0;
            SaturationSlider.Value = 0;
            QueueEditorPreview();
        }

        private async void SaveEditedCopy_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedWallpaper == null || _editorBaseImage == null) return;
            try
            {
                WallpaperItem source = _selectedWallpaper;
                BitmapSource baseImage = _editorBaseImage;
                if (baseImage == null) throw new InvalidOperationException("The editor image is not ready yet. Please try again in a moment.");
                double brightness = BrightnessSlider.Value;
                double contrast = ContrastSlider.Value;
                double saturation = SaturationSlider.Value;
                int originalWidth, originalHeight;
                ImageFilePolicy.ReadDimensions(source.FilePath, out originalWidth, out originalHeight);
                long pixelCount = checked((long)originalWidth * originalHeight);
                ResourceSnapshot memory = ResourceMonitorService.Capture();
                // The adjustment path temporarily holds a decoded source, a converted
                // pixel buffer and an output bitmap. Refuse a full-resolution edit if
                // the PC cannot safely accommodate the estimated working set.
                long estimatedWorkingBytes = checked(pixelCount * 20L);
                long safetyReserve = 512L * 1024L * 1024L;
                if (memory.AvailablePhysicalBytes < estimatedWorkingBytes + safetyReserve)
                    throw new InvalidOperationException("There is not enough currently available memory to process this image at full resolution safely. The original is unchanged. Close other applications or try a smaller image, then try again.");

                SaveEditedCopyButton.Content = "Processing original resolution…";
                BitmapSource fullResolution = await Task.Run(() =>
                {
                    _library.EnsureAvailableFile(source);
                    string actual = ImageFilePolicy.ComputeSha256(source.FilePath);
                    if (!string.Equals(actual, source.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The original wallpaper failed its integrity check and cannot be edited.");
                    return ImageFilePolicy.LoadFullResolution(source.FilePath);
                });
                BitmapSource adjusted = await Task.Run(() => ImageAdjustmentService.Adjust(fullResolution, brightness, contrast, saturation));
                string safeName = string.Join(" ", (source.Name + " Edited").Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
                string temp = Path.Combine(AppPaths.ImportTemp, safeName + " " + Guid.NewGuid().ToString("N") + ".png");
                SaveEditedCopyButton.IsEnabled = false;
                await Task.Run(() => ImageAdjustmentService.SavePng(adjusted, temp));
                RecoveryService.BeginOperation("save edited wallpaper copy");
                IList<string> imported;
                try
                {
                    string[] knownHashes = _allWallpapers.Select(x => x.Sha256).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
                    imported = await Task.Run(() => _library.Import(new[] { temp }, knownHashes, _settings.ScanImportsWithDefender));
                    IList<WallpaperItem> newItems = await Task.Run(() => _library.LoadPersonalPaths(imported));
                    foreach (WallpaperItem item in newItems) _allWallpapers.Add(item);
                    StartThumbnailLoading(newItems);
                }
                finally { RecoveryService.EndOperation("save edited wallpaper copy"); try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
                if (imported.Count == 0) throw new InvalidOperationException("The edited image was not added. It may be identical to an image already in My Wallpapers.");
                CloseEditor_Click(null, null);
                _scope = "personal";
                CollectionTitle.Text = "My Wallpapers";
                SearchBox.Text = string.Empty;
                UpdatePageControls();
                UpdateCategories();
                RefreshCards();
                ShowImportToast(imported.Count);
                AppLogger.Info("Edited image was saved as a new personal wallpaper; the source image was not overwritten. Source=" + source.Name + "; Created=" + imported.Count + ".");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Saving an edited wallpaper copy failed. The source wallpaper was not overwritten.", ex);
                MessageBox.Show("Wallpaper Studio could not save this edited copy. Your original wallpaper remains unchanged.\n\n" + ex.Message,
                    "Edited copy not saved", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SaveEditedCopyButton.IsEnabled = true;
                SaveEditedCopyButton.Content = "Save as new wallpaper";
            }
        }

        private void RefreshCards(bool scrollToTop = true)
        {
            double previousOffset = WallpaperScrollViewer == null ? 0 : WallpaperScrollViewer.VerticalOffset;
            string search = SearchBox == null ? string.Empty : SearchBox.Text.Trim();
            string category = CategoryCombo == null ? "All categories" : CategoryCombo.SelectedItem as string;
            string collection = CollectionFilterCombo == null ? "All collections" : CollectionFilterCombo.SelectedItem as string;
            IEnumerable<WallpaperItem> query = _allWallpapers;
            if (_scope == "official") query = query.Where(x => x.IsBuiltIn);
            else query = query.Where(x => !x.IsBuiltIn);
            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(x => x.Name.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                    x.Category.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0);
            if (!string.IsNullOrWhiteSpace(category) && category != "All categories")
                query = query.Where(x => string.Equals(x.Category, category, StringComparison.OrdinalIgnoreCase));
            if (_scope == "personal" && !string.IsNullOrWhiteSpace(collection) && collection != "All collections")
                query = query.Where(x => string.Equals(x.CollectionName ?? string.Empty, collection == "Unassigned" ? string.Empty : collection, StringComparison.OrdinalIgnoreCase));
            if (FavoriteFilter != null && FavoriteFilter.IsChecked == true)
                query = query.Where(x => x.IsFavorite);

            List<WallpaperItem> matches = query.ToList();
            _visibleWallpapers.Clear();
            foreach (WallpaperItem item in matches) _visibleWallpapers.Add(item);
            if (scrollToTop)
            {
                if (WallpaperScrollViewer != null) WallpaperScrollViewer.ScrollToTop();
                QueueThumbnailRange(0, Math.Min(matches.Count, 48));
                TrimThumbnailMemory(0, Math.Min(matches.Count, 48));
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (WallpaperScrollViewer != null)
                    {
                        WallpaperScrollViewer.ScrollToVerticalOffset(Math.Min(previousOffset, WallpaperScrollViewer.ScrollableHeight));
                        WallpaperScrollViewer.UpdateLayout();
                    }
                }), DispatcherPriority.Loaded);
                int start = Math.Max(0, _thumbnailKeepStart);
                int end = Math.Min(matches.Count, Math.Max(48, _thumbnailKeepEnd));
                QueueThumbnailRange(start, end);
                TrimThumbnailMemory(start, end);
            }
            ApplyGalleryLayout();
            CountLabel.Text = matches.Count.ToString() + (matches.Count == 1 ? " wallpaper" : " wallpapers");
            EmptyPanel.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (matches.Count == 0)
            {
                if (FavoriteFilter.IsChecked == true)
                {
                    EmptyTitle.Text = "No favorites here yet";
                    EmptyDescription.Text = "Mark a wallpaper as a favorite from its preview to find it here.";
                }
                else if (category != null && category != "All categories")
                {
                    EmptyTitle.Text = "No wallpapers in this category";
                    EmptyDescription.Text = "Try another category or clear your search.";
                }
                else if (_scope == "personal" && collection != null && collection != "All collections")
                {
                    EmptyTitle.Text = "This collection is empty";
                    EmptyDescription.Text = "Add one of your wallpapers to this collection from its preview.";
                }
                else if (_scope == "official")
                {
                    EmptyTitle.Text = "Official Wallpapers are on their way";
                    EmptyDescription.Text = "The official designs included with this version are read-only and stored locally on this PC.";
                }
                else
                {
                    EmptyTitle.Text = "Your wallpapers start here";
                    EmptyDescription.Text = "Import pictures from your computer. They are copied into your private local collection.";
                }
            }
            if (_selectedWallpaper != null && !matches.Any(x => x.Id == _selectedWallpaper.Id)) ClosePreview();
        }
    }
}
