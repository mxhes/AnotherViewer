using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using TsmViewer.Core.Analysis;
using TsmViewer.Core.Models;

namespace TsmViewer.Core.ViewModels
{
    /// <summary>
    /// The Analysis tab: current-price indicators (deal %, flip profit) and history statistics
    /// (changes, volatility, z-score, trend) for the selected realm, with adjustable filters.
    /// </summary>
    public sealed class AnalysisViewModel : ObservableObject, IDisposable
    {
        private static readonly Dictionary<string, Func<ItemAnalysis, double?>> NumericSorts = new(StringComparer.Ordinal)
        {
            ["MinBuyout"] = a => a.MinBuyout,
            ["MarketValue"] = a => a.MarketValue,
            ["NumAuctions"] = a => a.NumAuctions,
            ["DealPercent"] = a => a.DealPercent,
            ["FlipProfit"] = a => a.FlipProfit,
            ["ProfitPerDay"] = a => a.ProfitPerDay,
            ["FlipMarginPercent"] = a => a.FlipMarginPercent,
            ["RegionGapPercent"] = a => a.RegionGapPercent,
            ["SoldPerDay"] = a => a.SoldPerDay,
            ["SaleRate"] = a => a.SaleRate,
            ["Change24h"] = a => a.Stats?.Change24hPercent,
            ["Change7d"] = a => a.Stats?.Change7dPercent,
            ["Volatility"] = a => a.Stats?.VolatilityPercent,
            ["ZScore"] = a => a.Stats?.ZScore,
            ["Trend"] = a => a.Stats?.TrendPercentPerDay,
        };

        private readonly HistoryStore? _store;
        private readonly ILogger? _logger;
        private readonly Func<DateTimeOffset> _clock;
        private List<ItemAnalysis> _all = new();
        private int _version;
        private readonly Debouncer _searchDebounce;

        private IReadOnlyList<ItemAnalysis> _rows = Array.Empty<ItemAnalysis>();
        private string _status = "No data loaded yet.";
        private bool _isBusy;
        private double _minSoldPerDay = 10;
        private double _minMarketGold = 1;
        private bool _onlyProfitable = true;
        private bool _hideFlagged = true;
        private IReadOnlyList<ClassChoice> _classChoices = new[] { ClassChoice.All };
        private ClassChoice _selectedClass = ClassChoice.All;
        private string _searchText = string.Empty;
        private string? _sortPath = "FlipProfit";
        private bool _sortDescending = true;

        public AnalysisViewModel(HistoryStore? store, ILogger? logger = null, Func<DateTimeOffset>? clock = null)
        {
            _store = store;
            _logger = logger;
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            _searchDebounce = new Debouncer(TimeSpan.FromMilliseconds(200), ApplyFilter);
        }

        public void Dispose() => _searchDebounce.Dispose();

        public IReadOnlyList<ItemAnalysis> Rows { get => _rows; private set => SetProperty(ref _rows, value); }

        private IReadOnlyList<ItemAnalysis> _selectedRows = Array.Empty<ItemAnalysis>();

        /// <summary>The rows highlighted in the grid (the window reports its selection here); exports use them when there are several.</summary>
        public IReadOnlyList<ItemAnalysis> SelectedRows => _selectedRows;
        public void SetSelectedRows(IEnumerable<ItemAnalysis> rows) => _selectedRows = rows.ToList();
        public string Status { get => _status; private set => SetProperty(ref _status, value); }
        public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
        public string? SortPath => _sortPath;
        public bool SortDescending => _sortDescending;

        /// <summary>Region sales per day below which an item is treated as too illiquid to flip.</summary>
        public double MinSoldPerDay { get => _minSoldPerDay; set { if (SetProperty(ref _minSoldPerDay, value)) ApplyFilter(); } }
        public double MinMarketGold { get => _minMarketGold; set { if (SetProperty(ref _minMarketGold, value)) ApplyFilter(); } }
        public bool OnlyProfitable { get => _onlyProfitable; set { if (SetProperty(ref _onlyProfitable, value)) ApplyFilter(); } }
        /// <summary>Hides items flagged as thin, spiking or inflated (see <see cref="AnalysisFlags"/>).</summary>
        public bool HideFlagged { get => _hideFlagged; set { if (SetProperty(ref _hideFlagged, value)) ApplyFilter(); } }
        public bool HasMeta => _classChoices.Count > 1;
        public IReadOnlyList<ClassChoice> ClassChoices { get => _classChoices; private set { if (SetProperty(ref _classChoices, value)) OnPropertyChanged(nameof(HasMeta)); } }
        public ClassChoice? SelectedClass
        {
            get => _selectedClass;
            set { if (value != null && SetProperty(ref _selectedClass, value)) ApplyFilter(); }
        }
        public string SearchText { get => _searchText; set { if (SetProperty(ref _searchText, value ?? string.Empty)) _searchDebounce.Trigger(); } }

        /// <summary>Recomputes the indicators for the given realm's items off the UI thread.</summary>
        public async Task UpdateAsync(IReadOnlyList<ItemRow> items, string? scope)
        {
            int version = ++_version;
            IsBusy = true;
            try
            {
                var now = _clock();
                var analysed = await Task.Run(() => AnalysisEngine.Analyze(items, scope ?? string.Empty, _store, now));
                if (version != _version)
                    return;   // a newer request superseded this one

                _all = analysed;
                var choices = ClassChoice.Build(analysed.Select(a => a.ClassId));
                var keep = choices.FirstOrDefault(c => c.Id == _selectedClass.Id) ?? ClassChoice.All;
                ClassChoices = choices;
                _selectedClass = keep;
                OnPropertyChanged(nameof(SelectedClass));   // always: the combo box clears its selection when the list is replaced
                var withHistory = analysed.Count(a => a.Stats is { Count: >= PriceStats.MinSamples });
                var span = analysed.Where(a => a.Stats != null).Select(a => a.Stats!.SpanHours).DefaultIfEmpty(0).Max();
                Status = withHistory == 0
                    ? $"{analysed.Count} items analysed. History statistics need at least {PriceStats.MinSamples} snapshots per item (about {span:F0} hours collected so far)."
                    : $"{analysed.Count} items analysed; {withHistory} have enough history ({span / 24:F1} days at most).";
                ApplyFilter();
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Analysis failed");
                if (version == _version)
                    Status = $"Analysis failed: {ex.Message}";
            }
            finally
            {
                if (version == _version)
                    IsBusy = false;
            }
        }

        public void ApplyFilter()
        {
            var filter = new AnalysisFilter(
                MinSoldPerDay: _minSoldPerDay,
                MinMarketValueCopper: (long)(_minMarketGold * 10000),
                OnlyProfitable: _onlyProfitable,
                Search: _searchText,
                HideFlagged: _hideFlagged,
                ClassId: _selectedClass.Id);
            Rows = Sort(filter.Apply(_all)).ToList();
        }

        /// <summary>Same column toggles the direction; a new numeric column sorts descending first (best values on top).</summary>
        public bool SortBy(string path)
        {
            if (path is not ("Name" or "ItemKey") && !NumericSorts.ContainsKey(path))
                return false;
            _sortDescending = _sortPath == path ? !_sortDescending : path is not ("Name" or "ItemKey");
            _sortPath = path;
            OnPropertyChanged(nameof(SortPath));
            OnPropertyChanged(nameof(SortDescending));
            ApplyFilter();
            return true;
        }

        private IEnumerable<ItemAnalysis> Sort(IEnumerable<ItemAnalysis> rows)
        {
            if (_sortPath != null && NumericSorts.TryGetValue(_sortPath, out var key))
            {
                var withValue = new List<(ItemAnalysis Row, double Key)>();
                var without = new List<ItemAnalysis>();
                foreach (var r in rows)
                {
                    var v = key(r);
                    if (v.HasValue) withValue.Add((r, v.Value)); else without.Add(r);
                }
                var sorted = _sortDescending ? withValue.OrderByDescending(t => t.Key) : withValue.OrderBy(t => t.Key);
                return sorted.Select(t => t.Row).Concat(without);   // missing values always last
            }
            if (_sortPath == "Name")
                return _sortDescending ? rows.OrderByDescending(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                                       : rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
            if (_sortPath == "ItemKey")
                return _sortDescending ? rows.OrderByDescending(r => r.ItemKey, StringComparer.Ordinal)
                                       : rows.OrderBy(r => r.ItemKey, StringComparer.Ordinal);
            return rows;
        }
    }
}
