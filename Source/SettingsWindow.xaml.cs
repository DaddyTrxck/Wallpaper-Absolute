using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using WallpaperStudio.Services;

namespace WallpaperStudio
{
    public partial class SettingsWindow : Window
    {
        private readonly AppSettingsState _initial;
        public AppSettingsState Result { get; private set; }

        public SettingsWindow(AppSettingsState state, string resourceSummary)
        {
            InitializeComponent();
            _initial = state ?? new AppSettingsState();
            ThemeCombo.ItemsSource = new[] { "Dark", "Light" };
            GalleryLayoutCombo.ItemsSource = new[] { "Compact", "Comfortable", "Spacious" };
            ThemeCombo.SelectedItem = _initial.Theme;
            GalleryLayoutCombo.SelectedItem = _initial.GalleryLayout;
            DynamicAccentToggle.IsChecked = _initial.DynamicAccent;
            AmbientInterfaceToggle.IsChecked = _initial.AmbientInterface;
            DefenderToggle.IsChecked = _initial.ScanImportsWithDefender;
            ResourceMonitoringToggle.IsChecked = _initial.ResourceMonitoring;
            ResourceStatusText.Text = string.IsNullOrWhiteSpace(resourceSummary) ? "Local resource information is not currently available." : resourceSummary;
            RefreshReports();
        }

        public void UpdateResourceStatus(string summary)
        {
            ResourceStatusText.Text = string.IsNullOrWhiteSpace(summary) ? "Local resource information is not currently available." : summary;
        }

        private void RefreshReports_Click(object sender, RoutedEventArgs e) { RefreshReports(); }

        private void RefreshReports()
        {
            try
            {
                StorageUsageReport storage = StorageManagerService.Capture();
                StorageTotalText.Text = storage.TotalText;
                StorageLibraryText.Text = storage.LibraryText;
                StorageCacheText.Text = storage.CacheText;
                StorageBackupsText.Text = storage.BackupText;
                StorageLogsText.Text = storage.LogsText;
                StoragePathText.Text = AppPaths.Root;

                ResourceSnapshot resources = null;
                try { resources = ResourceMonitorService.Capture(); }
                catch (Exception ex) { AppLogger.Warning("Diagnostics resource sampling failed. " + ex.Message); }
                DiagnosticsReport diagnostics = DiagnosticsService.Capture(resources);
                DiagnosticsHealthText.Text = diagnostics.Health;
                DiagnosticsSummaryText.Text = diagnostics.Summary;
                LatestLogNameText.Text = diagnostics.LatestLogName;
                RecentLogsText.Text = diagnostics.RecentLogText;
                RecentLogsText.ScrollToEnd();
                AppLogger.Info("Settings diagnostics report refreshed locally. Health=" + diagnostics.Health + "; Errors=" + diagnostics.ErrorCount + "; Warnings=" + diagnostics.WarningCount + ".");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Settings storage and diagnostics reports could not be refreshed.", ex);
                DiagnosticsHealthText.Text = "Report unavailable";
                DiagnosticsSummaryText.Text = ex.Message;
            }
        }

        private void OpenLogsFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                AppPaths.EnsureCreated();
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppPaths.Logs + "\"") { UseShellExecute = true });
                AppLogger.Info("User opened the local application log folder from Settings.");
            }
            catch (Exception ex)
            {
                AppLogger.Error("The local log folder could not be opened from Settings.", ex);
                MessageBox.Show("The log folder could not be opened. Its location is:\n\n" + AppPaths.Logs, "Log folder unavailable", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) { DialogResult = false; }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            Result = new AppSettingsState
            {
                Theme = ThemeCombo.SelectedItem as string ?? "Dark",
                GalleryLayout = GalleryLayoutCombo.SelectedItem as string ?? "Comfortable",
                DynamicAccent = DynamicAccentToggle.IsChecked == true,
                AmbientInterface = AmbientInterfaceToggle.IsChecked == true,
                ScanImportsWithDefender = DefenderToggle.IsChecked == true,
                ResourceMonitoring = ResourceMonitoringToggle.IsChecked == true
            };
            DialogResult = true;
        }
    }
}
