using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>An entry of the profession filter; a null id means all professions.</summary>
    public sealed record ProfessionChoice(int? Id, string Name)
    {
        public static ProfessionChoice All { get; } = new(null, "All professions");
    }

    /// <summary>
    /// The Crafting tab: every recipe worked out against the selected realm's prices, with filters, a search and a
    /// breakdown of the selected recipe. Recipes come from the downloaded recipe file (see <see cref="RecipesDownloader"/>).
    /// </summary>
    public sealed class CraftingViewModel : ObservableObject, IDisposable
    {
        private static readonly Dictionary<string, Func<CraftResult, IComparable?>> Keys = new(StringComparer.Ordinal)
        {
            ["Name"] = r => r.ProductName,
            ["Profession"] = r => r.Recipe.Profession,
            ["Cost"] = r => r.Cost,
            ["ProductValue"] = r => r.ProductValue,
            ["Profit"] = r => r.Profit,
            ["MarginPercent"] = r => r.MarginPercent,
            ["ProfitPerDay"] = r => r.ProfitPerDay,
            ["SoldPerDay"] = r => r.SoldPerDay,
        };

        private readonly SettingsManager _settings;
        private readonly HistoryStore? _store;
        private readonly ILogger? _logger;
        private readonly Func<DateTimeOffset> _clock;
        private readonly Debouncer _searchDebounce;

        private IReadOnlyList<ItemRow> _items = Array.Empty<ItemRow>();
        private string _scope = string.Empty;
        private int _version;
        private List<CraftResult> _all = new();
        private IReadOnlyList<CraftResult> _rows = Array.Empty<CraftResult>();
        private CraftResult? _selected;
        private string _status = "No data loaded yet.";
        private bool _isBusy;
        private bool _hasRecipes;
        private string _searchText = string.Empty;
        private double _minSoldPerDay = 10;
        private bool _onlyProfitable = true;
        private bool _hideFlagged = true;
        private bool _hideIncomplete = true;
        private MaterialPriceBasis _priceBasis = MaterialPriceBasis.MinBuyout;
        private IReadOnlyList<ProfessionChoice> _professionChoices = new[] { ProfessionChoice.All };
        private ProfessionChoice _selectedProfession = ProfessionChoice.All;
        private string? _sortPath = "Profit";
        private bool _sortDescending = true;
        private Task _idle = Task.CompletedTask;

        public CraftingViewModel(SettingsManager settings, HistoryStore? store, ILogger? logger = null,
            Func<DateTimeOffset>? clock = null, TimeSpan? searchDelay = null)
        {
            _settings = settings;
            _store = store;
            _logger = logger;
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            _searchDebounce = new Debouncer(searchDelay ?? TimeSpan.FromMilliseconds(200), ApplyFilter);
        }

        /// <summary>Completes when the latest recalculation has finished (for tests and for callers that must wait).</summary>
        public Task Idle => _idle;

        private IReadOnlyList<CraftResult> _selectedRows = Array.Empty<CraftResult>();

        /// <summary>The rows highlighted in the grid (the window reports its selection here).</summary>
        public IReadOnlyList<CraftResult> SelectedRows => _selectedRows;
        public void SetSelectedRows(IEnumerable<CraftResult> rows) => _selectedRows = rows.ToList();

        public IReadOnlyList<CraftResult> Rows { get => _rows; private set => SetProperty(ref _rows, value); }
        public string Status { get => _status; private set => SetProperty(ref _status, value); }
        public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
        /// <summary>False when there is no usable recipe file; the tab then explains how to download the data.</summary>
        public bool HasRecipes { get => _hasRecipes; private set => SetProperty(ref _hasRecipes, value); }
        public string? SortPath => _sortPath;
        public bool SortDescending => _sortDescending;

        /// <summary>The recipe whose materials are shown in the breakdown.</summary>
        public CraftResult? SelectedRecipe { get => _selected; set => SetProperty(ref _selected, value); }

        public string SearchText { get => _searchText; set { if (SetProperty(ref _searchText, value ?? string.Empty)) _searchDebounce.Trigger(); } }
        public double MinSoldPerDay { get => _minSoldPerDay; set { if (SetProperty(ref _minSoldPerDay, AnalysisViews.CleanAmount(value))) ApplyFilter(); } }
        public bool OnlyProfitable { get => _onlyProfitable; set { if (SetProperty(ref _onlyProfitable, value)) ApplyFilter(); } }
        public bool HideFlagged { get => _hideFlagged; set { if (SetProperty(ref _hideFlagged, value)) ApplyFilter(); } }
        public bool HideIncomplete { get => _hideIncomplete; set { if (SetProperty(ref _hideIncomplete, value)) ApplyFilter(); } }

        /// <summary>Which price the materials are bought at; changing it recalculates.</summary>
        public MaterialPriceBasis PriceBasis
        {
            get => _priceBasis;
            set { if (SetProperty(ref _priceBasis, value)) _idle = RunAsync(_items, _scope); }
        }

        public IReadOnlyList<ProfessionChoice> ProfessionChoices { get => _professionChoices; private set => SetProperty(ref _professionChoices, value); }
        public ProfessionChoice SelectedProfession
        {
            get => _selectedProfession;
            set { if (value != null && SetProperty(ref _selectedProfession, value)) ApplyFilter(); }
        }

        /// <summary>Recalculates for the given realm's items; the recipe file is read again each time.</summary>
        public Task UpdateAsync(IReadOnlyList<ItemRow> realmItems, string? scope)
        {
            _items = realmItems;
            _scope = scope ?? string.Empty;
            _idle = RunAsync(realmItems, _scope);
            return _idle;
        }

        private IReadOnlyList<ItemRow>? _cacheItems;
        private string? _cacheScope;
        private IReadOnlyDictionary<string, AnotherViewer.Core.Analysis.ItemAnalysis>? _cacheAnalysis;

        private async Task RunAsync(IReadOnlyList<ItemRow> items, string scope)
        {
            int version = ++_version;
            IsBusy = true;
            try
            {
                var path = _settings.Current.RecipesCsvPath;
                var basis = _priceBasis;
                var now = _clock();
                var reuse = ReferenceEquals(_cacheItems, items) && _cacheScope == scope ? _cacheAnalysis : null;
                var (recipes, run) = await Task.Run(() =>
                {
                    var loaded = LoadRecipes(path);
                    return (loaded, CraftingEngine.Compute(loaded, items, scope, basis, _store, now, reuse));
                });
                if (version != _version)
                    return;   // a newer request superseded this one

                HasRecipes = recipes.Count > 0;
                _all = run.Results.ToList();
                _cacheItems = items; _cacheScope = scope; _cacheAnalysis = run.Analysis;

                var choices = new List<ProfessionChoice> { ProfessionChoice.All };
                choices.AddRange(_all.Select(r => r.Recipe).GroupBy(r => r.ProfessionId)
                    .Select(g => new ProfessionChoice(g.Key, g.First().Profession)).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase));
                ProfessionChoices = choices;
                _selectedProfession = choices.FirstOrDefault(c => c.Id == _selectedProfession.Id) ?? ProfessionChoice.All;
                OnPropertyChanged(nameof(SelectedProfession));

                if (!HasRecipes)
                    Status = "No recipe data yet. Download it in Settings.";
                else
                {
                    int priced = _all.Count(r => !r.Incomplete);
                    int incomplete = _all.Count - priced;
                    Status = $"{_all.Count + run.WithoutProductValue:N0} recipes; {priced:N0} fully priced; {incomplete:N0} with unpriced materials; " +
                             $"{run.WithoutProductValue:N0} left out (no product value).";
                }
                ApplyFilter();
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Crafting calculation failed");
                if (version == _version)
                {
                    // never leave the previous realm's results standing under a failure message
                    _all = new List<CraftResult>();
                    Rows = Array.Empty<CraftResult>();
                    SelectedRecipe = null;
                    Status = $"Crafting failed: {ex.Message}";
                }
            }
            finally
            {
                if (version == _version)
                    IsBusy = false;
            }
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

        /// <summary>Applies the filters, search and sort to the calculated recipes.</summary>
        public void ApplyFilter()
        {
            var text = _searchText.Trim();
            bool numeric = int.TryParse(text, out int id);

            IEnumerable<CraftResult> rows = _all.Where(r =>
            {
                if (_selectedProfession.Id != null && r.Recipe.ProfessionId != _selectedProfession.Id) return false;
                if (r.Incomplete) { if (_hideIncomplete) return false; }
                else if (_onlyProfitable && !(r.Profit > 0)) return false;
                if (_minSoldPerDay > 0 && !(r.SoldPerDay >= _minSoldPerDay)) return false;
                if (_hideFlagged && r.IsHidden) return false;
                return text.Length == 0 || Matches(r, text, numeric, id);
            });

            // a bound grid clears its selection when the list is replaced, so remember the recipe first
            int? keep = _selected?.Recipe.SpellId;
            Rows = Sort(rows).ToList();
            // keep the selection on the same recipe (the calculation makes new instances), or clear it
            SelectedRecipe = keep == null ? null : Rows.FirstOrDefault(r => r.Recipe.SpellId == keep);
        }

        private static bool Matches(CraftResult r, string text, bool numeric, int id)
        {
            if (numeric && (r.Recipe.SpellId == id || r.Recipe.ProductItemId == id || r.Recipe.Materials.Any(m => m.ItemId == id)))
                return true;
            return Contains(r.Recipe.Name, text) || Contains(r.ProductName, text) || r.Materials.Any(m => Contains(m.Name, text));
        }

        private static bool Contains(string haystack, string needle) =>
            haystack.Contains(needle, StringComparison.CurrentCultureIgnoreCase);

        /// <summary>Same column toggles the direction; a new numeric column sorts descending first (best values on top).</summary>
        public bool SortBy(string path)
        {
            if (!Keys.ContainsKey(path))
                return false;
            bool text = path is "Name" or "Profession";
            _sortDescending = _sortPath == path ? !_sortDescending : !text;
            _sortPath = path;
            OnPropertyChanged(nameof(SortPath));
            OnPropertyChanged(nameof(SortDescending));
            ApplyFilter();
            return true;
        }

        private IEnumerable<CraftResult> Sort(IEnumerable<CraftResult> rows)
        {
            if (_sortPath == null || !Keys.TryGetValue(_sortPath, out var key))
                return rows;
            var withValue = new List<(CraftResult Row, IComparable Key)>();
            var without = new List<CraftResult>();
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
