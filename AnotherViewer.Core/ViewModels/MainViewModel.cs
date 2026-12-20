using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Ledger;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Export;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>
    /// State and behaviour of the main window: loading (with queued reloads), realm/search/sort,
    /// status texts, file watching and the commands behind the menu and buttons.
    /// </summary>
    public sealed class MainViewModel : ObservableObject, IDisposable
    {
        private readonly IItemDataLoader _loader;
        private readonly IUserDialogs _dialogs;
        private readonly ILogger? _logger;
        private readonly Debouncer _searchDebounce;
        private readonly Debouncer _watchDebounce;

        private List<ItemRow> _all = new();
        private List<Dataset> _datasets = new();
        private int _skippedRows;
        private string? _currentFilePath;
        private bool _isLoading;
        private bool _reloadRequested;
        private string? _pendingPath;
        private bool _pendingInteractive;
        private bool _suppressRealm;
        private FileSystemWatcher? _watcher;

        private IReadOnlyList<ItemRow> _filteredItems = Array.Empty<ItemRow>();
        private IReadOnlyList<string> _realms = Array.Empty<string>();
        private string? _selectedRealm;
        private IReadOnlyList<ClassChoice> _classChoices = new[] { ClassChoice.All };
        private ClassChoice _selectedClass = ClassChoice.All;
        private string _searchText = string.Empty;
        private int _selectedViewIndex;
        private bool _sidebarCollapsed;
        private ItemRow? _selectedItem;
        private string _statusText = "Ready";
        private string _bottomStatusText = "Ready";
        private string _statusToolTip = string.Empty;
        private bool _isStale;
        private readonly ICollectorProbe _collectorProbe;
        private readonly IShellActions _shell;
        private long _newestRealmData;
        private string _dataAgeText = string.Empty;
        private bool _collectorRunning;
        private string? _sortPath;
        private bool _sortDescending;

        private readonly SettingsManager _settings;
        private readonly RuleRunner? _rules;
        private readonly LedgerSync? _ledger;
        private string? _evaluatedSignature;
        private DateTime _loadedWriteTime;

        // What the current FilteredItems were computed from, so typing more of a search can filter them instead of everything
        private (List<ItemRow> all, string? realm, int? classId, string? sort, bool descending, string text)? _filterBasis;

        public MainViewModel(IItemDataLoader loader, IUserDialogs dialogs, HistoryStore? store, ILogger? logger = null,
            TimeSpan? searchDelay = null, TimeSpan? watchDelay = null, ICollectorProbe? collectorProbe = null, IShellActions? shell = null, IAnalysisViewStore? analysisViewStore = null, SettingsManager? settings = null, UpdateViewModel? updates = null, IItemsViewStore? itemsViewStore = null)
        {
            _settings = settings ?? new SettingsManager(null);
            _loader = loader;
            _shell = shell ?? new NoShellActions();
            _collectorProbe = collectorProbe ?? new MutexCollectorProbe();
            _dialogs = dialogs;
            _logger = logger;
            Detail = new ItemDetailViewModel(store, dialogs, logger);
            Palette = new CommandPaletteViewModel(this);
            Detail.PersonalRows = key => Ledger.DescribeItem(key);
            DataHealth = new DataHealthViewModel(store, _settings, dialogs, logger);
            ShowDataHealthCommand = new RelayCommand(() => DataHealthRequested?.Invoke());
            Analysis = new AnalysisViewModel(store, logger, viewStore: analysisViewStore, dialogs: dialogs);
            Crafting = new CraftingViewModel(_settings, store, logger, shell: _shell);
            Farming = new FarmingViewModel(_settings, store, logger);
            // the sync must exist before the Ledger tab is built, or the tab never sees what the sync already parsed
            _rules = store == null ? null : new RuleRunner(store, logger);
            _ledger = store == null ? null : new LedgerSync(store, _settings, logger);
            Ledger = new LedgerViewModel(store, _settings, logger, sync: _ledger);
            Watchlist = new WatchlistViewModel(store, logger);
            Alerts = new AlertsViewModel(store, logger);
            Updates = updates;
            NavItems = new[]
            {
                new NavItem(AppView.Items, "Items", "\uE8FD"),
                new NavItem(AppView.Analysis, "Analysis", "\uE9D9"),
                new NavItem(AppView.Crafting, "Crafting", "\uE90F"),
                new NavItem(AppView.Farming, "Farming", "\uE707"),
                new NavItem(AppView.Watchlist, "Watchlist", "\uE7B3"),
                new NavItem(AppView.Ledger, "Ledger", "\uE8C7"),
                new NavItem(AppView.Alerts, "Alerts", "\uEA8F"),
                new NavItem(AppView.Details, "Details", "\uE946"),
            };
            _selectedViewIndex = RestoreViewIndex(_settings.Current.LastView);
            _sidebarCollapsed = _settings.Current.SidebarCollapsed;
            SelectViewCommand = new RelayCommand<string>(n => { if (int.TryParse(n, out var number)) SelectedViewIndex = number - 1; });
            OpenPaletteCommand = new RelayCommand(() => Palette.Open());
            ToggleSidebarCommand = new RelayCommand(() => IsSidebarCollapsed = !IsSidebarCollapsed);
            Watchlist.Rows.CollectionChanged += (_, _) => UpdateNavBadges();
            Alerts.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AlertsViewModel.UnreadCount)) UpdateNavBadges(); };
            UpdateNavBadges();
            CopyItemNameCommand = new RelayCommand<ItemRow>(
                item => { var row = item ?? _selectedItem; if (row != null) _shell.CopyText(row.Name); },
                item => (item ?? _selectedItem) != null);
            CopyItemLinkCommand = new RelayCommand<ItemRow>(
                item => { var url = ItemLinks.WowheadUrl((item ?? _selectedItem)?.ItemKey); if (url != null) _shell.CopyText(url); },
                item => ItemLinks.WowheadUrl((item ?? _selectedItem)?.ItemKey) != null);
            OpenOnWowheadCommand = new RelayCommand<ItemRow>(
                item => { var url = ItemLinks.WowheadUrl((item ?? _selectedItem)?.ItemKey); if (url != null) _shell.OpenUrl(url); },
                item => ItemLinks.WowheadUrl((item ?? _selectedItem)?.ItemKey) != null);
            AddToWatchlistCommand = new RelayCommand<ItemRow>(item => Watchlist.Add(item ?? _selectedItem!), item => (item ?? _selectedItem) != null);
            CopyTsmGroupCommand = new RelayCommand<object>(row => CopyTsm(row, shopping: false), IsTsmExportRow);
            CopyTsmShoppingCommand = new RelayCommand<object>(row => CopyTsm(row, shopping: true), IsTsmExportRow);

            _searchDebounce = new Debouncer(searchDelay ?? TimeSpan.FromMilliseconds(250), ApplyFilter);
            ItemColumnChoices = ItemsViews.Columns.Select(c => new ColumnChoice(c.Id, c.Header, OnItemColumnToggled)).ToList();
            ItemViews = new ItemsViewManager(itemsViewStore ?? new MemoryItemsViewStore(), dialogs, logger, CurrentItemsSetup, ApplyItemsView);
            ItemViews.ApplySelected();
            _watchDebounce = new Debouncer(watchDelay ?? TimeSpan.FromSeconds(1), () => _ = LoadAsync(_currentFilePath, interactive: false));

            RefreshCommand = new AsyncRelayCommand(RefreshAsync);
            OpenCommand = new AsyncRelayCommand(OpenAsync);
            ExportItemsCommand = new RelayCommand(ExportItems);
            ExportAnalysisCommand = new RelayCommand(ExportAnalysis);
            ExportFarmingCommand = new RelayCommand(() => ExportTable("tsm_farming.csv", "farming", Farming.SelectedRows, Farming.Rows, FarmingCsv.Write));
            ExportCraftingCommand = new RelayCommand(() => ExportTable("tsm_crafting.csv", "crafting", Crafting.SelectedRows, Crafting.Rows, CraftingCsv.Write));
            SettingsCommand = new AsyncRelayCommand(OpenSettingsAsync);
        }

        public ItemDetailViewModel Detail { get; }
        public CommandPaletteViewModel Palette { get; }

        // ---------- Items tab: saved views ----------

        /// <summary>The Items tab's saved-view drop-down (search, class, sort and columns under a name).</summary>
        public ItemsViewManager ItemViews { get; }

        /// <summary>The Columns menu of the Items tab.</summary>
        public IReadOnlyList<ColumnChoice> ItemColumnChoices { get; }

        /// <summary>Ids of the Items grid columns that are hidden.</summary>
        public IReadOnlySet<string> HiddenItemColumns => _hiddenItemColumns;

        /// <summary>Raised when the set of hidden Items columns changed (the window shows or hides the grid columns).</summary>
        public event EventHandler? ItemColumnsChanged;

        private readonly HashSet<string> _hiddenItemColumns = new(StringComparer.Ordinal);

        private ItemsView CurrentItemsSetup(string name) => new(
            name, _searchText.Trim(), _selectedClass.Id, _sortPath, _sortDescending,
            ItemsViews.Columns.Where(c => _hiddenItemColumns.Contains(c.Id)).Select(c => c.Id).ToList());

        private void OnItemColumnToggled(string id, bool visible)
        {
            if (visible) _hiddenItemColumns.Remove(id); else _hiddenItemColumns.Add(id);
            ItemColumnsChanged?.Invoke(this, EventArgs.Empty);
            ItemViews.NotifySetupChanged();
        }

        private void ApplyItemsView(ItemsView view)
        {
            _searchText = view.SearchText ?? string.Empty;
            _sortPath = view.SortPath;
            _sortDescending = view.SortDescending;
            _selectedClass = _classChoices.FirstOrDefault(c => c.Id == view.ClassId)
                             ?? (view.ClassId is int classId ? new ClassChoice(classId, ItemClasses.NameOf(classId)) : ClassChoice.All);

            _hiddenItemColumns.Clear();
            foreach (var id in view.HiddenColumns ?? Array.Empty<string>())
                if (ItemsViews.IsKnownColumn(id)) _hiddenItemColumns.Add(id);
            foreach (var choice in ItemColumnChoices)
                choice.SetVisibleQuietly(!_hiddenItemColumns.Contains(choice.Id));

            OnPropertyChanged(nameof(SearchText));
            OnPropertyChanged(nameof(SelectedClass));
            OnPropertyChanged(nameof(SortPath));
            OnPropertyChanged(nameof(SortDescending));
            ItemColumnsChanged?.Invoke(this, EventArgs.Empty);
            if (_all.Count > 0) ApplyFilter();   // before the first load there is nothing to filter, and LoadAsync filters anyway
        }
        public AnalysisViewModel Analysis { get; }
        public CraftingViewModel Crafting { get; }
        public FarmingViewModel Farming { get; }
        public LedgerViewModel Ledger { get; }
        public WatchlistViewModel Watchlist { get; }
        public AlertsViewModel Alerts { get; }

        /// <summary>The update banner and checks; null when no updater is attached (tests).</summary>
        public UpdateViewModel? Updates { get; }
        public IRelayCommand<ItemRow> CopyItemNameCommand { get; }
        public IRelayCommand<ItemRow> CopyItemLinkCommand { get; }
        public IRelayCommand<ItemRow> OpenOnWowheadCommand { get; }

        /// <summary>Watches the given item (or the selected one when no parameter is passed).</summary>
        public IRelayCommand<ItemRow> AddToWatchlistCommand { get; }

        /// <summary>Copies the selected rows of the right-clicked grid as a TSM group import string. The parameter is the clicked row.</summary>
        public IRelayCommand<object> CopyTsmGroupCommand { get; }

        /// <summary>Copies the selected rows of the right-clicked grid as a TSM shopping search with a max price per item.</summary>
        public IRelayCommand<object> CopyTsmShoppingCommand { get; }

        public IAsyncRelayCommand RefreshCommand { get; }
        public IAsyncRelayCommand OpenCommand { get; }
        public IRelayCommand ExportItemsCommand { get; }
        public IRelayCommand ExportAnalysisCommand { get; }
        public IRelayCommand ExportFarmingCommand { get; }
        public IRelayCommand ExportCraftingCommand { get; }
        public IAsyncRelayCommand SettingsCommand { get; }

        public IReadOnlyList<ItemRow> FilteredItems { get => _filteredItems; private set => SetProperty(ref _filteredItems, value); }
        public IReadOnlyList<string> Realms { get => _realms; private set => SetProperty(ref _realms, value); }
        public string? CurrentFilePath => _currentFilePath;
        public bool IsLoading => _isLoading;

        public string? SelectedRealm
        {
            get => _selectedRealm;
            set
            {
                if (_suppressRealm || value == null) return;   // the combo box clears its selection while the list is replaced
                if (SetProperty(ref _selectedRealm, value))
                {
                    ApplyFilter();
                    RefreshAnalysis();
                }
            }
        }

        /// <summary>True when any loaded item has quality/class data (the class filter is only useful then).</summary>
        public bool HasMeta => _classChoices.Count > 1;

        public IReadOnlyList<ClassChoice> ClassChoices { get => _classChoices; private set { if (SetProperty(ref _classChoices, value)) OnPropertyChanged(nameof(HasMeta)); } }

        public ClassChoice? SelectedClass
        {
            get => _selectedClass;
            set
            {
                if (value == null || !SetProperty(ref _selectedClass, value)) return;   // the combo box clears its selection while the list is replaced
                ApplyFilter();
                ItemViews.NotifySetupChanged();
            }
        }

        /// <summary>
        /// The text of the left panel's search box: it reads and writes the search of the view that is open (each view keeps its
        /// own text). Views without a search (Watchlist, Alerts, Details) show an empty box and ignore typing.
        /// </summary>
        public string SearchText
        {
            get => SelectedView switch
            {
                AppView.Items => _searchText,
                AppView.Analysis => Analysis.SearchText,
                AppView.Crafting => Crafting.SearchText,
                AppView.Farming => Farming.SearchText,
                AppView.Ledger => Ledger.SearchText,
                _ => string.Empty,
            };
            set
            {
                switch (SelectedView)
                {
                    case AppView.Items:
                        if (SetProperty(ref _searchText, value ?? string.Empty)) { _searchDebounce.Trigger(); ItemViews.NotifySetupChanged(); }
                        break;
                    case AppView.Analysis: Analysis.SearchText = value ?? string.Empty; break;
                    case AppView.Crafting: Crafting.SearchText = value ?? string.Empty; break;
                    case AppView.Farming: Farming.SearchText = value ?? string.Empty; break;
                    case AppView.Ledger: Ledger.SearchText = value ?? string.Empty; break;
                }
            }
        }

        /// <summary>False in the views that have nothing to search.</summary>
        public bool SearchEnabled => SelectedView is AppView.Items or AppView.Analysis or AppView.Crafting or AppView.Farming or AppView.Ledger;

        /// <summary>The line under the search box: what the open view searches in.</summary>
        public string SearchHint => SelectedView switch
        {
            AppView.Items => "Name or item ID  (Ctrl+F)",
            AppView.Analysis => "Item name or ID  (Ctrl+F)",
            AppView.Crafting => "Recipe, product or material  (Ctrl+F)",
            AppView.Farming => "Item name or ID  (Ctrl+F)",
            AppView.Ledger => "Item name or ID  (Ctrl+F)",
            _ => "This view has no search",
        };

        // ---------- left panel: view list ----------

        /// <summary>The views in the order of the left panel.</summary>
        public IReadOnlyList<NavItem> NavItems { get; }

        public IRelayCommand<string> SelectViewCommand { get; }
        public IRelayCommand OpenPaletteCommand { get; }

        /// <summary>The "Data health" window's state: history size, gaps, thinning and the backup button.</summary>
        public DataHealthViewModel DataHealth { get; }

        public IRelayCommand ShowDataHealthCommand { get; }

        /// <summary>Raised when the Data health window should open (menu or command palette); the window shows <see cref="DataHealth"/>.</summary>
        public event Action? DataHealthRequested;
        public IRelayCommand ToggleSidebarCommand { get; }

        /// <summary>Index into <see cref="NavItems"/> of the open view; the window's tab control follows it.</summary>
        public int SelectedViewIndex
        {
            get => _selectedViewIndex;
            set
            {
                if (value < 0 || value >= NavItems.Count || !SetProperty(ref _selectedViewIndex, value)) return;   // the list clears its selection while rebuilding
                OnPropertyChanged(nameof(SelectedView));
                OnPropertyChanged(nameof(SearchText));
                OnPropertyChanged(nameof(SearchEnabled));
                OnPropertyChanged(nameof(SearchHint));
                _settings.Current.LastView = SelectedView.ToString();
                _settings.Save();
            }
        }

        public AppView SelectedView => NavItems[_selectedViewIndex].View;

        /// <summary>The left panel is folded to icons only.</summary>
        public bool IsSidebarCollapsed
        {
            get => _sidebarCollapsed;
            set
            {
                if (!SetProperty(ref _sidebarCollapsed, value)) return;
                _settings.Current.SidebarCollapsed = value;
                _settings.Save();
            }
        }

        /// <summary>Opens a view from code (alerts and grid double-clicks jump to Details).</summary>
        public void ShowView(AppView view) => SelectedViewIndex = (int)view;

        private void UpdateNavBadges()
        {
            NavItems[(int)AppView.Watchlist].Badge = Watchlist.Rows.Count > 0 ? Watchlist.Rows.Count.ToString() : string.Empty;
            NavItems[(int)AppView.Alerts].Badge = Alerts.UnreadCount > 0 ? $"{Alerts.UnreadCount} new" : string.Empty;
            NavItems[(int)AppView.Details].Badge = _selectedItem?.Name ?? string.Empty;
        }

        private static int RestoreViewIndex(string? name) =>
            Enum.TryParse<AppView>(name, out var view) && view != AppView.Details ? (int)view : (int)AppView.Items;   // Details is empty without a chosen item

        public ItemRow? SelectedItem
        {
            get => _selectedItem;
            set
            {
                // The grid clears its selection whenever the list is replaced; keep the last item (and its details) then
                if (value == null || !SetProperty(ref _selectedItem, value)) return;
                Detail.Show(value, Analysis.DisenchantFor(value));
                Detail.SetModelForecast(Analysis.ModelReturnFor(value), Analysis.ModelHorizonHours);
                AddToWatchlistCommand.NotifyCanExecuteChanged();
                UpdateNavBadges();
            }
        }

        public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }
        public string BottomStatusText { get => _bottomStatusText; private set => SetProperty(ref _bottomStatusText, value); }
        public string StatusToolTip { get => _statusToolTip; private set => SetProperty(ref _statusToolTip, value); }
        public bool IsStale { get => _isStale; private set => SetProperty(ref _isStale, value); }
        /// <summary>"Data is 5 h old" for the selected realm; empty until data is loaded.</summary>
        public string DataAgeText { get => _dataAgeText; private set => SetProperty(ref _dataAgeText, value); }
        public bool CollectorRunning { get => _collectorRunning; private set { if (SetProperty(ref _collectorRunning, value)) OnPropertyChanged(nameof(CollectorText)); } }
        public string CollectorText => _collectorRunning ? "Collector running" : "Collector not running";

        /// <summary>Re-evaluates the data age and the collector state (called after loads and by a timer in the window).</summary>
        public void RefreshStatusIndicators()
        {
            var now = DateTimeOffset.UtcNow;
            DataAgeText = DataAge.Describe(_newestRealmData, now);
            IsStale = DataAge.IsStale(_newestRealmData, now);
            CollectorRunning = _collectorProbe.IsRunning();
        }

        public string? SortPath => _sortPath;
        public bool SortDescending => _sortDescending;

        /// <summary>Clicking a column header: same column toggles the direction, a new one sorts ascending.</summary>
        public bool SortBy(string path)
        {
            if (!ItemSort.CanSort(path)) return false;
            _sortDescending = _sortPath == path && !_sortDescending;
            _sortPath = path;
            OnPropertyChanged(nameof(SortPath));
            OnPropertyChanged(nameof(SortDescending));
            ApplyFilter();
            ItemViews.NotifySetupChanged();
            return true;
        }

        // ---------- loading ----------

        /// <summary>Loads the file from settings or auto-detection (asking if several are found).</summary>
        public async Task InitializeAsync()
        {
            try
            {
                StatusText = "Loading data...";

                string? path = _settings.Current.TsmAppDataPath;
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    var candidates = PathLocator.FindAllAppDataFiles(_logger);
                    path = candidates.Count switch
                    {
                        0 => null,
                        1 => candidates[0],
                        _ => _dialogs.ChooseFile(candidates)
                    };

                    if (path != null)
                    {
                        _settings.Current.TsmAppDataPath = path;
                        _settings.Save();
                    }
                }

                if (!string.IsNullOrEmpty(path))
                    await LoadAsync(path, interactive: true);
                else
                {
                    StatusText = "No TSM data file found. Use File > Open or Settings to choose AppData.lua.";
                    _logger?.LogWarning("No TSM data file found");
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error loading default data");
                StatusText = $"Error loading data: {ex.Message}";
            }
        }

        private Task RefreshAsync() =>
            string.IsNullOrEmpty(_currentFilePath) ? InitializeAsync() : LoadAsync(_currentFilePath, interactive: true);

        private Task OpenAsync()
        {
            var path = _dialogs.PickOpenFile("TSM AppData files (*.lua)|*.lua|All files (*.*)|*.*");
            return path == null ? Task.CompletedTask : LoadAsync(path, interactive: true);
        }

        private Task OpenSettingsAsync()
        {
            if (!_dialogs.ShowSettings())
                return Task.CompletedTask;

            var configured = _settings.Current.TsmAppDataPath;
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
                return LoadAsync(configured, interactive: true);
            return string.IsNullOrEmpty(_currentFilePath) ? Task.CompletedTask : LoadAsync(_currentFilePath, interactive: true);
        }

        /// <summary>
        /// Parses and builds off the UI thread, then swaps the results in while keeping search text,
        /// realm, sort and the selected item. A request that arrives mid-load is queued, not dropped.
        /// </summary>
        public async Task LoadAsync(string? filePath, bool interactive)
        {
            if (string.IsNullOrEmpty(filePath))
                return;

            if (_isLoading)
            {
                // remember which file was asked for: File > Open or a new path in Settings must not be lost to a running load
                _reloadRequested = true;
                _pendingPath = filePath;
                _pendingInteractive |= interactive;
                return;
            }
            _isLoading = true;
            OnPropertyChanged(nameof(IsLoading));

            try
            {
                BottomStatusText = "Loading data...";
                // taken before reading, so a write during the load still counts as a change for CheckForMissedChanges
                _loadedWriteTime = LastWriteTime(filePath);
                var result = await _loader.LoadAsync(filePath);

                var previous = (_selectedItem?.ItemKey, _selectedItem?.Scope);

                _all = result.Items;
                _datasets = result.Parse.Datasets;
                _skippedRows = result.Parse.SkippedRowCount;
                _currentFilePath = filePath;

                PopulateRealms(result.Items);
                RefreshClassChoices(result.Items);
                ApplyFilter();
                RefreshAnalysis();
                var rowsByItem = new Dictionary<(string, string), ItemRow>();
                foreach (var item in _all)
                    rowsByItem.TryAdd((item.Scope, item.ItemKey), item);
                Watchlist.Reload((scope, key) => rowsByItem.TryGetValue((scope, key), out var row) ? row.Name : null);
                await EvaluateAlertsWithoutCollectorAsync();
                await ImportLedgerWithoutCollectorAsync();
                await Alerts.RefreshAsync();

                if (previous.ItemKey != null)
                {
                    var match = _filteredItems.FirstOrDefault(i => i.ItemKey == previous.ItemKey && i.Scope == previous.Scope);
                    if (match != null)
                    {
                        _selectedItem = null;      // the new row object must refresh the detail values
                        SelectedItem = match;
                    }
                }

                StatusText = "Ready";
                ArmWatcher();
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
                BottomStatusText = message.Replace("\n", " ");
                // a locked file is retried by CheckForMissedChanges; without this it waits for TSM's next write
                if (ex is IOException and not FileNotFoundException and not DirectoryNotFoundException)
                    _loadedWriteTime = default;
                // Automatic refreshes often hit a half-written file; only interrupt for user-triggered loads
                if (interactive)
                    _dialogs.Warning(message, "AnotherViewer");
            }
            finally
            {
                _isLoading = false;
                OnPropertyChanged(nameof(IsLoading));
                if (_reloadRequested)
                {
                    var next = _pendingPath ?? _currentFilePath ?? filePath;
                    var nextInteractive = _pendingInteractive;
                    _reloadRequested = false;
                    _pendingPath = null;
                    _pendingInteractive = false;
                    _ = LoadAsync(next, nextInteractive);
                }
            }
        }

        /// <summary>
        /// The collector checks the alert rules after every snapshot. When it is not running, the viewer does it for the
        /// snapshots it loads itself, so the watchlist still works while the viewer is open. Each snapshot is checked once.
        /// </summary>
        private async Task EvaluateAlertsWithoutCollectorAsync()
        {
            if (_rules == null || _collectorProbe.IsRunning())
                return;
            var datasets = _datasets.Where(d => d.Tag != "APP_INFO").ToList();
            var signature = string.Join(";", datasets
                .OrderBy(d => d.Tag, StringComparer.Ordinal).ThenBy(d => d.Scope, StringComparer.Ordinal)
                .Select(d => $"{d.Tag}|{d.Scope}|{d.DownloadTime}"));
            if (datasets.Count == 0 || signature == _evaluatedSignature)
                return;
            _evaluatedSignature = signature;
            var rows = _all;
            var alerts = await Task.Run(() => _rules.Run(datasets, rows));
            if (alerts.Count > 0)
                _logger?.LogInformation("No collector running: the viewer raised {Count} alerts", alerts.Count);
        }

        /// <summary>The collector imports the TSM ledger whenever the file changes; without one the viewer does it on load.</summary>
        private async Task ImportLedgerWithoutCollectorAsync()
        {
            if (_ledger == null || _collectorProbe.IsRunning())
                return;
            var appData = _currentFilePath;
            var imported = await Task.Run(() => _ledger.ImportIfChanged(appData));
            if (imported != null)
                RefreshLedger();
        }

        /// <summary>
        /// Safety net for the file watcher (called by a timer): reloads when the file changed without an event arriving,
        /// e.g. after the watcher stopped on a buffer overflow or a drive that came back, and re-arms a missing watcher.
        /// </summary>
        public void CheckForMissedChanges()
        {
            var path = _currentFilePath;
            if (string.IsNullOrEmpty(path) || _isLoading)
                return;
            if (_watcher == null)
                ArmWatcher();
            var stamp = LastWriteTime(path);
            if (stamp != default && stamp != _loadedWriteTime)
            {
                _logger?.LogInformation("Data file changed without a watcher event; reloading");
                _ = LoadAsync(path, interactive: false);
            }
        }

        private static DateTime LastWriteTime(string path)
        {
            try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return default; }
        }

        /// <summary>Rebuilds the class drop-down from the loaded items and keeps the selected class if it still exists.</summary>
        private void RefreshClassChoices(List<ItemRow> items)
        {
            var choices = ClassChoice.Build(items.Select(i => i.ClassId));
            var keep = choices.FirstOrDefault(c => c.Id == _selectedClass.Id) ?? ClassChoice.All;
            ClassChoices = choices;
            _selectedClass = keep;
            OnPropertyChanged(nameof(SelectedClass));   // always: the combo box clears its selection when the list is replaced
        }

        private void PopulateRealms(List<ItemRow> items)
        {
            var realms = items.Select(i => i.Scope).Distinct().OrderBy(r => r, StringComparer.Ordinal).ToList();

            _suppressRealm = true;
            try
            {
                Realms = realms;
                var keep = _selectedRealm != null && realms.Contains(_selectedRealm) ? _selectedRealm : realms.FirstOrDefault();
                _selectedRealm = keep;
            }
            finally { _suppressRealm = false; }
            OnPropertyChanged(nameof(SelectedRealm));
        }

        // ---------- filtering, sorting, status ----------

        /// <summary>Re-runs the analysis for the selected realm (not on every search keystroke).</summary>
        private void RefreshAnalysis()
        {
            var realmItems = string.IsNullOrEmpty(_selectedRealm)
                ? _all
                : _all.Where(i => i.Scope == _selectedRealm).ToList();
            Analysis.AppDataPath = _currentFilePath;
            _ = Analysis.UpdateAsync(realmItems, _selectedRealm);
            _ = Crafting.UpdateAsync(realmItems, _selectedRealm);
            _ = Farming.UpdateAsync(realmItems, _selectedRealm);
            RefreshLedger();
        }

        /// <summary>Reloads the Ledger tab for the selected realm (also when the tab is opened: the collector may have imported meanwhile).</summary>
        public void RefreshLedger()
        {
            var realmItems = string.IsNullOrEmpty(_selectedRealm)
                ? _all
                : _all.Where(i => i.Scope == _selectedRealm).ToList();
            Ledger.AppDataPath = _currentFilePath;
            Crafting.AppDataPath = _currentFilePath;
            _ = Ledger.UpdateAsync(realmItems, _selectedRealm);
        }

        /// <summary>Opens the item an alert is about in the detail view (says so in the status bar if it is gone).</summary>
        public void OpenAlert(AlertRecord alert)
        {
            var item = _all.FirstOrDefault(i => i.Scope == alert.Scope && i.ItemKey == alert.ItemKey);
            if (item == null)
            {
                BottomStatusText = "That item is no longer in the loaded data.";
                return;
            }
            SelectedItem = item;
        }

        /// <summary>Opens an item from the analysis table in the detail view.</summary>
        public void ShowItem(ItemRow item) => SelectedItem = item;

        /// <summary>Items of the selected realm whose name contains the text, or whose item ID equals it; at most <paramref name="max"/>.</summary>
        public IReadOnlyList<ItemRow> FindItems(string text, int max)
        {
            text = text.Trim();
            if (text.Length == 0 || max <= 0) return Array.Empty<ItemRow>();
            return _all.Where(i => i.Scope == _selectedRealm
                                   && (i.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                                       || (i.ItemId.HasValue && i.ItemId.Value.ToString() == text)))
                       .Take(max).ToList();
        }

        /// <summary>Shows an item and opens the Details view (command palette).</summary>
        public void OpenItem(ItemRow item)
        {
            SelectedItem = item;
            ShowView(AppView.Details);
        }

        /// <summary>Opens the item of a Ledger row in the detail view; false (and a note in the status bar) when it is not in the loaded data.</summary>
        public bool ShowLedgerItem(AnotherViewer.Core.Ledger.LedgerItemRow row)
        {
            var item = _all.FirstOrDefault(i => i.Scope == _selectedRealm && i.ItemKey == row.ItemKey);
            if (item == null)
            {
                BottomStatusText = "That item is not in the loaded data.";
                return false;
            }
            SelectedItem = item;
            return true;
        }

        public void ApplyFilter()
        {
            var text = _searchText.Trim();
            bool sortable = ItemSort.CanSort(_sortPath);
            var basis = (_all, _selectedRealm, _selectedClass.Id, sortable ? _sortPath : null, _sortDescending, text);

            // Typing more of the same search only narrows the result: filter the rows already shown (they are already
            // in order) instead of filtering and sorting everything again
            if (text.Length > 0 && _filterBasis is { } prev
                && ReferenceEquals(prev.all, _all) && prev.realm == _selectedRealm && prev.classId == _selectedClass.Id
                && prev.sort == basis.Item4 && prev.descending == _sortDescending
                && text.Contains(prev.text, StringComparison.OrdinalIgnoreCase))
            {
                FilteredItems = _filteredItems.Where(i => Matches(i, text)).ToList();
                _filterBasis = basis;
                UpdateStatus();
                return;
            }

            IEnumerable<ItemRow> source = _all;

            if (!string.IsNullOrEmpty(_selectedRealm))
                source = source.Where(i => i.Scope == _selectedRealm);

            if (_selectedClass.Id is int classId)
                source = source.Where(i => i.ClassId == classId);

            if (text.Length > 0)
                source = source.Where(i => Matches(i, text));

            FilteredItems = sortable
                ? ItemSort.Sort(source, _sortPath, _sortDescending)
                : source.ToList();
            _filterBasis = basis;
            UpdateStatus();
        }

        /// <summary>Matches the item key (the plain item ID for numeric keys) or the name.</summary>
        private static bool Matches(ItemRow item, string text) =>
            item.ItemKey.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            item.Name.Contains(text, StringComparison.OrdinalIgnoreCase);

        private void UpdateStatus()
        {
            var parts = new List<string> { $"Items: {_filteredItems.Count}", $"Skipped rows: {_skippedRows}" };

            static bool IsRegion(Dataset d) => d.Tag.StartsWith("AUCTIONDB_REGION_", StringComparison.Ordinal);
            static string Newest(IEnumerable<Dataset> sets)
            {
                var t = sets.Where(d => d.DownloadTime > 0).Select(d => d.DownloadTime).DefaultIfEmpty(0).Max();
                return t > 0 ? DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime.ToString("g") : "-";
            }

            var priced = _datasets.Where(d => d.Tag != "APP_INFO").ToList();
            var realm = priced.Where(d => !IsRegion(d) && (string.IsNullOrEmpty(_selectedRealm) || d.Scope == _selectedRealm)).ToList();
            parts.Add($"Realm data: {Newest(realm)}");
            parts.Add($"Region data: {Newest(priced.Where(IsRegion))}");

            BottomStatusText = string.Join("  |  ", parts);
            StatusToolTip = string.Join(Environment.NewLine, _datasets
                .Where(d => d.DownloadTime > 0)
                .Select(d => $"{d.Tag} ({d.Scope}): {DateTimeOffset.FromUnixTimeSeconds(d.DownloadTime).LocalDateTime:g}"));

            // "Data older than 24h" is judged on the selected realm's own datasets
            _newestRealmData = realm.Where(d => d.DownloadTime > 0).Select(d => d.DownloadTime).DefaultIfEmpty(0).Max();
            RefreshStatusIndicators();
        }

        // ---------- export ----------

        private IReadOnlyList<ItemRow> _selectedRows = Array.Empty<ItemRow>();

        /// <summary>The rows highlighted in the Items grid (the window reports its selection here).</summary>
        public void SetSelectedRows(IEnumerable<ItemRow> rows) => _selectedRows = rows.ToList();

        private void ExportItems()
        {
            try
            {
                var path = _dialogs.PickSaveFile("CSV files (*.csv)|*.csv|All files (*.*)|*.*", "tsm_items.csv");
                if (path == null) return;

                // Two or more highlighted rows mean "export these"; otherwise everything shown
                bool selectedOnly = _selectedRows.Count > 1;
                using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
                    ItemsCsv.Write(writer, selectedOnly ? _selectedRows : _filteredItems);
                _dialogs.Info(selectedOnly ? $"Exported {_selectedRows.Count} selected rows." : "Data exported successfully!", "Export Complete");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error during CSV export");
                _dialogs.Error($"Error exporting data: {ex.Message}", "Error");
            }
        }

        private void ExportAnalysis()
        {
            try
            {
                var path = _dialogs.PickSaveFile("CSV files (*.csv)|*.csv|All files (*.*)|*.*", "tsm_analysis.csv");
                if (path == null) return;

                var selected = Analysis.SelectedRows;
                bool selectedOnly = selected.Count > 1;
                int count;
                using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
                    count = AnalysisCsv.Write(writer, selectedOnly ? selected : Analysis.Rows);
                _dialogs.Info(selectedOnly ? $"Exported {count} selected rows." : $"Exported {count} rows.", "Export Complete");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error during analysis CSV export");
                _dialogs.Error($"Error exporting data: {ex.Message}", "Error");
            }
        }

        /// <summary>Exports the highlighted rows (two or more) or else everything shown in a table, after asking for a file.</summary>
        private void ExportTable<T>(string defaultName, string what, IReadOnlyList<T> selected, IReadOnlyList<T> shown,
            Func<TextWriter, IEnumerable<T>, int> write)
        {
            try
            {
                var path = _dialogs.PickSaveFile("CSV files (*.csv)|*.csv|All files (*.*)|*.*", defaultName);
                if (path == null) return;

                bool selectedOnly = selected.Count > 1;
                int count;
                using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
                    count = write(writer, selectedOnly ? selected : shown);
                _dialogs.Info(selectedOnly ? $"Exported {count} selected rows." : $"Exported {count} rows.", "Export Complete");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error during {What} CSV export", what);
                _dialogs.Error($"Error exporting data: {ex.Message}", "Error");
            }
        }

        // ---------- export to TSM ----------

        private static bool IsTsmExportRow(object? row) => row is ItemRow or ItemAnalysis or CraftResult or WatchRowViewModel;

        // The selection when it contains the clicked row, otherwise just the clicked row (as Explorer does)
        private static IReadOnlyList<T> RowsToExport<T>(IReadOnlyList<T> selected, T clicked) where T : class =>
            selected.Any(r => ReferenceEquals(r, clicked)) ? selected : new[] { clicked };

        private void CopyTsm(object? clicked, bool shopping)
        {
            string groupName;
            var items = new List<TsmExportItem>();
            switch (clicked)
            {
                case ItemRow item:
                    groupName = "Items";
                    items.AddRange(RowsToExport(_selectedRows, item).Select(r => new TsmExportItem(r.ItemKey, null)));
                    break;
                case ItemAnalysis analysis:
                    groupName = "Analysis - " + Analysis.SelectedView.Name;
                    items.AddRange(RowsToExport(Analysis.SelectedRows, analysis).Select(r => new TsmExportItem(r.Item.ItemKey, BreakEvenPrice(r))));
                    break;
                case CraftResult craft:
                    var recipes = RowsToExport(Crafting.SelectedRows, craft);
                    groupName = "Crafting - " + recipes[0].Recipe.Name + (recipes.Count > 1 ? $" and {recipes.Count - 1} more" : "");
                    items.AddRange(recipes.SelectMany(r => r.Materials).Select(m => new TsmExportItem(m.ItemId.ToString(), m.UnitPrice)));
                    break;
                case WatchRowViewModel watch:
                    groupName = "Watchlist";
                    items.AddRange(RowsToExport(Watchlist.SelectedRows, watch).Select(r => new TsmExportItem(r.ItemKey, WatchMaxPrice(r))));
                    break;
                default:
                    return;
            }

            int count = TsmExport.CountExportable(items.Select(i => i.ItemKey));
            if (count == 0)
            {
                BottomStatusText = "Nothing to export: the selected rows have no items TSM can import.";
                return;
            }

            _shell.CopyText(shopping ? TsmExport.ShoppingString(items) : TsmExport.GroupString(groupName, items.Select(i => i.ItemKey)));
            BottomStatusText = $"Copied {count} {(count == 1 ? "item" : "items")} as a TSM {(shopping ? "shopping search" : "group")}";
        }

        // Flip break-even: market value (the region's when the realm has none) less the 5% auction cut
        private static long? BreakEvenPrice(ItemAnalysis row)
        {
            long? market = row.MarketValue > 0 ? row.MarketValue : row.RegionMarketValue > 0 ? row.RegionMarketValue : null;
            return market.HasValue ? (long)Math.Floor(market.Value * 0.95) : null;
        }

        private static long? WatchMaxPrice(WatchRowViewModel row) =>
            row.BelowGold.HasValue && row.BelowGold.Value >= 0 ? (long)Math.Round(row.BelowGold.Value * 10000) : null;

        // ---------- file watching ----------

        /// <summary>(Re)arms the watcher for the current file; changes are debounced (default 1 s).</summary>
        private void ArmWatcher()
        {
            try
            {
                _watcher?.Dispose();
                _watcher = null;

                if (_currentFilePath == null)
                    return;

                _watcher = DataFileWatcher.Watch(_currentFilePath, () =>
                {
                    _logger?.LogInformation("TSM data file changed, scheduling refresh");
                    _watchDebounce.Trigger();   // restarts the window on every event
                });
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to setup file watcher");
                StatusText = "Automatic refresh unavailable";
            }
        }

        public void Dispose()
        {
            _watcher?.Dispose();
            _searchDebounce.Dispose();
            _watchDebounce.Dispose();
            Analysis.Dispose();
            Crafting.Dispose();
            Farming.Dispose();
            Ledger.Dispose();
        }
    }
}
