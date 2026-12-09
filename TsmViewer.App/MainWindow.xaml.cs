using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Extensions.Logging;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using TsmViewer.Core;
using TsmViewer.Core.Models;

namespace TsmViewer.App
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private List<ItemRow> _allItems = new List<ItemRow>();
        private List<ItemRow> _filteredItems = new List<ItemRow>();
        private ItemRow _selectedItem;
        private string _currentFilePath;
        private ILogger? _logger;
        private HistoryStore _historyStore;
        private DispatcherTimer _searchDebounceTimer;
        private List<Dataset> _lastDatasets = new List<Dataset>();
        private int _lastSkippedRowCount;
        // Fields the user has ticked for the history overlay; kept across items
        private readonly HashSet<string> _chartFields = new(FieldCatalog.DefaultChartFields, StringComparer.Ordinal);
        private bool _buildingChartFields;

        private FileSystemWatcher? _watcher;
        private DispatcherTimer? _watcherDebounceTimer;
        private bool _isLoading;
        private bool _reloadRequested;
        private bool _suppressRealmEvent;
        private string? _selectedRealm;
        private string _sortPath;
        private ListSortDirection _sortDirection;

        public MainWindow()
        {
            InitializeComponent();
            InitializeApplication();

            // Register keyboard shortcuts
            this.PreviewKeyDown += MainWindow_PreviewKeyDown;
        }

        private void InitializeApplication()
        {
            // Setup logging
            SetupLogging();

            // Initialize history store
            try
            {
                _historyStore = new HistoryStore(_logger);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to initialize history store");
                MessageBox.Show($"Warning: Could not initialize history storage: {ex.Message}", "Warning", 
                              MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            // Initialize search debounce timer
            _searchDebounceTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250) // 250ms debounce
            };
            _searchDebounceTimer.Tick += SearchDebounceTimer_Tick;

            // Load settings
            SettingsManager.LoadSettings();

            // Load initial data if possible (also arms the file watcher)
            LoadDefaultData();
        }

        private void SetupLogging()
        {
            try
            {
                var logDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TsmViewer",
                    "logs");

                var factory = LoggerFactory.Create(b => b
                    .SetMinimumLevel(LogLevel.Information)
                    .AddProvider(new FileLoggerProvider(logDirectory)));
                _logger = factory.CreateLogger("TsmViewer");
                _logger.LogInformation("TsmViewer started");
            }
            catch (Exception ex)
            {
                // If we can't set up logging, continue without it
                MessageBox.Show($"Warning: Could not initialize logging: {ex.Message}", "Warning",
                              MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>
        /// (Re)arms the file watcher for the current file. Safe to call after every path change.
        /// Changes are debounced by 1 second (plan §7.3).
        /// </summary>
        private void SetupFileWatcher()
        {
            try
            {
                _watcher?.Dispose();
                _watcher = null;

                if (string.IsNullOrEmpty(_currentFilePath))
                {
                    _logger?.LogWarning("File watcher not set up - no current file path available");
                    return;
                }

                var directory = Path.GetDirectoryName(_currentFilePath);
                var fileName = Path.GetFileName(_currentFilePath);
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                    return;

                if (_watcherDebounceTimer == null)
                {
                    _watcherDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                    _watcherDebounceTimer.Tick += (_, _) =>
                    {
                        _watcherDebounceTimer!.Stop();
                        _ = LoadDataFromFileAsync(_currentFilePath, interactive: false);
                    };
                }

                _watcher = new FileSystemWatcher(directory, fileName)
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };

                _watcher.Changed += (_, _) =>
                {
                    _logger?.LogInformation("TSM data file changed, scheduling refresh");
                    Dispatcher.BeginInvoke(() =>
                    {
                        _watcherDebounceTimer!.Stop();   // restart the 1 s window on every event
                        _watcherDebounceTimer.Start();
                    });
                };
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to setup file watcher");
                StatusTextBlock.Text = "Automatic refresh unavailable";
            }
        }

        private void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // Handle keyboard shortcuts
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                switch (e.Key)
                {
                    case Key.F:
                        // Ctrl+F - Focus search box
                        SearchTextBox.Focus();
                        e.Handled = true;
                        break;
                    case Key.E:
                        // Ctrl+E - Export data
                        ExportItems_Click(null, null);
                        e.Handled = true;
                        break;
                }
            }
            else if (e.Key == Key.F5)
            {
                // F5 - Refresh data
                RefreshData();
                e.Handled = true;
            }
        }

        private void RefreshData()
        {
            if (!string.IsNullOrEmpty(_currentFilePath))
            {
                _ = LoadDataFromFileAsync(_currentFilePath);
            }
            else
            {
                LoadDefaultData();
            }
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Use debounce for search to improve performance
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Start();
        }

        private void SearchDebounceTimer_Tick(object sender, EventArgs e)
        {
            _searchDebounceTimer.Stop();
            FilterItems();
        }

        private void FilterItems()
        {
            IEnumerable<ItemRow> source = _allItems ?? new List<ItemRow>();

            if (!string.IsNullOrEmpty(_selectedRealm))
                source = source.Where(i => i.Scope == _selectedRealm);

            var searchText = SearchTextBox.Text?.Trim();
            if (!string.IsNullOrEmpty(searchText))
            {
                // Matches item key (which is the plain item ID for numeric keys) or name
                source = source.Where(item =>
                    item.ItemKey.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                    item.Name.Contains(searchText, StringComparison.OrdinalIgnoreCase));
            }

            _filteredItems = ItemSort.CanSort(_sortPath)
                ? ItemSort.Sort(source, _sortPath, _sortDirection == ListSortDirection.Descending)
                : source.ToList();
            ItemsDataGrid.ItemsSource = _filteredItems;

            // The grid re-binds on every filter; keep the sort arrow in step with the active sort
            foreach (var column in ItemsDataGrid.Columns)
                column.SortDirection = column.SortMemberPath == _sortPath ? _sortDirection : null;

            UpdateStatus();
        }

        private void UpdateStatus()
        {
            // Plan §7.2: item count, skipped-row count, and each dataset's downloadTime in local time
            var parts = new List<string>
            {
                $"Items: {_filteredItems.Count}",
                $"Skipped rows: {_lastSkippedRowCount}"
            };

            // Two short entries instead of one per dataset tag (the full list is in the tooltip)
            string Newest(IEnumerable<Dataset> sets)
            {
                var t = sets.Where(d => d.DownloadTime > 0).Select(d => d.DownloadTime).DefaultIfEmpty(0).Max();
                return t > 0 ? DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime.ToString("g") : "-";
            }

            var priced = _lastDatasets.Where(d => d.Tag != "APP_INFO").ToList();
            bool IsRegion(Dataset d) => d.Tag.StartsWith("AUCTIONDB_REGION_", StringComparison.Ordinal);
            parts.Add($"Realm data: {Newest(priced.Where(d => !IsRegion(d) && (string.IsNullOrEmpty(_selectedRealm) || d.Scope == _selectedRealm)))}");
            parts.Add($"Region data: {Newest(priced.Where(IsRegion))}");

            BottomStatusTextBlock.ToolTip = string.Join(Environment.NewLine, _lastDatasets
                .Where(d => d.DownloadTime > 0)
                .Select(d => $"{d.Tag} ({d.Scope}): {DateTimeOffset.FromUnixTimeSeconds(d.DownloadTime).LocalDateTime:g}"));

            BottomStatusTextBlock.Text = string.Join("  |  ", parts);

            // Yellow "data older than 24h" notice when the newest dataset is stale
            // Judged on the selected realm's own datasets (not region data, APP_INFO or other realms)
            var newest = _lastDatasets
                .Where(d => d.DownloadTime > 0 && d.Tag != "APP_INFO"
                            && !d.Tag.StartsWith("AUCTIONDB_REGION_", StringComparison.Ordinal)
                            && (string.IsNullOrEmpty(_selectedRealm) || d.Scope == _selectedRealm))
                .Select(d => d.DownloadTime)
                .DefaultIfEmpty(0)
                .Max();

            if (newest > 0 && newest < DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 86400)
            {
                StaleDataWarning.Text = "Data older than 24h";
                StaleDataWarning.Visibility = Visibility.Visible;
            }
            else
            {
                StaleDataWarning.Visibility = Visibility.Collapsed;
            }
        }

        private void LoadDefaultData()
        {
            try
            {
                StatusTextBlock.Text = "Loading data...";

                // 1. A path saved in settings wins; 2. otherwise auto-detect.
                string? appDataPath = SettingsManager.CurrentSettings.TsmAppDataPath;
                if (string.IsNullOrWhiteSpace(appDataPath) || !File.Exists(appDataPath))
                {
                    var candidates = PathLocator.FindAllAppDataFiles(_logger);
                    appDataPath = candidates.Count switch
                    {
                        0 => null,
                        1 => candidates[0],
                        _ => PickFile(candidates)
                    };

                    if (appDataPath != null)
                    {
                        SettingsManager.CurrentSettings.TsmAppDataPath = appDataPath;
                        SettingsManager.SaveSettings();
                    }
                }

                if (!string.IsNullOrEmpty(appDataPath))
                {
                    _ = LoadDataFromFileAsync(appDataPath);
                }
                else
                {
                    StatusTextBlock.Text = "No TSM data file found. Use File > Open or Settings to choose AppData.lua.";
                    _logger?.LogWarning("No TSM data file found");
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error loading default data");
                StatusTextBlock.Text = $"Error loading data: {ex.Message}";
            }
        }

        /// <summary>
        /// Lets the user choose among several detected AppData.lua files (plan §7.1).
        /// Returns null if the dialog is cancelled.
        /// </summary>
        private string? PickFile(List<string> candidates)
        {
            var list = new ListBox { ItemsSource = candidates, SelectedIndex = 0, Margin = new Thickness(10) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(10) };
            var panel = new DockPanel();
            DockPanel.SetDock(ok, Dock.Bottom);
            ok.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
            panel.Children.Add(ok);
            panel.Children.Add(list);

            var dialog = new Window
            {
                Title = "Select TSM data file",
                Width = 720,
                Height = 260,
                Content = panel,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };
            ok.Click += (_, _) => dialog.DialogResult = true;
            list.MouseDoubleClick += (_, _) => dialog.DialogResult = true;

            return dialog.ShowDialog() == true ? list.SelectedItem as string : null;
        }

        private sealed record LoadResult(ParseResult Parse, List<ItemRow> Items);

        /// <summary>
        /// Parses, snapshots and builds the table off the UI thread (plan §7.3), then swaps the
        /// results in while keeping the search text, realm and selected item.
        /// </summary>
        private async Task LoadDataFromFileAsync(string filePath, bool interactive = true)
        {
            if (_isLoading)
            {
                // Remember the request instead of dropping it: the file may have changed mid-load
                _reloadRequested = true;
                return;
            }
            _isLoading = true;

            try
            {
                BottomStatusTextBlock.Text = "Loading data...";

                var csvPath = SettingsManager.CurrentSettings.ItemNamesCsvPath;
                var useClientCache = SettingsManager.CurrentSettings.UseWowClientCache;
                var store = _historyStore;
                var logger = _logger;

                var result = await Task.Run(() =>
                {
                    var parse = AppDataParser.ParseFile(filePath, logger);
                    if (parse.Datasets.Count == 0)
                        throw new InvalidDataException("No TSM datasets were found in this file.");

                    // Names: WoW client cache first (offline, partial), then the optional CSV
                    var providers = new List<IItemNameProvider?>();
                    if (useClientCache)
                        providers.Add(new WowClientCacheNameProvider(WowClientCacheNameProvider.FindCacheFile(filePath), logger));
                    if (!string.IsNullOrEmpty(csvPath))
                        providers.Add(new CsvItemNameProvider(csvPath));
                    ItemTableBuilder.SetItemNameProvider(new CompositeItemNameProvider(providers));
                    var items = ItemTableBuilder.BuildItemTable(parse.Datasets);

                    // Snapshot into the app's own history database (plan §6). A failure here must
                    // not prevent the table from showing.
                    try
                    {
                        store?.InsertDatasetValues(parse.Datasets);
                    }
                    catch (Exception ex)
                    {
                        logger?.LogError(ex, "Failed to save history snapshot");
                    }

                    return new LoadResult(parse, items);
                });

                var previousKey = (_selectedItem?.ItemKey, _selectedItem?.Scope);

                _allItems = result.Items;
                _lastDatasets = result.Parse.Datasets;
                _lastSkippedRowCount = result.Parse.SkippedRowCount;
                _currentFilePath = filePath;

                PopulateRealms(result.Items);
                FilterItems();

                // Restore selection
                if (previousKey.ItemKey != null)
                {
                    var match = _filteredItems.FirstOrDefault(i => i.ItemKey == previousKey.ItemKey && i.Scope == previousKey.Scope);
                    if (match != null)
                    {
                        ItemsDataGrid.SelectedItem = match;
                        ItemsDataGrid.ScrollIntoView(match);
                    }
                }

                StatusTextBlock.Text = "Ready";
                SetupFileWatcher();
                _logger?.LogInformation("Loaded {Count} items from {Path}", result.Items.Count, filePath);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error loading data");
                var message = ex switch
                {
                    FileNotFoundException or DirectoryNotFoundException => $"The data file was not found:\n{filePath}",
                    InvalidDataException => $"{ex.Message}\nThe file may be incomplete; TSM may still be writing it.",
                    IOException => "The data file is locked by another program. Try again in a moment.",
                    _ => $"Error loading data: {ex.Message}"
                };
                BottomStatusTextBlock.Text = message.Replace("\n", " ");
                // Automatic refreshes often hit a half-written file; only interrupt for user-triggered loads
                if (interactive)
                    MessageBox.Show(message, "TSM Viewer", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _isLoading = false;
                if (_reloadRequested)
                {
                    _reloadRequested = false;
                    _ = LoadDataFromFileAsync(_currentFilePath ?? filePath, interactive: false);
                }
            }
        }

        private void PopulateRealms(List<ItemRow> items)
        {
            var realms = items.Select(i => i.Scope).Distinct().OrderBy(r => r, StringComparer.Ordinal).ToList();

            _suppressRealmEvent = true;
            try
            {
                RealmComboBox.ItemsSource = realms;
                _selectedRealm = _selectedRealm != null && realms.Contains(_selectedRealm)
                    ? _selectedRealm
                    : realms.FirstOrDefault();
                RealmComboBox.SelectedItem = _selectedRealm;
            }
            finally
            {
                _suppressRealmEvent = false;
            }
        }

        #region Event Handlers

        private void OpenMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "TSM AppData files (*.lua)|*.lua|All files (*.*)|*.*"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                _ = LoadDataFromFileAsync(openFileDialog.FileName);
            }
        }

        private void ExitMenuItem_Click(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
        }

        private void ExportItems_Click(object? sender, RoutedEventArgs? e)
        {
            try
            {
                var saveDialog = new SaveFileDialog
                {
                    Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                    DefaultExt = ".csv",
                    FileName = "tsm_items.csv"
                };

                if (saveDialog.ShowDialog() == true)
                {
                    // Export the currently filtered items to CSV
                    ExportToCsv(_filteredItems, saveDialog.FileName);
                    MessageBox.Show("Data exported successfully!", "Export Complete", 
                                  MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error during CSV export");
                MessageBox.Show($"Error exporting data: {ex.Message}", "Error", 
                              MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static readonly (string Header, string Field, bool IsPrice)[] CsvColumns =
        {
            ("Min Buyout", "minBuyout", true),
            ("Num Auctions", "numAuctions", false),
            ("Market Value Recent", "marketValueRecent", true),
            ("Market Value", "marketValue", true),
            ("Historical", "historical", true),
            ("Region Market Value", "regionMarketValue", true),
            // Stored x 1000 by TSM; exported raw plus the scaled value the in-game tooltip shows
            ("Region Sold/Day", "regionSoldPerDay", false),
            ("Region Sale Rate", "regionSalePercent", false),
        };

        /// <summary>
        /// Exports the given items (already in the grid's filtered/sorted order) as UTF-8 with BOM.
        /// Prices are raw copper plus a gold-decimal column (copper / 10000) (plan §7.4).
        /// </summary>
        private void ExportToCsv(IEnumerable<ItemRow> items, string filePath)
        {
            try
            {
                using var writer = new StreamWriter(filePath, false, new System.Text.UTF8Encoding(true));
                using var csv = CsvHelper.CsvWriter.Create(writer);

                csv.WriteField("Realm");
                csv.WriteField("Item Key");
                csv.WriteField("Name");
                foreach (var col in CsvColumns)
                {
                    csv.WriteField(col.Header);
                    if (col.IsPrice)
                        csv.WriteField(col.Header + " (gold)");
                    else if (FieldCatalog.Divisor(col.Field) != 1.0)
                        csv.WriteField(col.Header + " (scaled)");
                }
                csv.EndRecord();

                foreach (var item in items)
                {
                    csv.WriteField(item.Scope);
                    csv.WriteField(item.ItemKey);
                    csv.WriteField(item.Name);
                    foreach (var col in CsvColumns)
                    {
                        var value = item.GetValue(col.Field);
                        csv.WriteField(value?.ToString() ?? string.Empty);
                        if (col.IsPrice)
                            csv.WriteField(value.HasValue
                                ? (value.Value / 10000.0).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                                : string.Empty);
                        else if (FieldCatalog.Divisor(col.Field) != 1.0)
                            csv.WriteField(value.HasValue
                                ? (value.Value / FieldCatalog.Divisor(col.Field)).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                                : string.Empty);
                    }
                    csv.EndRecord();
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error exporting to CSV");
                throw;
            }
        }

        /// <summary>Exports the selected item's stored history (all fields, raw values) as CSV.</summary>
        private void ExportHistory_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedItem == null || _historyStore == null)
            {
                MessageBox.Show("Select an item first.", "Export History", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var saveDialog = new SaveFileDialog
                {
                    Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                    DefaultExt = ".csv",
                    FileName = $"history_{_selectedItem.ItemKey.Replace(':', '_')}.csv"
                };
                if (saveDialog.ShowDialog() != true)
                    return;

                int count;
                using (var writer = new StreamWriter(saveDialog.FileName, false, new System.Text.UTF8Encoding(true)))
                    count = HistoryCsv.Write(writer, _historyStore, _selectedItem);

                MessageBox.Show($"Exported {count} history points.", "Export History",
                              MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error exporting history");
                MessageBox.Show($"Error exporting history: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ClearHistory_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Show confirmation dialog
                var result = MessageBox.Show("Are you sure you want to clear the history database?", 
                                           "Confirm Clear History", MessageBoxButton.YesNo, 
                                           MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    if (_historyStore == null)
                    {
                        MessageBox.Show("History storage is not available.", "Clear History",
                                      MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    _historyStore.ClearAll();
                    MessageBox.Show("History cleared successfully!", "Clear Complete", 
                                  MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error during history clear");
                MessageBox.Show($"Error clearing history: {ex.Message}", "Error", 
                              MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            var settingsDialog = new SettingsDialog();
            if (settingsDialog.ShowDialog() == true)
            {
                // Reload data if needed after settings change
                var configured = SettingsManager.CurrentSettings.TsmAppDataPath;
                if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
                    _ = LoadDataFromFileAsync(configured);
                else if (!string.IsNullOrEmpty(_currentFilePath))
                    _ = LoadDataFromFileAsync(_currentFilePath);
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            RefreshData();
        }

        private void ItemsDataGrid_LoadingRow(object sender, DataGridRowEventArgs e)
        {
            // Handle row loading if needed
        }

        private void RealmComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressRealmEvent || RealmComboBox.SelectedItem is not string realm)
                return;

            _selectedRealm = realm;
            FilterItems();
        }

        private void ItemsDataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (ItemsDataGrid.SelectedItem is ItemRow selectedItem)
            {
                ShowItemDetails(selectedItem);
            }
        }

        #endregion

        private void ShowItemDetails(ItemRow item)
        {
            UpdateDetailPanel(item);

            // Switch to details tab
            MainTabControl.SelectedIndex = 1;
        }

        private void ItemsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ItemsDataGrid.SelectedItem is ItemRow selectedItem)
            {
                UpdateDetailPanel(selectedItem);
            }
        }

        /// <summary>
        /// All columns sort through <see cref="ItemSort"/> (numeric, nulls last) so the order survives
        /// reloads, searches and realm switches.
        /// </summary>
        private void ItemsDataGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            var path = e.Column.SortMemberPath;
            if (!ItemSort.CanSort(path))
                return;

            e.Handled = true;

            _sortDirection = (_sortPath == path && _sortDirection == ListSortDirection.Ascending)
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending;
            _sortPath = path;

            FilterItems();
        }

        private void UpdateDetailPanel(ItemRow item)
        {
            _selectedItem = item;

            // Overview tab: every field with its copper value and formatted value (plan §7.2)
            var overview = item.Values
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new FieldOverviewRow
                {
                    Field = kv.Key,
                    CopperValue = kv.Value?.ToString() ?? string.Empty,
                    // Prices as gold/silver/copper; sold/day and sale rate as TSM shows them (raw / 1000)
                    FormattedValue = !kv.Value.HasValue ? string.Empty
                        : FieldCatalog.IsPrice(kv.Key) ? PriceFormatter.Format(kv.Value.Value)
                        : FieldCatalog.Divisor(kv.Key) != 1.0
                            ? (kv.Value.Value / FieldCatalog.Divisor(kv.Key)).ToString("0.###")
                            : string.Empty
                })
                .ToList();
            OverviewGrid.ItemsSource = overview;

            // Raw tab: the dataset tags and download times that fed this row (plan §7.2)
            var rawData = new System.Text.StringBuilder();
            rawData.AppendLine($"Item Key: {item.ItemKey}");
            rawData.AppendLine($"Scope: {item.Scope}");
            foreach (var source in item.SourceDatasets.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var local = source.Value > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(source.Value).LocalDateTime.ToString("g")
                    : "(unknown)";
                rawData.AppendLine($"{source.Key}: downloadTime {local}");
            }
            ItemRawDataTextBox.Text = rawData.ToString();

            // History tab: one checkbox per field this item has, then redraw the overlay
            RebuildChartFieldChecks(item);
            UpdateHistoryChart();
        }

        private void RebuildChartFieldChecks(ItemRow item)
        {
            _buildingChartFields = true;
            try
            {
                HistoryFieldsPanel.Children.Clear();
                foreach (var field in FieldCatalog.Sort(item.Values.Keys))
                {
                    var box = new CheckBox
                    {
                        Content = FieldCatalog.DisplayName(field),
                        Tag = field,
                        IsChecked = _chartFields.Contains(field),
                        Margin = new Thickness(0, 0, 14, 2)
                    };
                    box.Checked += ChartFieldCheckChanged;
                    box.Unchecked += ChartFieldCheckChanged;
                    HistoryFieldsPanel.Children.Add(box);
                }
            }
            finally
            {
                _buildingChartFields = false;
            }
        }

        private void ChartFieldCheckChanged(object sender, RoutedEventArgs e)
        {
            if (_buildingChartFields || sender is not CheckBox { Tag: string field } box)
                return;

            if (box.IsChecked == true) _chartFields.Add(field);
            else _chartFields.Remove(field);
            UpdateHistoryChart();
        }

        private void HistoryOptionChanged(object sender, RoutedEventArgs e) => UpdateHistoryChart();

        private void HistoryTimeframeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateHistoryChart();
        }

        // Okabe-Ito colour-blind-safe palette (yellow dropped: poor contrast on white)
        private static readonly OxyColor[] SeriesColors =
        {
            OxyColor.FromRgb(0x00, 0x72, 0xB2), OxyColor.FromRgb(0xD5, 0x5E, 0x00), OxyColor.FromRgb(0x00, 0x9E, 0x73),
            OxyColor.FromRgb(0xCC, 0x79, 0xA7), OxyColor.FromRgb(0xE6, 0x9F, 0x00), OxyColor.FromRgb(0x56, 0xB4, 0xE9),
            OxyColor.FromRgb(0x33, 0x33, 0x33), OxyColor.FromRgb(0x99, 0x99, 0x99), OxyColor.FromRgb(0x88, 0x33, 0x66),
            OxyColor.FromRgb(0x44, 0x77, 0x33)
        };

        private HistoryTimeframe SelectedTimeframe =>
            HistoryTimeframeComboBox.SelectedItem is ComboBoxItem { Tag: string tag } &&
            Enum.TryParse<HistoryTimeframe>(tag, out var tf)
                ? tf
                : HistoryTimeframe.All;

        private void UpdateHistoryChart()
        {
            // SelectionChanged fires during InitializeComponent, before later controls exist
            if (!IsInitialized || HistoryPlot == null || HistoryMessageTextBlock == null ||
                HistoryTimeframeComboBox == null || HistoryNormalizeCheckBox == null || HistoryFieldsPanel == null)
                return;

            HistoryPlot.Model = null;
            HistoryMessageTextBlock.Text = string.Empty;

            if (_selectedItem == null)
            {
                HistoryMessageTextBlock.Text = "Select an item to view its history.";
                return;
            }

            if (_historyStore == null)
            {
                HistoryMessageTextBlock.Text = "History storage is not available.";
                return;
            }

            var shown = FieldCatalog.Sort(_selectedItem.Values.Keys.Where(_chartFields.Contains)).ToList();
            if (shown.Count == 0)
            {
                HistoryMessageTextBlock.Text = "Tick at least one field to draw.";
                return;
            }

            bool normalize = HistoryNormalizeCheckBox.IsChecked == true;
            List<ChartSeries> series;
            try
            {
                series = HistoryChartData.Build(_historyStore, _selectedItem.Scope, _selectedItem.ItemKey, shown,
                    HistoryTimeframes.FromTime(SelectedTimeframe, DateTimeOffset.UtcNow), normalize,
                    _selectedItem.FieldScopes);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to query history");
                HistoryMessageTextBlock.Text = $"History query failed: {ex.Message}";
                return;
            }

            if (series.Count == 0)
            {
                HistoryMessageTextBlock.Text = "No stored history for the selected fields in this timeframe yet.";
                return;
            }

            int maxPoints = series.Max(s => s.Points.Count);
            if (maxPoints < 2)
                HistoryMessageTextBlock.Text = "Only one snapshot so far. History builds each time the data changes.";

            var model = new PlotModel
            {
                Title = _selectedItem.Name
            };
            model.Legends.Add(new Legend
            {
                LegendPosition = LegendPosition.TopLeft,
                LegendPlacement = LegendPlacement.Outside
            });
            model.Axes.Add(new DateTimeAxis
            {
                Position = AxisPosition.Bottom,
                // null lets OxyPlot pick day or time labels to match the visible range
                StringFormat = SelectedTimeframe == HistoryTimeframe.Last24Hours ? "HH:mm" : null,
                Title = "Snapshot time"
            });

            bool hasGold = series.Any(s => s.Axis == ChartAxis.Gold);
            bool hasCount = series.Any(s => s.Axis == ChartAxis.Count);
            bool hasIndex = series.Any(s => s.Axis == ChartAxis.Index);

            if (hasGold || hasIndex)
                model.Axes.Add(new LinearAxis
                {
                    Key = "primary",
                    Position = AxisPosition.Left,
                    Title = hasIndex ? "Index (first point = 100)" : "Gold",
                    StringFormat = hasIndex ? "0" : "0.####",
                    MajorGridlineStyle = LineStyle.Solid,
                    MajorGridlineColor = OxyColor.FromAColor(40, OxyColors.Black)
                });
            if (hasCount)
                model.Axes.Add(new LinearAxis
                {
                    // Counts share the left axis only if there is no gold axis to compete with
                    Key = "secondary",
                    Position = hasGold ? AxisPosition.Right : AxisPosition.Left,
                    Title = "Count / raw value",
                    StringFormat = "0"
                });

            for (int i = 0; i < series.Count; i++)
            {
                var s = series[i];
                var line = new LineSeries
                {
                    Title = s.Title + (s.Axis == ChartAxis.Count && hasGold ? " (right axis)" : string.Empty),
                    Color = SeriesColors[i % SeriesColors.Length],
                    StrokeThickness = 2,
                    LineStyle = s.Field.StartsWith("region", StringComparison.Ordinal) ? LineStyle.Dash : LineStyle.Solid,
                    MarkerType = s.Points.Count <= 40 ? MarkerType.Circle : MarkerType.None,
                    MarkerSize = 3,
                    MarkerFill = SeriesColors[i % SeriesColors.Length],
                    YAxisKey = s.Axis == ChartAxis.Count ? "secondary" : "primary",
                    TrackerFormatString = "{0}\n{2:MM-dd HH:mm}\n{4:0.####}"
                };
                line.Points.AddRange(s.Points.Select(p => new DataPoint(
                    DateTimeAxis.ToDouble(DateTimeOffset.FromUnixTimeSeconds((long)p.UnixSeconds).LocalDateTime), p.Value)));
                model.Series.Add(line);
            }

            HistoryPlot.Model = model;
        }

        private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("TSM Auction Data Viewer\nVersion 1.0\n\nThis application helps view and analyze TSM auction data.", "About",
                          MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    /// <summary>
    /// One row of the detail panel's Overview tab: a field name with its raw copper value
    /// and formatted gold/silver/copper value (plan §7.2).
    /// </summary>
    public class FieldOverviewRow
    {
        public string Field { get; set; } = string.Empty;
        public string CopperValue { get; set; } = string.Empty;
        public string FormattedValue { get; set; } = string.Empty;
    }
}