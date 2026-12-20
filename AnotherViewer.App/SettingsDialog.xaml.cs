using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using AnotherViewer.Core;
using AnotherViewer.Core.Crafting;

namespace AnotherViewer.App
{
    /// <summary>
    /// Interaction logic for SettingsDialog.xaml
    /// </summary>
    public partial class SettingsDialog : Window
    {
        private readonly Settings _originalSettings;

        private readonly SettingsManager _settings;

        public SettingsDialog(SettingsManager settings)
        {
            _settings = settings;
            InitializeComponent();
            Closed += (_, _) => _closing.Cancel();
            _originalSettings = new Settings
            {
                TsmAppDataPath = _settings.Current.TsmAppDataPath,
                TsmSavedVariablesPath = _settings.Current.TsmSavedVariablesPath,
                ItemNamesCsvPath = _settings.Current.ItemNamesCsvPath,
                ItemMetaCsvPath = _settings.Current.ItemMetaCsvPath,
                RecipesCsvPath = _settings.Current.RecipesCsvPath,
                ToastsEnabled = _settings.Current.ToastsEnabled,
                CheckForUpdates = _settings.Current.CheckForUpdates,
                AutoInstallUpdates = _settings.Current.AutoInstallUpdates,
                KeepFullHistory = _settings.Current.KeepFullHistory,
                Theme = _settings.Current.Theme
            };
            ThemeManager.Attach(this);
            DataContext = _settings.Current;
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

        private void BrowseSavedVariables_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "TSM SavedVariables (TradeSkillMaster.lua)|TradeSkillMaster.lua|Lua files (*.lua)|*.lua|All files (*.*)|*.*",
                Multiselect = false
            };

            if (openFileDialog.ShowDialog() == true)
            {
                SavedVariablesPathTextBox.Text = openFileDialog.FileName;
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
                string.IsNullOrWhiteSpace(TsmPathTextBox.Text) ? _settings.Current.TsmAppDataPath : TsmPathTextBox.Text);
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
            DownloadStatusTextBlock.Foreground = (System.Windows.Media.Brush)FindResource("MutedTextBrush");
            DownloadStatusTextBlock.Text = "Downloading...";
            try
            {
                var progress = new Progress<long>(b => DownloadStatusTextBlock.Text = $"Downloading... {b / 1024 / 1024.0:F1} MB");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
                cts.CancelAfter(TimeSpan.FromMinutes(3));
                var result = await new ItemNamesDownloader().DownloadAsync(build, destination, progress, cts.Token);

                ItemNamesPathTextBox.Text = result.Path;
                _settings.Current.ItemNamesCsvPath = result.Path;   // don't wait for focus loss
                if (result.MetaCount > 0 && result.MetaPath != null)
                    _settings.Current.ItemMetaCsvPath = result.MetaPath;
                DownloadStatusTextBlock.Text = $"Saved {result.NameCount:N0} item names" +
                    (result.MetaCount > 0 ? $" and {result.MetaCount:N0} item records" : " (item data was not available)") +
                    (result.BuildVersion != null ? $" (build {result.BuildVersion})" : "") + ". Click OK to apply.";
            }
            catch (OperationCanceledException)
            {
                DownloadStatusTextBlock.Foreground = (System.Windows.Media.Brush)FindResource("BadTextBrush");
                DownloadStatusTextBlock.Text = "Download timed out.";
            }
            catch (Exception ex)
            {
                DownloadStatusTextBlock.Foreground = (System.Windows.Media.Brush)FindResource("BadTextBrush");
                DownloadStatusTextBlock.Text = ex is System.Net.Http.HttpRequestException
                    ? $"Download failed: {ex.Message} Check your internet connection or download the CSV manually."
                    : $"Download failed: {ex.Message}";
            }
            finally
            {
                DownloadNamesButton.IsEnabled = true;
            }
        }

        // cancelled when the dialog closes, so a download finishing later cannot change settings Cancel just restored
        private readonly CancellationTokenSource _closing = new();

        private async void DownloadRecipes_Click(object sender, RoutedEventArgs e)
        {
            var build = ItemNamesDownloader.ResolveBuildVersion(
                string.IsNullOrWhiteSpace(TsmPathTextBox.Text) ? _settings.Current.TsmAppDataPath : TsmPathTextBox.Text);
            var destination = RecipesDownloader.DefaultDestination;

            // Network access only ever happens on an explicit yes
            var buildLine = build != null
                ? $"Your game build ({build}) will be requested so the recipes match your client."
                : "Your game build could not be detected; the newest published tables will be used.";
            var confirm = MessageBox.Show(this,
                "This downloads six spell tables (SpellEffect, SpellReagents, SkillLineAbility, SkillLine, SpellName and SpellCooldowns) from wago.tools and saves the crafting recipes to:\n\n" +
                destination + "\n\n" + buildLine + "\n\nNothing else is sent. Continue?",
                "Download crafting recipes", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
                return;

            DownloadRecipesButton.IsEnabled = false;
            RecipesStatusTextBlock.Foreground = (System.Windows.Media.Brush)FindResource("MutedTextBrush");
            RecipesStatusTextBlock.Text = "Downloading...";
            try
            {
                var progress = new Progress<long>(b => RecipesStatusTextBlock.Text = $"Downloading... {b / 1024 / 1024.0:F1} MB");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
                cts.CancelAfter(TimeSpan.FromMinutes(3));
                var result = await new RecipesDownloader().DownloadAsync(build, destination, progress, cts.Token);

                RecipesPathTextBox.Text = result.Path;
                _settings.Current.RecipesCsvPath = result.Path;   // don't wait for focus loss
                RecipesStatusTextBlock.Text = $"Saved {result.RecipeCount:N0} recipes" +
                    (result.BuildVersion != null ? $" (build {result.BuildVersion})" : "") + ". Click OK to apply.";
            }
            catch (OperationCanceledException)
            {
                RecipesStatusTextBlock.Foreground = (System.Windows.Media.Brush)FindResource("BadTextBrush");
                RecipesStatusTextBlock.Text = "Download timed out.";
            }
            catch (Exception ex)
            {
                RecipesStatusTextBlock.Foreground = (System.Windows.Media.Brush)FindResource("BadTextBrush");
                RecipesStatusTextBlock.Text = ex is System.Net.Http.HttpRequestException
                    ? $"Download failed: {ex.Message} Check your internet connection and try again."
                    : $"Download failed: {ex.Message}";
            }
            finally
            {
                DownloadRecipesButton.IsEnabled = true;
            }
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.Save();
            DialogResult = true;   // closes the dialog
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

        /// <summary>Anything but OK (Cancel, Esc, the X, Alt+F4) puts the old values back, so unconfirmed edits are never saved later.</summary>
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!e.Cancel && DialogResult != true)
                Revert();
        }

        private void Revert()
        {
            _settings.Current.TsmAppDataPath = _originalSettings.TsmAppDataPath;
            _settings.Current.TsmSavedVariablesPath = _originalSettings.TsmSavedVariablesPath;
            _settings.Current.ItemNamesCsvPath = _originalSettings.ItemNamesCsvPath;
            _settings.Current.ItemMetaCsvPath = _originalSettings.ItemMetaCsvPath;
            _settings.Current.RecipesCsvPath = _originalSettings.RecipesCsvPath;
            _settings.Current.ToastsEnabled = _originalSettings.ToastsEnabled;
            _settings.Current.CheckForUpdates = _originalSettings.CheckForUpdates;
            _settings.Current.AutoInstallUpdates = _originalSettings.AutoInstallUpdates;
            _settings.Current.KeepFullHistory = _originalSettings.KeepFullHistory;
            _settings.Current.Theme = _originalSettings.Theme;
            ThemeManager.Apply(ThemeChoices.Parse(_originalSettings.Theme));   // undo the live preview
        }
    }
}
