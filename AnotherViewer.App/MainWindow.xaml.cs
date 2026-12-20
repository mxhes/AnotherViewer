using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core;
using AnotherViewer.Core.Updates;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.App
{
    /// <summary>
    /// Window shell: builds the view model, and handles the few things that are purely visual
    /// (drawing the plot, grid sort arrows, tab switching, focus).
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _vm;
        private ILogger? _logger;

        public MainWindow()
        {
            InitializeComponent();
            ApplyHeaderTips();

            SetupLogging();
            UninstallMenuItem.Visibility = InstallLayout.TryResolve(AppContext.BaseDirectory, out _, out _) ? Visibility.Visible : Visibility.Collapsed;
            var settings = new SettingsManager(SettingsManager.DefaultFilePath);
            settings.Load();
            ThemeManager.Attach(this);
            ThemeManager.Apply(ThemeChoices.Parse(settings.Current.Theme));

            HistoryStore? store = null;
            try
            {
                store = new HistoryStore(_logger);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to initialize history store");
                MessageBox.Show($"Warning: Could not initialize history storage: {ex.Message}", "Warning",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            var shell = new WpfShellActions(_logger);
            var updates = new UpdateViewModel(new UpdateChecker(), new UpdateDownloader(), new WpfUpdateApplier(), shell, settings, AppVersion.Current, _logger);
            updates.ShutdownRequested += () => Application.Current.Shutdown();
            _vm = new MainViewModel(new ItemDataLoader(store, _logger, settings), new WpfUserDialogs(settings), store, _logger, shell: shell, analysisViewStore: new SettingsAnalysisViewStore(settings), itemsViewStore: new SettingsItemsViewStore(settings), settings: settings, updates: updates);
            DataContext = _vm;
            _vm.Analysis.ColumnsChanged += (_, _) => ApplyAnalysisColumnVisibility();
            ApplyAnalysisColumnVisibility();
            _vm.ItemColumnsChanged += (_, _) => ApplyItemColumnVisibility();
            ApplyItemColumnVisibility();

            _vm.DataHealthRequested += () =>
            {
                var dialog = new DataHealthDialog { Owner = this, DataContext = _vm.DataHealth };
                _ = _vm.DataHealth.RefreshAsync();
                dialog.ShowDialog();
            };
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            _vm.Detail.ChartChanged += (_, _) => RedrawPlot();
            ThemeManager.Changed += (_, _) =>
            {
                RedrawPlot();
                RedrawWealthPlot();
                // cells computed their colours (quality, up/down) from the old theme: rebuild them
                foreach (var grid in new[] { ItemsDataGrid, AnalysisGrid, CraftingGrid, FarmingGrid, LedgerGrid, WatchlistGrid, AlertsGrid })
                {
                    // Items.Refresh throws while a cell is being edited (the watchlist's price cells)
                    grid.CommitEdit(DataGridEditingUnit.Row, true);
                    grid.Items.Refresh();
                }
            };
            _vm.Analysis.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(AnalysisViewModel.Rows) or nameof(AnalysisViewModel.SortPath) or nameof(AnalysisViewModel.SortDescending))
                    foreach (var column in AnalysisGrid.Columns)
                        column.SortDirection = column.SortMemberPath == _vm.Analysis.SortPath
                            ? (_vm.Analysis.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending)
                            : null;
            };
            _vm.Farming.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(FarmingViewModel.Rows) or nameof(FarmingViewModel.SortPath) or nameof(FarmingViewModel.SortDescending))
                    foreach (var column in FarmingGrid.Columns)
                        column.SortDirection = column.SortMemberPath == _vm.Farming.SortPath
                            ? (_vm.Farming.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending)
                            : null;
            };
            _vm.Crafting.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(CraftingViewModel.Rows) or nameof(CraftingViewModel.SortPath) or nameof(CraftingViewModel.SortDescending))
                    foreach (var column in CraftingGrid.Columns)
                        column.SortDirection = column.SortMemberPath == _vm.Crafting.SortPath
                            ? (_vm.Crafting.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending)
                            : null;
            };
            _vm.Ledger.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(LedgerViewModel.Rows) or nameof(LedgerViewModel.SortPath) or nameof(LedgerViewModel.SortDescending))
                    foreach (var column in LedgerGrid.Columns)
                        column.SortDirection = column.SortMemberPath == _vm.Ledger.SortPath
                            ? (_vm.Ledger.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending)
                            : null;
                if (e.PropertyName is nameof(LedgerViewModel.GoldSeries) or nameof(LedgerViewModel.NetWorth))
                    RedrawWealthPlot();
            };
            // the collector may have imported since the last load: opening the tab reads the database again
            MainTabControl.SelectionChanged += (_, e) =>
            {
                if (e.OriginalSource == MainTabControl && _vm.SelectedView == AppView.Ledger)
                    _vm.RefreshLedger();
            };
            WireEnterToOpen();
            PreviewKeyDown += (_, e) =>
            {
                if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F && !_vm.Palette.IsOpen)
                {
                    // the search box is hidden while the left panel is folded: unfold it first
                    _vm.IsSidebarCollapsed = false;
                    Dispatcher.BeginInvoke(new Action(() => { SearchTextBox.Focus(); SearchTextBox.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
                    e.Handled = true;
                }
            };
            // focus the palette's text box whenever it opens
            _vm.Palette.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CommandPaletteViewModel.IsOpen) && _vm.Palette.IsOpen)
                    Dispatcher.BeginInvoke(new Action(() => { PaletteTextBox.Focus(); PaletteTextBox.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
            };
            // The collector records alerts while the viewer is open too; the same timer is the file watcher's safety net
            var alertTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            alertTimer.Tick += (_, _) =>
            {
                _ = _vm.Alerts.RefreshAsync();            // two SQLite queries: off the UI thread
                _vm.RefreshStatusIndicators();
                _vm.CheckForMissedChanges();              // in case the file watcher missed a change or stopped
                _ = _vm.Analysis.RefreshIfModelChanged();  // a model trained while the viewer is open
            };
            alertTimer.Start();
            // Look for a newer release 10 s after start, then once a day (the Help menu checks on demand)
            var updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            updateTimer.Tick += async (_, _) =>
            {
                updateTimer.Interval = TimeSpan.FromHours(24);
                await updates.CheckAsync(false);
            };
            updateTimer.Start();
            Closing += (_, _) => updates.OnViewerClosing();
            Closed += (_, _) => { alertTimer.Stop(); updateTimer.Stop(); _vm.Dispose(); };
            Loaded += async (_, _) => await _vm.InitializeAsync();
        }

        /// <summary>Hovering a column header explains what the value is and how it is worked out.</summary>
        private void ApplyHeaderTips()
        {
            HeaderTips.Apply(ItemsDataGrid, ColumnHelp.Items);
            HeaderTips.Apply(AnalysisGrid, ColumnHelp.Analysis);
            HeaderTips.Apply(CraftingGrid, ColumnHelp.Crafting);
            HeaderTips.Apply(MaterialsGrid, ColumnHelp.Materials);
            HeaderTips.Apply(SubMaterialsGrid, ColumnHelp.SubMaterials);
            HeaderTips.Apply(ShoppingBuyGrid, ColumnHelp.Shopping);
            HeaderTips.Apply(FarmingGrid, ColumnHelp.Farming);
            HeaderTips.Apply(WatchlistGrid, ColumnHelp.Watchlist);
            HeaderTips.Apply(LedgerGrid, ColumnHelp.Ledger);
            HeaderTips.Apply(LocationsGrid, ColumnHelp.Locations);
            HeaderTips.Apply(AlertsGrid, ColumnHelp.Alerts);
            HeaderTips.Apply(OverviewGrid, ColumnHelp.Overview);
        }

        private void ApplyAnalysisColumnVisibility()
        {
            foreach (var column in AnalysisGrid.Columns)
            {
                // By header, not SortMemberPath: WPF fills that in from the binding for columns that declare none (Flags)
                var id = AnalysisColumns.IdForHeader(column.Header as string);
                // The Model column only exists while a saved model is in use
                bool noModel = id == "ModelReturn" && !_vm.Analysis.HasModel;
                column.Visibility = noModel || (id != null && _vm.Analysis.HiddenColumns.Contains(id))
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            }
        }

        /// <summary>Shows or hides the Items grid's columns as the current view says (the Name column is always shown).</summary>
        private void ApplyItemColumnVisibility()
        {
            foreach (var column in ItemsDataGrid.Columns)
            {
                var id = ItemsViews.IdForHeader(column.Header as string);
                column.Visibility = id != null && _vm.HiddenItemColumns.Contains(id) ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private void AlertsBanner_Click(object sender, RoutedEventArgs e) => _vm.ShowView(AppView.Alerts);

        // on the panel, not the text box, so the keys still work after a click into the list
        private void PalettePanel_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Down: _vm.Palette.Move(1); break;
                case Key.Up: _vm.Palette.Move(-1); break;
                case Key.Enter: _vm.Palette.Execute(); break;
                case Key.Escape: _vm.Palette.Close(); break;
                default: return;
            }
            e.Handled = true;
        }

        private void PaletteList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => _vm.Palette.Execute();

        private void PaletteOverlay_MouseDown(object sender, MouseButtonEventArgs e) => _vm.Palette.Close();

        private void PalettePanel_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;   // clicks inside the panel must not reach the overlay

        private void AlertsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (IsOnRow(e)) OpenAlertsGridSelection();
        }

        private void OpenAlertsGridSelection()
        {
            if (AlertsGrid.SelectedItem is AnotherViewer.Core.Alerts.AlertRecord alert)
            {
                _vm.OpenAlert(alert);
                if (_vm.SelectedItem != null)
                    _vm.ShowView(AppView.Details);
            }
        }

        /// <summary>A double-click on a column header (auto-fit) or the scroll bar must not open the selected row.</summary>
        private static bool IsOnRow(MouseButtonEventArgs e)
        {
            for (var element = e.OriginalSource as DependencyObject; element != null;
                 element = element is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                     ? System.Windows.Media.VisualTreeHelper.GetParent(element)
                     : LogicalTreeHelper.GetParent(element))
            {
                if (element is DataGridRow) return true;
                if (element is DataGrid) return false;
            }
            return false;
        }

        /// <summary>Enter opens the selected row in Details, like a double-click (the grids are read-only).</summary>
        private void WireEnterToOpen()
        {
            foreach (var (grid, open) in new (DataGrid, Action)[]
            {
                (ItemsDataGrid, OpenItemsDataGridSelection), (AnalysisGrid, OpenAnalysisGridSelection), (FarmingGrid, OpenFarmingGridSelection),
                (LedgerGrid, OpenLedgerGridSelection), (AlertsGrid, OpenAlertsGridSelection),
            })
            {
                grid.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && grid.SelectedItem != null)
                    {
                        open();
                        e.Handled = true;
                    }
                };
            }
        }

        private void SetupLogging()
        {
            try
            {
                var factory = LoggerFactory.Create(b => b
                    .SetMinimumLevel(LogLevel.Information)
                    .AddProvider(new FileLoggerProvider(FileLoggerProvider.DefaultDirectory)));
                _logger = factory.CreateLogger("AnotherViewer");
                _logger.LogInformation("AnotherViewer started");
            }
            catch (Exception ex)
            {
                // If we can't set up logging, continue without it
                MessageBox.Show($"Warning: Could not initialize logging: {ex.Message}", "Warning",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.SortPath):
                case nameof(MainViewModel.SortDescending):
                case nameof(MainViewModel.FilteredItems):
                    // The grid re-binds on every filter; keep the sort arrow in step with the active sort
                    foreach (var column in ItemsDataGrid.Columns)
                        column.SortDirection = column.SortMemberPath == _vm.SortPath
                            ? (_vm.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending)
                            : null;
                    break;
                case nameof(MainViewModel.SelectedItem):
                    if (_vm.SelectedItem != null)
                        ItemsDataGrid.ScrollIntoView(_vm.SelectedItem);
                    break;
            }
        }

        private void RedrawPlot()
        {
            var d = _vm.Detail;
            HistoryPlot.Model = HistoryPlotBuilder.Build(d.ChartSeries, d.ChartTitle, d.SelectedTimeframe, d.ShowBands, d.ShowTypicalRange, d.Forecast);
        }

        private void RedrawWealthPlot() =>
            WealthPlot.Model = WealthPlotBuilder.Build(_vm.Ledger.GoldSeries, _vm.Ledger.NetWorth);

        private void LedgerGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            if (!_vm.Ledger.SortBy(e.Column.SortMemberPath))
                return;
            e.Handled = true;
        }

        private void LedgerGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (IsOnRow(e)) OpenLedgerGridSelection();
        }

        private void OpenLedgerGridSelection()
        {
            if (LedgerGrid.SelectedItem is AnotherViewer.Core.Ledger.LedgerItemRow row && _vm.ShowLedgerItem(row))
                _vm.ShowView(AppView.Details);
        }

        // Numeric columns sort through the view model so the order survives reloads and searches
        private void ItemsDataGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            if (_vm.SortBy(e.Column.SortMemberPath))
                e.Handled = true;
        }

        private void ItemsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            _vm.SetSelectedRows(ItemsDataGrid.SelectedItems.OfType<AnotherViewer.Core.Models.ItemRow>());

        private void AnalysisGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            _vm.Analysis.SetSelectedRows(AnalysisGrid.SelectedItems.OfType<AnotherViewer.Core.Analysis.ItemAnalysis>());

        private void AddToShoppingList_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.Crafting.SelectedRecipe is { } recipe && int.TryParse(ShoppingCraftsBox.Text.Trim(), out int crafts) && crafts > 0)
                _vm.Crafting.AddToShoppingList(recipe, crafts);
        }

        private void RemoveShoppingEntry_Click(object sender, RoutedEventArgs e)
        {
            if (((FrameworkElement)sender).Tag is AnotherViewer.Core.ShoppingEntry entry)
                _vm.Crafting.RemoveFromShoppingList(entry);
        }

        private void ClearShopping_Click(object sender, RoutedEventArgs e) => _vm.Crafting.ClearShoppingList();

        private void CopyShopping_Click(object sender, RoutedEventArgs e) => _vm.Crafting.CopyShoppingSearch();

        private void CraftingGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            _vm.Crafting.SetSelectedRows(CraftingGrid.SelectedItems.OfType<AnotherViewer.Core.Crafting.CraftResult>());

        private void WatchlistGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            _vm.Watchlist.SetSelectedRows(WatchlistGrid.SelectedItems.OfType<AnotherViewer.Core.ViewModels.WatchRowViewModel>());

        private void ItemsDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (IsOnRow(e)) OpenItemsDataGridSelection();
        }

        private void OpenItemsDataGridSelection()
        {
            if (ItemsDataGrid.SelectedItem != null)
                _vm.ShowView(AppView.Details);
        }

        private void AnalysisGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            if (!_vm.Analysis.SortBy(e.Column.SortMemberPath))
                return;
            e.Handled = true;
        }

        private void FarmingGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            _vm.Farming.SetSelectedRows(FarmingGrid.SelectedItems.OfType<AnotherViewer.Core.Farming.FarmRow>());

        private void FarmingGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            if (!_vm.Farming.SortBy(e.Column.SortMemberPath))
                return;
            e.Handled = true;
        }

        private void FarmingGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (IsOnRow(e)) OpenFarmingGridSelection();
        }

        private void OpenFarmingGridSelection()
        {
            if (FarmingGrid.SelectedItem is AnotherViewer.Core.Farming.FarmRow row)
            {
                _vm.ShowItem(row.Item);
                _vm.ShowView(AppView.Details);
            }
        }

        private void CraftingGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            if (!_vm.Crafting.SortBy(e.Column.SortMemberPath))
                return;
            e.Handled = true;
        }

        private void AnalysisGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (IsOnRow(e)) OpenAnalysisGridSelection();
        }

        private void OpenAnalysisGridSelection()
        {
            if (AnalysisGrid.SelectedItem is AnotherViewer.Core.Analysis.ItemAnalysis row)
            {
                _vm.ShowItem(row.Item);
                _vm.ShowView(AppView.Details);
            }
        }

        private void ExitMenuItem_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

        private async void CheckForUpdatesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var updates = _vm.Updates;
            if (updates == null) return;
            await updates.CheckAsync(true);
            if (updates.State == UpdateState.Idle && updates.StatusMessage.Length > 0)
                MessageBox.Show(this, updates.StatusMessage, "Check for updates", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void UninstallMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (!InstallLayout.TryResolve(AppContext.BaseDirectory, out var appDir, out _))
                return;
            var root = Path.GetDirectoryName(appDir)!;
            var installer = new Installer(new WindowsInstallSystem(), _logger, root);
            var dialog = new UninstallDialog(installer.UninstallTargets) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;
            installer.UninstallExceptRoot(dialog.IncludeData);
            // a running exe cannot delete its own folder: a hidden helper waits for this process, then removes it
            string Q(string path) => path.Replace("'", "''");
            var command = $"Wait-Process -Id {Environment.ProcessId} -ErrorAction SilentlyContinue; Remove-Item -LiteralPath '{Q(root)}' -Recurse -Force";
            if (dialog.IncludeData)
                command += $"; Remove-Item -LiteralPath '{Q(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TsmViewer"))}' -Recurse -Force";
            try
            {
                Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"{command}\"")
                {
                    CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath(),
                });
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Could not start the uninstall helper");
                MessageBox.Show(this, "Shortcuts and the collector task are removed, but the folder could not be deleted automatically. Delete it yourself:\n" + root,
                    "Uninstall", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            Application.Current.Shutdown();
        }

        private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show($"AnotherViewer\nVersion {AppVersion.Current}\n\nThis application helps view and analyze TSM auction data.", "About",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
