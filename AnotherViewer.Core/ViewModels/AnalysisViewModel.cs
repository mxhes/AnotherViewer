using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Training;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.ViewModels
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
            ["Deposit"] = a => a.Deposit,
            ["ProfitAfterDeposit"] = a => a.ProfitAfterDeposit,
            ["VendorPrice"] = a => a.VendorPrice,
            ["VendorProfit"] = a => a.VendorProfit,
            ["DeValue"] = a => a.DeValue,
            ["DeProfit"] = a => a.DeProfit,
            ["ProfitPerDay"] = a => a.ProfitPerDay,
            ["ModelReturn"] = a => a.ModelReturn,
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
        private readonly string _modelPath;
        private TreeModel? _model;
        private int _modelHorizonHours;
        private DateTime _modelStamp;
        private DateTime _modelFileSeen;                 // the model file's write time at the last analysis (default = none)
        private IReadOnlyList<ItemRow>? _lastItems;
        private string? _lastScope;
        private bool _hasModel;
        private string _modelInfo = string.Empty;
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
        private bool _onlyVendorFlips;
        private bool _onlyDisenchantFlips;
        private AnotherViewer.Core.Disenchant.DisenchantTable? _deTable;
        private string? _deTablePath;
        private string? _deProblem;                       // why nothing can be valued, when that is so
        private Dictionary<string, ItemAnalysis> _byKey = new(StringComparer.Ordinal);
        private string _analysisStatus = "No data loaded yet.";
        private IReadOnlyList<ClassChoice> _classChoices = new[] { ClassChoice.All };
        private ClassChoice _selectedClass = ClassChoice.All;
        private bool _userPickedClass;   // false while the class just follows the selected view
        private string _searchText = string.Empty;
        private string? _sortPath = "FlipProfit";
        private bool _sortDescending = true;

        private readonly IAnalysisViewStore _viewStore;
        private readonly IUserDialogs? _dialogs;
        private readonly List<AnalysisView> _userViews;
        private readonly HashSet<string> _hidden = new(StringComparer.Ordinal);
        private IReadOnlyList<AnalysisView> _views = Array.Empty<AnalysisView>();
        private AnalysisView _selectedView;

        public AnalysisViewModel(HistoryStore? store, ILogger? logger = null, Func<DateTimeOffset>? clock = null,
            IAnalysisViewStore? viewStore = null, IUserDialogs? dialogs = null, string? modelPath = null)
        {
            _store = store;
            _modelPath = modelPath ?? ModelScorer.DefaultModelPath;
            _logger = logger;
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            _searchDebounce = new Debouncer(TimeSpan.FromMilliseconds(200), ApplyFilter);
            _viewStore = viewStore ?? new MemoryAnalysisViewStore();
            _dialogs = dialogs;

            ColumnChoices = AnalysisColumns.All.Select(c => new ColumnChoice(c.Id, c.Header, OnColumnToggled)).ToList();
            SaveViewAsCommand = new RelayCommand(SaveViewAs);
            DeleteViewCommand = new RelayCommand(DeleteView, () => CanDeleteView);
            ResetViewCommand = new RelayCommand(ResetView, () => IsModified);

            var state = _viewStore.Load();
            _userViews = state.UserViews.ToList();
            _views = BuildViews();
            _selectedView = _views.FirstOrDefault(v => string.Equals(v.Name, state.LastView, StringComparison.OrdinalIgnoreCase))
                            ?? AnalysisViews.Default;
            ApplyView(_selectedView);
        }

        // ---------- views ----------

        /// <summary>The built-in views followed by the user's own.</summary>
        public IReadOnlyList<AnalysisView> Views { get => _views; private set => SetProperty(ref _views, value); }

        /// <summary>Choosing a view applies its filters, sort and columns together and remembers it as the last used.</summary>
        public AnalysisView SelectedView
        {
            get => _selectedView;
            set
            {
                if (value == null) return;
                _selectedView = value;
                OnPropertyChanged(nameof(SelectedView));
                ApplyView(value);
                RaiseViewStateChanged();
                PersistViews();
            }
        }

        /// <summary>True while the current filters/sort/columns differ from the selected view.</summary>
        public bool IsModified => ComputeModified();

        public bool CanDeleteView => _userViews.Any(v => ReferenceEquals(v, _selectedView));

        public IReadOnlyList<ColumnChoice> ColumnChoices { get; }
        public IReadOnlySet<string> HiddenColumns => _hidden;

        /// <summary>True when a saved model was found and used for the "Model %" column.</summary>
        public bool HasModel { get => _hasModel; private set => SetProperty(ref _hasModel, value); }
        /// <summary>Hours ahead the model predicts; 0 without a model.</summary>
        public int ModelHorizonHours { get => _modelHorizonHours; private set => SetProperty(ref _modelHorizonHours, value); }
        /// <summary>The model's predicted return for an analysed item, null when the item has no score.</summary>
        public double? ModelReturnFor(ItemRow item) =>
            _byKey.TryGetValue(item.ItemKey, out var a) ? a.ModelReturn : null;
        /// <summary>One line about the model (horizon, age, data it was trained on), or why there is none.</summary>
        public string ModelInfo { get => _modelInfo; private set => SetProperty(ref _modelInfo, value); }
        public event EventHandler? ColumnsChanged;

        public IRelayCommand SaveViewAsCommand { get; }
        public IRelayCommand DeleteViewCommand { get; }
        /// <summary>Puts the selected view back as saved (re-picking the same view in the list does nothing).</summary>
        public IRelayCommand ResetViewCommand { get; }

        /// <summary>The current filters, sort and hidden columns as a view with the given name.</summary>
        public AnalysisView CurrentSetup(string name) => new(
            name, _minSoldPerDay, _minMarketGold, _onlyProfitable, _hideFlagged, _selectedClass.Id,
            _sortPath ?? "FlipProfit", _sortDescending,
            AnalysisColumns.All.Where(c => _hidden.Contains(c.Id)).Select(c => c.Id).ToList(),
            _onlyVendorFlips, _onlyDisenchantFlips);

        private IReadOnlyList<AnalysisView> BuildViews() => AnalysisViews.BuiltIn.Concat(_userViews).ToList();

        private void ApplyView(AnalysisView view)
        {
            SetProperty(ref _minSoldPerDay, view.MinSoldPerDay, nameof(MinSoldPerDay));
            SetProperty(ref _minMarketGold, view.MinMarketGold, nameof(MinMarketGold));
            SetProperty(ref _onlyProfitable, view.OnlyProfitable, nameof(OnlyProfitable));
            SetProperty(ref _hideFlagged, view.HideFlagged, nameof(HideFlagged));
            SetProperty(ref _onlyVendorFlips, view.OnlyVendorFlips, nameof(OnlyVendorFlips));
            SetProperty(ref _onlyDisenchantFlips, view.OnlyDisenchantFlips, nameof(OnlyDisenchantFlips));

            _sortPath = view.SortPath;
            _sortDescending = view.SortDescending;
            OnPropertyChanged(nameof(SortPath));
            OnPropertyChanged(nameof(SortDescending));

            // A class that is not known yet (no data loaded) is kept until the analysis has run; once data
            // is loaded and does not contain it, the view falls back to all classes.
            var wanted = view.ClassId;
            var found = wanted == null ? null : _classChoices.FirstOrDefault(c => c.Id == wanted);
            _userPickedClass = false;
            _selectedClass = wanted == null ? ClassChoice.All
                : found ?? (_all.Count == 0 ? new ClassChoice(wanted, ItemClasses.NameOf(wanted.Value)) : ClassChoice.All);
            OnPropertyChanged(nameof(SelectedClass));

            _hidden.Clear();
            foreach (var id in view.HiddenColumns)
                _hidden.Add(id);
            foreach (var choice in ColumnChoices)
                choice.SetVisibleQuietly(!_hidden.Contains(choice.Id));
            ColumnsChanged?.Invoke(this, EventArgs.Empty);
            ApplyFilter();
        }

        private bool ComputeModified()
        {
            var view = _selectedView;
            var current = CurrentSetup(view.Name);
            var viewClass = view.ClassId;
            // A class the loaded data does not contain was dropped on purpose (the view fell back to "all classes"):
            // that is not a change by the user, but picking some other class afterwards is
            if (viewClass != null && _all.Count > 0 && !_classChoices.Any(c => c.Id == viewClass))
                viewClass = ClassChoice.All.Id;
            return !current.SameSetup(view with { ClassId = viewClass });
        }

        private void OnColumnToggled(string id, bool visible)
        {
            if (visible) _hidden.Remove(id); else _hidden.Add(id);
            ColumnsChanged?.Invoke(this, EventArgs.Empty);
            OnPropertyChanged(nameof(IsModified));
            ResetViewCommand.NotifyCanExecuteChanged();
        }

        private void ResetView()
        {
            ApplyView(_selectedView);
            RaiseViewStateChanged();
        }

        private void RaiseViewStateChanged()
        {
            OnPropertyChanged(nameof(IsModified));
            OnPropertyChanged(nameof(CanDeleteView));
            DeleteViewCommand.NotifyCanExecuteChanged();
            ResetViewCommand.NotifyCanExecuteChanged();
        }

        private void PersistViews()
        {
            try { _viewStore.Save(new AnalysisViewState(_userViews.ToList(), _selectedView.Name)); }
            catch (Exception ex) { _logger?.LogWarning(ex, "Could not save the analysis views"); }
        }

        private void SaveViewAs()
        {
            if (_dialogs == null) return;

            var initial = CanDeleteView ? _selectedView.Name : string.Empty;
            var typed = _dialogs.PromptText("Name for this view:", "Save view", initial);
            if (typed == null) return;

            if (!AnalysisViews.ValidateName(typed, _userViews, out var name, out var error))
            {
                _dialogs.Warning(error!, "Save view");
                return;
            }

            int existing = _userViews.FindIndex(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0 && !_dialogs.Confirm($"Replace the view \"{_userViews[existing].Name}\" with the current setup?", "Save view"))
                return;

            var view = CurrentSetup(name);
            if (existing >= 0) _userViews[existing] = view; else _userViews.Add(view);
            Views = BuildViews();
            _selectedView = Views[AnalysisViews.BuiltIn.Count + (existing >= 0 ? existing : _userViews.Count - 1)];
            OnPropertyChanged(nameof(SelectedView));
            RaiseViewStateChanged();
            PersistViews();
        }

        private void DeleteView()
        {
            if (!CanDeleteView) return;
            if (_dialogs != null && !_dialogs.Confirm($"Delete the view \"{_selectedView.Name}\"?", "Delete view"))
                return;
            _userViews.RemoveAll(v => ReferenceEquals(v, _selectedView));
            Views = BuildViews();
            SelectedView = Views[0];   // applies Default and stores it as the last used view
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
        public double MinSoldPerDay { get => _minSoldPerDay; set { if (SetProperty(ref _minSoldPerDay, AnalysisViews.CleanAmount(value))) ApplyFilter(); } }
        public double MinMarketGold { get => _minMarketGold; set { if (SetProperty(ref _minMarketGold, AnalysisViews.CleanAmount(value))) ApplyFilter(); } }
        public bool OnlyProfitable { get => _onlyProfitable; set { if (SetProperty(ref _onlyProfitable, value)) ApplyFilter(); } }
        /// <summary>Hides items flagged as thin, spiking or inflated (see <see cref="AnalysisFlags"/>).</summary>
        public bool HideFlagged { get => _hideFlagged; set { if (SetProperty(ref _hideFlagged, value)) ApplyFilter(); } }
        /// <summary>Keeps only items listed below what a vendor pays for them.</summary>
        public bool OnlyVendorFlips { get => _onlyVendorFlips; set { if (SetProperty(ref _onlyVendorFlips, value)) ApplyFilter(); } }
        /// <summary>Keeps only items whose disenchant materials are worth more than the item costs.</summary>
        public bool OnlyDisenchantFlips { get => _onlyDisenchantFlips; set { if (SetProperty(ref _onlyDisenchantFlips, value)) ApplyFilter(); } }

        /// <summary>The TSM data file; TSM's disenchant tables are read from the same install (read-only).</summary>
        public string? AppDataPath { get; set; }

        /// <summary>The disenchant breakdown of an analysed item, when it could be valued.</summary>
        public AnotherViewer.Core.Disenchant.DisenchantResult? DisenchantFor(ItemRow item) =>
            _byKey.TryGetValue(item.ItemKey, out var a) ? a.DeDetail : null;

        public bool HasMeta => _classChoices.Count > 1;
        public IReadOnlyList<ClassChoice> ClassChoices { get => _classChoices; private set { if (SetProperty(ref _classChoices, value)) OnPropertyChanged(nameof(HasMeta)); } }
        public ClassChoice? SelectedClass
        {
            get => _selectedClass;
            set { if (value != null && SetProperty(ref _selectedClass, value)) { _userPickedClass = true; ApplyFilter(); } }
        }
        public string SearchText { get => _searchText; set { if (SetProperty(ref _searchText, value ?? string.Empty)) _searchDebounce.Trigger(); } }

        /// <summary>
        /// Adds the saved model's predicted return to each item it covers. Without a model file, or when the file cannot
        /// be used, the rows are returned as they are and <see cref="ModelInfo"/> says why. Runs off the UI thread.
        /// </summary>
        private (List<ItemAnalysis> rows, bool hasModel, string info) ApplyModel(List<ItemAnalysis> rows, IReadOnlyList<ItemRow> items, string? scope)
        {
            var model = LoadModel(out var problem);
            if (model == null || _store == null || string.IsNullOrEmpty(scope))
                return (rows, false, problem ?? string.Empty);

            Dictionary<string, double> scores;
            try
            {
                var regionScope = items.Select(i => i.FieldScopes.GetValueOrDefault("regionMarketValue"))
                                       .FirstOrDefault(s => !string.IsNullOrEmpty(s));
                scores = ModelScorer.ScoreLatest(_store, scope, regionScope, model);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Scoring with the model failed");
                return (rows, false, "model scoring failed: " + ex.Message);
            }

            var days = model.TrainedSnapshots > 0 ? $", {model.TrainedSnapshots} snapshots" : string.Empty;
            var info = $"Model %: predicted return after {model.HorizonHours}h (after the 5% cut), trained {model.TrainedUtc.ToLocalTime():yyyy-MM-dd} on {model.TrainedRows} rows{days}. A guess, not a promise.";
            return (rows.Select(r => scores.TryGetValue(r.ItemKey, out var m) ? r with { ModelReturn = m } : r).ToList(), true, info);
        }

        /// <summary>
        /// Runs the analysis again when the model file was created, replaced or deleted since the last run (called by a
        /// timer), so a freshly trained model shows up without waiting for new auction data.
        /// </summary>
        public Task RefreshIfModelChanged()
        {
            if (_lastItems == null || ModelFileStamp() == _modelFileSeen)
                return Task.CompletedTask;
            _logger?.LogInformation("Model file changed; analysing again");
            return UpdateAsync(_lastItems, _lastScope);
        }

        /// <summary>
        /// Adds the disenchant value and profit to each row. TSM's tables are loaded once per data file path; when they
        /// can't be (or no item has a level) the rows stay blank and <paramref name="problem"/> says why.
        /// </summary>
        private List<ItemAnalysis> ApplyDisenchant(List<ItemAnalysis> rows, IReadOnlyList<ItemRow> items, string? appDataPath, out string? problem)
        {
            problem = null;
            if (_deTable == null || _deTablePath != appDataPath)
            {
                _deTable = AnotherViewer.Core.Disenchant.DisenchantTable.Load(appDataPath, out var lookedIn);
                _deTablePath = appDataPath;
                if (_deTable == null)
                {
                    problem = lookedIn.Length > 0
                        ? $"TSM's disenchant data not found in {lookedIn}."
                        : "TSM's disenchant data not found: no TSM data file is selected.";
                    return rows;
                }
            }
            if (_deTable.IsEmpty)
            {
                problem = "TSM's disenchant data has no entries for this game version.";
                return rows;
            }
            if (!items.Any(i => i.ItemLevel.HasValue))
            {
                problem = "No item levels known: download the item data again in Settings.";
                return rows;
            }

            var byId = new Dictionary<int, ItemRow>();
            foreach (var i in items)
                if (i.ItemId is int id) byId[id] = i;

            for (int n = 0; n < rows.Count; n++)
            {
                var r = rows[n];
                var de = AnotherViewer.Core.Disenchant.DisenchantCalculator.Value(r.Item, _deTable, byId);
                if (de == null) continue;
                rows[n] = r with
                {
                    DeValue = de.Value,
                    DeProfit = AnotherViewer.Core.Disenchant.DisenchantCalculator.Profit(de, r.Item.MinBuyout ?? 0),
                    DeDetail = de
                };
            }
            return rows;
        }

        private DateTime ModelFileStamp()
        {
            try { return System.IO.File.Exists(_modelPath) ? System.IO.File.GetLastWriteTimeUtc(_modelPath) : default; }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { return default; }
        }

        /// <summary>The saved model, re-read only when the file changed; null with a reason when there is none to use.</summary>
        private TreeModel? LoadModel(out string? problem)
        {
            problem = null;
            try
            {
                if (!System.IO.File.Exists(_modelPath))
                {
                    _model = null;
                    return null;   // no model is the normal case: say nothing
                }
                var stamp = System.IO.File.GetLastWriteTimeUtc(_modelPath);
                if (_model != null && stamp == _modelStamp)
                    return _model;
                _model = TreeModel.TryLoad(_modelPath, out problem);
                _modelStamp = stamp;
                if (_model == null && problem != null)
                {
                    _logger?.LogWarning("Model file not used: {Problem}", problem);
                    problem = "model file not used: " + problem;
                }
                return _model;
            }
            catch (Exception ex)
            {
                problem = "model file not used: " + ex.Message;
                return null;
            }
        }

        /// <summary>Recomputes the indicators for the given realm's items off the UI thread.</summary>
        public async Task UpdateAsync(IReadOnlyList<ItemRow> items, string? scope)
        {
            _lastItems = items;
            _lastScope = scope;
            _modelFileSeen = ModelFileStamp();
            int version = ++_version;
            IsBusy = true;
            try
            {
                var now = _clock();
                var appDataPath = AppDataPath;
                var (analysed, hasModel, modelInfo, deProblem) = await Task.Run(() =>
                {
                    var rows = AnalysisEngine.Analyze(items, scope ?? string.Empty, _store, now);
                    var modelled = ApplyModel(rows, items, scope);
                    var withDe = ApplyDisenchant(modelled.rows, items, appDataPath, out var deProblem);
                    return (withDe, modelled.hasModel, modelled.info, deProblem);
                });
                if (version != _version)
                    return;   // a newer request superseded this one

                ModelInfo = modelInfo;
                ModelHorizonHours = hasModel ? _model?.HorizonHours ?? 0 : 0;
                if (HasModel != hasModel)
                {
                    HasModel = hasModel;
                    ColumnsChanged?.Invoke(this, EventArgs.Empty);   // on the UI thread: the grid shows or hides the Model column
                }

                _all = analysed;
                _deProblem = deProblem;
                _byKey = analysed.GroupBy(a => a.ItemKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                var choices = ClassChoice.Build(analysed.Select(a => a.ClassId));
                // Follow the view's class until the user picks one themselves, so a realm without it only hides it for now
                var wantedClass = _userPickedClass ? _selectedClass.Id : _selectedView.ClassId;
                var keep = choices.FirstOrDefault(c => c.Id == wantedClass) ?? ClassChoice.All;
                ClassChoices = choices;
                _selectedClass = keep;
                OnPropertyChanged(nameof(SelectedClass));   // always: the combo box clears its selection when the list is replaced
                var withHistory = analysed.Count(a => a.Stats is { Count: >= PriceStats.MinSamples });
                var span = analysed.Where(a => a.Stats != null).Select(a => a.Stats!.SpanHours).DefaultIfEmpty(0).Max();
                _analysisStatus = withHistory == 0
                    ? $"{analysed.Count} items analysed. History statistics need at least {PriceStats.MinSamples} snapshots per item (about {span:F0} hours collected so far)."
                    : $"{analysed.Count} items analysed; {withHistory} have enough history ({span / 24:F1} days at most).";
                ApplyFilter();
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Analysis failed");
                if (version == _version)
                    Status = _analysisStatus = $"Analysis failed: {ex.Message}";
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
                ClassId: _selectedClass.Id,
                OnlyVendorFlips: _onlyVendorFlips,
                OnlyDisenchantFlips: _onlyDisenchantFlips);
            Status = _onlyVendorFlips && _all.Count > 0 && !_all.Any(a => a.VendorPrice.HasValue)
                ? "No vendor prices known: download the item data in Settings to find vendor flips."
                : _onlyDisenchantFlips && _all.Count > 0 && _deProblem != null
                    ? _deProblem
                    : _analysisStatus;
            Rows = Sort(filter.Apply(_all)).ToList();
            OnPropertyChanged(nameof(IsModified));
            ResetViewCommand.NotifyCanExecuteChanged();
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
