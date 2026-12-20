using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Ledger;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.ViewModels
{
    public enum LedgerPeriod { Last7Days, Last30Days, All }

    /// <summary>Where value sits: a character's gold or one inventory location (Bags, Bank, Mail, Auction), or the warbank. A record, not a tuple, so the grid can bind it.</summary>
    public sealed record LedgerLocationRow(string Character, string Location, long Value);

    /// <summary>
    /// The Ledger tab: per-item profit and loss (Items) and gold and net worth over time (Wealth), read from the ledger
    /// tables of <c>history.db</c> and the characters in TSM's file. Loading happens off the UI thread; changing a filter
    /// only re-filters what was loaded.
    /// </summary>
    public sealed class LedgerViewModel : ObservableObject, IDisposable
    {
        public const string AllCharacters = "All characters";

        private static readonly Dictionary<string, Func<LedgerItemRow, IComparable?>> Keys = new(StringComparer.Ordinal)
        {
            ["Name"] = r => r.Name,
            ["Sold"] = r => r.Sold,
            ["Revenue"] = r => r.Revenue,
            ["Bought"] = r => r.Bought,
            ["Spend"] = r => r.Spend,
            ["NetCash"] = r => r.NetCash,
            ["AvgSell"] = r => r.AvgSell,
            ["AvgBuy"] = r => r.AvgBuy,
            ["SellThroughPercent"] = r => r.SellThroughPercent,
            ["LastSale"] = r => r.LastSale,
            ["Sources"] = r => r.Sources,
            ["EstCraftProfit"] = r => r.EstCraftProfit,
        };

        private readonly HistoryStore? _store;
        private readonly SettingsManager _settings;
        private readonly ILogger? _logger;
        private readonly Func<DateTimeOffset> _clock;
        private readonly LedgerSync? _sync;
        private readonly LedgerStore? _ledger;
        private readonly Debouncer _searchDebounce;

        private int _version;
        private Task _idle = Task.CompletedTask;
        private int _loadCount;

        // what the last load produced; filters work on this
        private IReadOnlyList<LedgerRecord> _records = Array.Empty<LedgerRecord>();
        private IReadOnlySet<string> _own = new HashSet<string>();
        private IReadOnlySet<string> _faction = new HashSet<string>();
        private IReadOnlyDictionary<string, string> _names = new Dictionary<string, string>();
        private IReadOnlyDictionary<int, long>? _craftCost;
        private string _realm = string.Empty;
        private string _fileNote = string.Empty;
        private string _importNote = string.Empty;

        private IReadOnlyList<LedgerItemRow> _rows = Array.Empty<LedgerItemRow>();
        private LedgerTotals _totals = new(0, 0, 0, 0, 0, 0);
        private LedgerPeriod _period = LedgerPeriod.Last30Days;
        private LedgerSourceFilter _sourceFilter = LedgerSourceFilter.All;
        private IReadOnlyList<string> _characters = new[] { AllCharacters };
        private string _selectedCharacter = AllCharacters;
        private string _searchText = string.Empty;
        private string? _sortPath;
        private bool _sortDescending;
        private string _status = "No data loaded yet.";
        private bool _isBusy;
        private IReadOnlyList<(long Time, long Copper)> _goldSeries = Array.Empty<(long, long)>();
        private IReadOnlyList<NetWorthPoint> _netWorth = Array.Empty<NetWorthPoint>();
        private WealthSummary _summary = new(null, null, null, null, null, 0);
        private IReadOnlyList<LedgerLocationRow> _locations = Array.Empty<LedgerLocationRow>();

        public LedgerViewModel(HistoryStore? store, SettingsManager settings, ILogger? logger, Func<DateTimeOffset>? clock = null,
            LedgerSync? sync = null, TimeSpan? searchDelay = null)
        {
            _store = store;
            _settings = settings;
            _logger = logger;
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            _sync = sync;
            _ledger = store == null ? null : new LedgerStore(store);
            _searchDebounce = new Debouncer(searchDelay ?? TimeSpan.FromMilliseconds(200), ApplyFilter);
        }

        /// <summary>The AppData.lua the viewer has loaded; its folder tells where TSM's SavedVariables live. Falls back to the setting.</summary>
        public string? AppDataPath { get; set; }

        /// <summary>Completes when the latest load has finished.</summary>
        public Task Idle => _idle;

        /// <summary>How many times the records were read from the database (filters must not add to it).</summary>
        public int LoadCount => _loadCount;

        public IReadOnlyList<LedgerItemRow> Rows { get => _rows; private set => SetProperty(ref _rows, value); }
        public LedgerTotals Totals { get => _totals; private set => SetProperty(ref _totals, value); }
        public string Status { get => _status; private set => SetProperty(ref _status, value); }
        public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
        public string? SortPath => _sortPath;
        public bool SortDescending => _sortDescending;

        public LedgerPeriod Period { get => _period; set { if (SetProperty(ref _period, value)) ApplyFilter(); } }
        public LedgerSourceFilter SourceFilter { get => _sourceFilter; set { if (SetProperty(ref _sourceFilter, value)) ApplyFilter(); } }
        public IReadOnlyList<string> Characters { get => _characters; private set => SetProperty(ref _characters, value); }
        public string SelectedCharacter
        {
            get => _selectedCharacter;
            set { if (value != null && SetProperty(ref _selectedCharacter, value)) ApplyFilter(); }
        }
        public string SearchText { get => _searchText; set { if (SetProperty(ref _searchText, value ?? string.Empty)) _searchDebounce.Trigger(); } }

        public IReadOnlyList<(long Time, long Copper)> GoldSeries { get => _goldSeries; private set => SetProperty(ref _goldSeries, value); }
        public IReadOnlyList<NetWorthPoint> NetWorth { get => _netWorth; private set => SetProperty(ref _netWorth, value); }
        public WealthSummary Summary { get => _summary; private set => SetProperty(ref _summary, value); }
        public IReadOnlyList<LedgerLocationRow> Locations { get => _locations; private set => SetProperty(ref _locations, value); }

        /// <summary>Reloads the ledger for the selected realm scope (e.g. "Normal-Horde") and re-filters.</summary>
        public Task UpdateAsync(IReadOnlyList<ItemRow> realmItems, string? scope)
        {
            _idle = RunAsync(realmItems, scope ?? string.Empty);
            return _idle;
        }

        private sealed record Loaded(IReadOnlyList<LedgerRecord> Records, HashSet<string> Own, HashSet<string> Faction,
            Dictionary<string, string> Names, IReadOnlyDictionary<int, long> CraftCost, string Realm, string FileNote,
            string ImportNote, IReadOnlyList<(long, long)> GoldSeries, IReadOnlyList<NetWorthPoint> NetWorth,
            IReadOnlyList<LedgerLocationRow> Locations);

        /// <summary>
        /// Your own sales and purchases of one item, from the loaded ledger, as rows for the item's Overview tab: the last sale,
        /// the last purchase and the totals. Empty when the ledger has nothing for it (or is not loaded yet).
        /// </summary>
        public IReadOnlyList<FieldOverviewRow> DescribeItem(string itemKey)
        {
            long lastSaleTime = 0, lastBuyTime = 0, lastSalePrice = 0, lastBuyPrice = 0, revenue = 0, spend = 0;
            int lastSaleQty = 0, lastBuyQty = 0, sold = 0, bought = 0;
            foreach (var r in _records)
            {
                if (r.Kind != LedgerKind.Sale && r.Kind != LedgerKind.Buy)
                    continue;
                if (_own.Contains(r.OtherPlayer))
                    continue;   // between your own characters
                if (!_faction.Contains(r.Player) && _own.Contains(r.Player))
                    continue;   // a character of another faction
                if (!ItemKeys.TryGetItemId(r.ItemString, out int id) || id.ToString(System.Globalization.CultureInfo.InvariantCulture) != itemKey)
                    continue;
                if (r.Kind == LedgerKind.Sale)
                {
                    sold += r.Quantity;
                    revenue += r.Quantity * r.Price;
                    if (r.Time >= lastSaleTime) { lastSaleTime = r.Time; lastSalePrice = r.Price; lastSaleQty = r.Quantity; }
                }
                else
                {
                    bought += r.Quantity;
                    spend += r.Quantity * r.Price;
                    if (r.Time >= lastBuyTime) { lastBuyTime = r.Time; lastBuyPrice = r.Price; lastBuyQty = r.Quantity; }
                }
            }

            var rows = new List<FieldOverviewRow>();
            string When(long time) => DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime.ToString("d");
            if (sold > 0)
            {
                rows.Add(new FieldOverviewRow { Field = "My last sale", CopperValue = lastSalePrice.ToString(),
                    FormattedValue = $"{PriceFormatter.Format(lastSalePrice)} each, {lastSaleQty} on {When(lastSaleTime)}" });
                rows.Add(new FieldOverviewRow { Field = "My sales", CopperValue = revenue.ToString(),
                    FormattedValue = $"{sold} sold for {PriceFormatter.Format(revenue)}" });
            }
            if (bought > 0)
            {
                rows.Add(new FieldOverviewRow { Field = "My last purchase", CopperValue = lastBuyPrice.ToString(),
                    FormattedValue = $"{PriceFormatter.Format(lastBuyPrice)} each, {lastBuyQty} on {When(lastBuyTime)}" });
                rows.Add(new FieldOverviewRow { Field = "My purchases", CopperValue = spend.ToString(),
                    FormattedValue = $"{bought} bought for {PriceFormatter.Format(spend)}" });
            }
            return rows;
        }

        private async Task RunAsync(IReadOnlyList<ItemRow> items, string scope)
        {
            int version = ++_version;
            IsBusy = true;
            try
            {
                var loaded = await Task.Run(() => Load(items, scope));
                if (version != _version)
                    return;   // a newer request superseded this one

                _records = loaded.Records;
                _own = loaded.Own;
                _faction = loaded.Faction;
                _names = loaded.Names;
                _craftCost = loaded.CraftCost;
                _realm = loaded.Realm;
                _fileNote = loaded.FileNote;
                _importNote = loaded.ImportNote;
                Characters = new[] { AllCharacters }.Concat(loaded.Faction.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)).ToList();
                if (!_characters.Contains(_selectedCharacter))
                {
                    _selectedCharacter = AllCharacters;
                    OnPropertyChanged(nameof(SelectedCharacter));
                }
                GoldSeries = loaded.GoldSeries;
                NetWorth = loaded.NetWorth;
                Summary = WealthReport.Summarize(loaded.NetWorth, DateOnly.FromDateTime(_clock().ToLocalTime().DateTime));
                Locations = loaded.Locations;
                ApplyFilter();
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Loading the ledger failed");
                if (version == _version)
                {
                    _records = Array.Empty<LedgerRecord>();
                    Rows = Array.Empty<LedgerItemRow>();
                    Status = $"Ledger failed: {ex.Message}";
                }
            }
            finally
            {
                if (version == _version)
                    IsBusy = false;
            }
        }

        private Loaded Load(IReadOnlyList<ItemRow> items, string scope)
        {
            int dash = scope.LastIndexOf('-');
            string realm = dash > 0 ? scope.Substring(0, dash) : scope;
            string faction = dash > 0 ? scope.Substring(dash + 1) : string.Empty;

            // where TSM's file is, and what it says about the user's characters
            string? appData = !string.IsNullOrWhiteSpace(AppDataPath) ? AppDataPath : _settings.Current.TsmAppDataPath;
            string? file = TsmSavedVariables.FindFile(appData, _settings.Current.TsmSavedVariablesPath);
            string fileNote = string.Empty;
            // reuse what the sync parsed, but only while it is still the file on disk (the collector may have imported a newer one)
            TsmSavedData? data = file != null && _sync?.LastData != null && _sync.LastImportedFileTimeUtc == SafeWriteTime(file)
                ? _sync.LastData : null;
            if (file == null)
            {
                var flavour = WowPaths.FlavourDirectory(appData);
                fileNote = flavour == null
                    ? "No TradeSkillMaster.lua found (the WoW folder is not known yet). Set it in Settings."
                    : $"No TradeSkillMaster.lua found under {Path.Combine(flavour.FullName, "WTF", "Account")}. Set it in Settings.";
            }
            else if (data == null)
            {
                try { data = TsmSavedVariables.ReadFile(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger?.LogWarning(ex, "Could not read {File}", file);
                    fileNote = $"Could not read {file}.";
                }
            }

            var own = data?.Characters.Select(c => c.Name).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>();
            var group = data?.Characters.Where(c => c.Realm == realm && c.Faction == faction).ToList() ?? new List<TsmCharacter>();
            var factionNames = group.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);

            IReadOnlyList<LedgerRecord> records = Array.Empty<LedgerRecord>();
            IReadOnlyList<(long, long)> goldSeries = Array.Empty<(long, long)>();
            IReadOnlyList<NetWorthPoint> netWorth = Array.Empty<NetWorthPoint>();
            if (_ledger != null)
            {
                records = _ledger.GetRecords(realm, 0);
                Interlocked.Increment(ref _loadCount);
                var logs = group.Select(c => _ledger.GetGoldLog(c.Name)).Append(_ledger.GetGoldLog("Warbank")).ToList();
                goldSeries = WealthReport.GoldSeries(logs);
                netWorth = _ledger.GetNetWorth(scope);
            }

            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in items)
                names.TryAdd(item.ItemKey, item.Name);

            IReadOnlyDictionary<int, long> craft = new Dictionary<int, long>();
            var recipes = LoadRecipes(_settings.Current.RecipesCsvPath);
            if (recipes.Count > 0 && items.Count > 0)
                craft = LedgerReport.CheapestCraftCost(recipes, items);

            string importNote = string.Empty;
            var writeUtc = file != null ? SafeWriteTime(file) : _sync?.LastImportedFileTimeUtc;
            if (writeUtc != null)
                importNote = writeUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

            return new Loaded(records, own, factionNames, names, craft, realm, fileNote, importNote, goldSeries, netWorth,
                BuildLocations(scope, group, data));
        }

        private static DateTime? SafeWriteTime(string file)
        {
            try { return File.GetLastWriteTimeUtc(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }

        private IReadOnlyList<LedgerLocationRow> BuildLocations(string scope, List<TsmCharacter> group, TsmSavedData? data)
        {
            var list = new List<LedgerLocationRow>();
            if (data == null || _store == null || group.Count == 0)
                return list;
            var valuer = new NetWorthValuer(_store, new CsvItemMetaProvider(_settings.Current.ItemMetaCsvPath));
            long Total(IEnumerable<KeyValuePair<string, int>> inventory) =>
                inventory.Sum(kv => valuer.Value(scope, kv.Key, kv.Value).value);

            foreach (var c in group)
            {
                list.Add(new LedgerLocationRow(c.Name, "Gold", c.Money));
                foreach (var location in new[] { "Bags", "Bank", "Mail", "Auction" })
                    if (c.Inventory.TryGetValue(location, out var inventory) && inventory.Count > 0)
                        list.Add(new LedgerLocationRow(c.Name, location, Total(inventory)));
            }
            if (data.WarbankMoney > 0)
                list.Add(new LedgerLocationRow("Warbank", "Gold", data.WarbankMoney));
            if (data.WarbankInventory.Count > 0)
                list.Add(new LedgerLocationRow("Warbank", "Warbank", Total(data.WarbankInventory)));
            return list;
        }

        private IReadOnlyList<Recipe> LoadRecipes(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return Array.Empty<Recipe>();
            try
            {
                using var reader = new StreamReader(path);
                return RecipeCsv.Read(reader);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger?.LogWarning(ex, "Could not read the recipe file {Path}", path);
                return Array.Empty<Recipe>();
            }
        }

        /// <summary>Applies the period, source, character and search to the loaded records, then the sort.</summary>
        public void ApplyFilter()
        {
            DateTimeOffset? from = _period switch
            {
                LedgerPeriod.Last7Days => _clock().AddDays(-7),
                LedgerPeriod.Last30Days => _clock().AddDays(-30),
                _ => null,
            };
            var filter = new LedgerFilter(from, _sourceFilter, _selectedCharacter == AllCharacters ? null : _selectedCharacter, _searchText);
            var (rows, totals) = LedgerReport.Build(_records, _own, _faction, filter,
                key => _names.TryGetValue(key, out var n) ? n : $"Item {key}", _craftCost);

            Rows = Sort(rows).ToList();
            Totals = totals;

            if (_records.Count == 0)
                Status = _fileNote.Length > 0 ? _fileNote : $"No ledger records for {_realm} yet.";
            else
            {
                var text = $"{Rows.Count:N0} items" + (_importNote.Length > 0 ? $", last import {_importNote}" : string.Empty);
                Status = _fileNote.Length > 0 ? $"{text}. {_fileNote}" : text;
            }
        }

        /// <summary>Same column toggles the direction; a new numeric column sorts descending first (best values on top).</summary>
        public bool SortBy(string path)
        {
            if (!Keys.ContainsKey(path))
                return false;
            bool text = path is "Name" or "Sources";
            _sortDescending = _sortPath == path ? !_sortDescending : !text;
            _sortPath = path;
            OnPropertyChanged(nameof(SortPath));
            OnPropertyChanged(nameof(SortDescending));
            ApplyFilter();
            return true;
        }

        private IEnumerable<LedgerItemRow> Sort(IEnumerable<LedgerItemRow> rows)
        {
            if (_sortPath == null || !Keys.TryGetValue(_sortPath, out var key))
                return rows;   // the report's own order: net cash, highest first
            var withValue = new List<(LedgerItemRow Row, IComparable Key)>();
            var without = new List<LedgerItemRow>();
            foreach (var r in rows)
            {
                var k = key(r);
                if (k != null) withValue.Add((r, k)); else without.Add(r);
            }
            var sorted = _sortDescending ? withValue.OrderByDescending(t => t.Key, KeyComparer.Instance) : withValue.OrderBy(t => t.Key, KeyComparer.Instance);
            return sorted.Select(t => t.Row).Concat(without);   // missing values always last
        }

        private sealed class KeyComparer : IComparer<IComparable>
        {
            public static readonly KeyComparer Instance = new();
            public int Compare(IComparable? x, IComparable? y)
            {
                if (x is string a && y is string b) return string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
                return x == null ? (y == null ? 0 : -1) : y == null ? 1 : x.CompareTo(y);
            }
        }

        public void Dispose() => _searchDebounce.Dispose();
    }
}
