using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Farming;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>One entry of the Farming tab's category filter; <c>Id == null</c> means every category.</summary>
    public sealed record FarmCategoryChoice(int? Id, string Name)
    {
        public static FarmCategoryChoice All { get; } = new(null, "All categories");
    }

    /// <summary>
    /// The Farming tab: herbs, ore, leather, cloth, meat, elemental materials and fishing catches that are gathered or dropped (not crafted),
    /// with the same price and history numbers as the Analysis tab. There are no drop chances: the game tables do not have them.
    /// </summary>
    public sealed class FarmingViewModel : ObservableObject, IDisposable
    {
        private static readonly Dictionary<string, Func<FarmRow, double?>> NumericSorts = new(StringComparer.Ordinal)
        {
            ["MinBuyout"] = r => r.MinBuyout,
            ["MarketValue"] = r => r.MarketValue,
            ["ValuePerDay"] = r => r.ValuePerDay,
            ["RegionGapPercent"] = r => r.RegionGapPercent,
            ["NumAuctions"] = r => r.NumAuctions,
            ["SoldPerDay"] = r => r.SoldPerDay,
            ["SaleRate"] = r => r.SaleRate,
            ["VendorPrice"] = r => r.VendorPrice,
            ["Change24h"] = r => r.Stats?.Change24hPercent,
            ["Change7d"] = r => r.Stats?.Change7dPercent,
            ["Volatility"] = r => r.Stats?.VolatilityPercent,
            ["ZScore"] = r => r.Stats?.ZScore,
            ["Trend"] = r => r.Stats?.TrendPercentPerDay,
        };

        private readonly SettingsManager _settings;
        private readonly HistoryStore? _store;
        private readonly ILogger? _logger;
        private readonly Func<DateTimeOffset> _clock;
        private readonly Debouncer _searchDebounce;

        private List<FarmRow> _all = new();
        private IReadOnlyList<FarmRow> _rows = Array.Empty<FarmRow>();
        private IReadOnlyList<FarmRow> _selectedRows = Array.Empty<FarmRow>();
        private string _status = "No data loaded yet.";
        private string _baseStatus = "No data loaded yet.";
        private bool _isBusy;
        private int _version;
        private Task _idle = Task.CompletedTask;
        private string _searchText = string.Empty;
        private double _minSoldPerDay = 1;
        private double _minMarketGold;
        private bool _hideFlagged;
        private FarmCategoryChoice _selectedCategory = FarmCategoryChoice.All;
        private string? _sortPath = "ValuePerDay";
        private bool _sortDescending = true;

        public FarmingViewModel(SettingsManager settings, HistoryStore? store, ILogger? logger = null,
            Func<DateTimeOffset>? clock = null, TimeSpan? searchDelay = null)
        {
            _settings = settings;
            _store = store;
            _logger = logger;
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            _searchDebounce = new Debouncer(searchDelay ?? TimeSpan.FromMilliseconds(200), ApplyFilter);
            CategoryChoices = new[] { FarmCategoryChoice.All }
                .Concat(FarmCategories.All.Select(c => new FarmCategoryChoice(c.SubclassId, c.Name))).ToList();
        }

        /// <summary>Completes when the latest calculation has finished (for tests and for callers that must wait).</summary>
        public Task Idle => _idle;

        public IReadOnlyList<FarmCategoryChoice> CategoryChoices { get; }

        public IReadOnlyList<FarmRow> Rows { get => _rows; private set => SetProperty(ref _rows, value); }
        public string Status { get => _status; private set => SetProperty(ref _status, value); }
        public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
        public string? SortPath => _sortPath;
        public bool SortDescending => _sortDescending;

        /// <summary>The rows highlighted in the grid (the window reports its selection here).</summary>
        public IReadOnlyList<FarmRow> SelectedRows => _selectedRows;
        public void SetSelectedRows(IEnumerable<FarmRow> rows) => _selectedRows = rows.ToList();

        public string SearchText
        {
            get => _searchText;
            set { if (SetProperty(ref _searchText, value ?? string.Empty)) _searchDebounce.Trigger(); }
        }

        /// <summary>Region sales per day below which an item is hidden.</summary>
        public double MinSoldPerDay { get => _minSoldPerDay; set { if (SetProperty(ref _minSoldPerDay, AnalysisViews.CleanAmount(value))) ApplyFilter(); } }
        /// <summary>Market value, in gold, below which an item is hidden.</summary>
        public double MinMarketGold { get => _minMarketGold; set { if (SetProperty(ref _minMarketGold, AnalysisViews.CleanAmount(value))) ApplyFilter(); } }
        /// <summary>Hides items flagged as thin, spiking or inflated (see <see cref="AnotherViewer.Core.Analysis.AnalysisFlags"/>).</summary>
        public bool HideFlagged { get => _hideFlagged; set { if (SetProperty(ref _hideFlagged, value)) ApplyFilter(); } }

        public FarmCategoryChoice SelectedCategory
        {
            get => _selectedCategory;
            set { if (value != null && SetProperty(ref _selectedCategory, value)) ApplyFilter(); }
        }

        public Task UpdateAsync(IReadOnlyList<ItemRow> items, string? scope)
        {
            _idle = RunAsync(items, scope ?? string.Empty);
            return _idle;
        }

        private async Task RunAsync(IReadOnlyList<ItemRow> items, string scope)
        {
            int version = ++_version;
            IsBusy = true;
            try
            {
                var now = _clock();
                var recipePath = _settings.Current.RecipesCsvPath;
                var (rows, recipesKnown, withMeta) = await Task.Run(() =>
                {
                    var crafted = LoadCraftedProducts(recipePath);
                    var built = FarmingEngine.Build(items, scope, _store, now, crafted ?? new HashSet<int>());
                    return (built, crafted != null, items.Any(i => i.Meta != null));
                });
                if (version != _version)
                    return;   // a newer request superseded this one

                _all = rows;
                if (items.Count == 0)
                    _baseStatus = "No data loaded yet.";
                else if (!withMeta)
                    _baseStatus = "No item data: download the item data in Settings to see which items can be farmed.";
                else
                {
                    _baseStatus = $"{rows.Count} farmable items (herbs, ore, leather, cloth, meat, elementals, fishing)."
                        + " Drop chances are not included.";
                    if (!recipesKnown)
                        _baseStatus += " Download the recipe data in Settings to leave out crafted items such as bars and bolts.";
                }
                ApplyFilter();
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Farming calculation failed");
                if (version == _version)
                    Status = $"Farming failed: {ex.Message}";
            }
            finally
            {
                if (version == _version)
                    IsBusy = false;
            }
        }

        /// <summary>The ids of items some known recipe makes, or null when there is no readable recipe file.</summary>
        private HashSet<int>? LoadCraftedProducts(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;
            try
            {
                using var reader = new StreamReader(path);
                var recipes = RecipeCsv.Read(reader);
                return recipes.Count == 0 ? null : recipes.Select(r => r.ProductItemId).ToHashSet();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger?.LogWarning(ex, "Could not read the recipe file {Path}", path);
                return null;
            }
        }

        public void ApplyFilter()
        {
            long minMarket = (long)(_minMarketGold * 10000);
            var search = _searchText.Trim();
            IEnumerable<FarmRow> query = _all;
            if (_selectedCategory.Id is int category)
                query = query.Where(r => r.Category.SubclassId == category);
            if (_minSoldPerDay > 0)
                query = query.Where(r => r.SoldPerDay.HasValue && r.SoldPerDay.Value >= _minSoldPerDay);
            if (minMarket > 0)
                query = query.Where(r => r.MarketValue.HasValue && r.MarketValue.Value >= minMarket);
            if (_hideFlagged)
                query = query.Where(r => !r.IsHidden);
            if (search.Length > 0)
                query = query.Where(r => r.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                                         || r.ItemKey.Contains(search, StringComparison.OrdinalIgnoreCase));

            var shown = Sort(query).ToList();
            Rows = shown;
            Status = _all.Count > 0 && shown.Count != _all.Count ? $"{shown.Count} of {_baseStatus}" : _baseStatus;
        }

        /// <summary>Same column toggles the direction; a new numeric column sorts descending first (best values on top).</summary>
        public bool SortBy(string path)
        {
            bool text = path is "Name" or "CategoryName";
            if (!text && !NumericSorts.ContainsKey(path))
                return false;
            _sortDescending = _sortPath == path ? !_sortDescending : !text;
            _sortPath = path;
            OnPropertyChanged(nameof(SortPath));
            OnPropertyChanged(nameof(SortDescending));
            ApplyFilter();
            return true;
        }

        private IEnumerable<FarmRow> Sort(IEnumerable<FarmRow> rows)
        {
            if (_sortPath != null && NumericSorts.TryGetValue(_sortPath, out var key))
            {
                var withValue = new List<(FarmRow Row, double Key)>();
                var without = new List<FarmRow>();
                foreach (var r in rows)
                {
                    var v = key(r);
                    if (v.HasValue) withValue.Add((r, v.Value)); else without.Add(r);
                }
                var sorted = _sortDescending ? withValue.OrderByDescending(t => t.Key) : withValue.OrderBy(t => t.Key);
                return sorted.Select(t => t.Row).Concat(without);   // missing values always last
            }
            Func<FarmRow, string> text = _sortPath == "CategoryName" ? r => r.CategoryName : r => r.Name;
            return _sortDescending ? rows.OrderByDescending(text, StringComparer.CurrentCultureIgnoreCase)
                                   : rows.OrderBy(text, StringComparer.CurrentCultureIgnoreCase);
        }

        public void Dispose() => _searchDebounce.Dispose();
    }
}
