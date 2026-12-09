using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using AnotherViewer.Core;

namespace AnotherViewer.App
{
    /// <summary>
    /// Interaction logic for SettingsDialog.xaml
    /// </summary>
    public partial class SettingsDialog : Window
    {
        private readonly Settings _originalSettings;

        public SettingsDialog()
        {
            InitializeComponent();
            _originalSettings = new Settings
            {
                TsmAppDataPath = SettingsManager.CurrentSettings.TsmAppDataPath,
                ItemNamesCsvPath = SettingsManager.CurrentSettings.ItemNamesCsvPath,
                ItemMetaCsvPath = SettingsManager.CurrentSettings.ItemMetaCsvPath,
                ToastsEnabled = SettingsManager.CurrentSettings.ToastsEnabled,
                Theme = SettingsManager.CurrentSettings.Theme
            };
            ThemeManager.Attach(this);
            DataContext = SettingsManager.CurrentSettings;
        }

        private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // preview straight away; Cancel puts the old theme back
            if (IsLoaded && ThemeComboBox.SelectedValue is string tag)
                ThemeManager.Apply(ThemeChoices.Parse(tag));
        }

        private void BrowseTsmPath_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "TSM AppData files (*.lua)|*.lua|All files (*.*)|*.*",
                Multiselect = false
            };

            if (openFileDialog.ShowDialog() == true)
            {
                TsmPathTextBox.Text = openFileDialog.FileName;
            }
        }

        private void BrowseItemNamesPath_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                Multiselect = false
            };

            if (openFileDialog.ShowDialog() == true)
            {
                ItemNamesPathTextBox.Text = openFileDialog.FileName;
            }
        }

        private async void DownloadNames_Click(object sender, RoutedEventArgs e)
        {
            var build = ItemNamesDownloader.ResolveBuildVersion(
                string.IsNullOrWhiteSpace(TsmPathTextBox.Text) ? SettingsManager.CurrentSettings.TsmAppDataPath : TsmPathTextBox.Text);
            var destination = ItemNamesDownloader.DefaultDestination;

            // Network access only ever happens on an explicit yes
            var buildLine = build != null
                ? $"Your game build ({build}) will be requested so the names match your client."
                : "Your game build could not be detected; the newest published table will be used.";
            var confirm = MessageBox.Show(this,
                "This downloads the item tables (ItemSparse and Item) from wago.tools and saves the item names and item data (quality, class, vendor price) to:\n\n" +
                destination + "\n" + ItemNamesDownloader.DefaultMetaDestination + "\n\n" +
                buildLine + "\n\nNothing else is sent. Continue?",
                "Download item names", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
                return;

            DownloadNamesButton.IsEnabled = false;
            DownloadStatusTextBlock.Foreground = System.Windows.Media.Brushes.Gray;
            DownloadStatusTextBlock.Text = "Downloading...";
            try
            {
                var progress = new Progress<long>(b => DownloadStatusTextBlock.Text = $"Downloading... {b / 1024 / 1024.0:F1} MB");
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                var result = await new ItemNamesDownloader().DownloadAsync(build, destination, progress, cts.Token);

                ItemNamesPathTextBox.Text = result.Path;
                SettingsManager.CurrentSettings.ItemNamesCsvPath = result.Path;   // don't wait for focus loss
                if (result.MetaCount > 0 && result.MetaPath != null)
                    SettingsManager.CurrentSettings.ItemMetaCsvPath = result.MetaPath;
                DownloadStatusTextBlock.Text = $"Saved {result.NameCount:N0} item names" +
                    (result.MetaCount > 0 ? $" and {result.MetaCount:N0} item records" : " (item data was not available)") +
                    (result.BuildVersion != null ? $" (build {result.BuildVersion})" : "") + ". Click OK to apply.";
            }
            catch (OperationCanceledException)
            {
                DownloadStatusTextBlock.Foreground = System.Windows.Media.Brushes.Firebrick;
                DownloadStatusTextBlock.Text = "Download timed out.";
            }
            catch (Exception ex)
            {
                DownloadStatusTextBlock.Foreground = System.Windows.Media.Brushes.Firebrick;
                DownloadStatusTextBlock.Text = ex is System.Net.Http.HttpRequestException
                    ? $"Download failed: {ex.Message} Check your internet connection or download the CSV manually."
                    : $"Download failed: {ex.Message}";
            }
            finally
            {
                DownloadNamesButton.IsEnabled = true;
            }
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            // Save settings
            SettingsManager.SaveSettings();
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            // Revert to original settings
            SettingsManager.CurrentSettings.TsmAppDataPath = _originalSettings.TsmAppDataPath;
            SettingsManager.CurrentSettings.ItemNamesCsvPath = _originalSettings.ItemNamesCsvPath;
            SettingsManager.CurrentSettings.ItemMetaCsvPath = _originalSettings.ItemMetaCsvPath;
            SettingsManager.CurrentSettings.ToastsEnabled = _originalSettings.ToastsEnabled;
            SettingsManager.CurrentSettings.Theme = _originalSettings.Theme;
            ThemeManager.Apply(ThemeChoices.Parse(_originalSettings.Theme));   // undo the live preview
            DialogResult = false;
            Close();
        }
    }
}