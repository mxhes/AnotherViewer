using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>One editable row of the watchlist; every edit is saved straight away.</summary>
    public sealed class WatchRowViewModel : ObservableObject
    {
        private readonly Action<WatchRowViewModel> _changed;
        private double? _belowGold;
        private double? _aboveGold;
        private bool _enabled;

        internal WatchRowViewModel(WatchRule rule, string name, Action<WatchRowViewModel> changed)
        {
            Scope = rule.Scope;
            ItemKey = rule.ItemKey;
            Name = name;
            _belowGold = ToGold(rule.BelowCopper);
            _aboveGold = ToGold(rule.AboveCopper);
            _enabled = rule.Enabled;
            _changed = changed;
        }

        public string Scope { get; }
        public string ItemKey { get; }
        public string Name { get; }

        public double? BelowGold { get => _belowGold; set { if (SetProperty(ref _belowGold, value)) _changed(this); } }
        public double? AboveGold { get => _aboveGold; set { if (SetProperty(ref _aboveGold, value)) _changed(this); } }
        public bool Enabled { get => _enabled; set { if (SetProperty(ref _enabled, value)) _changed(this); } }

        public WatchRule ToRule() => new(Scope, ItemKey, ToCopper(_belowGold), ToCopper(_aboveGold), _enabled);

        private static double? ToGold(long? copper) => copper.HasValue ? copper.Value / 10000.0 : null;
        private static long? ToCopper(double? gold) =>
            gold.HasValue && !double.IsNaN(gold.Value) && !double.IsInfinity(gold.Value) && gold.Value >= 0
                ? (long)Math.Round(gold.Value * 10000)
                : null;
    }

    /// <summary>The Watchlist tab: items with price-below/above rules plus the global scan rule.</summary>
    public sealed class WatchlistViewModel : ObservableObject
    {
        private readonly HistoryStore? _store;
        private readonly ILogger? _logger;
        private bool _loading;
        private bool _scanEnabled;
        private double _scanMinDealPercent = ScanRule.Default.MinDealPercent;
        private double _scanMinSoldPerDay = ScanRule.Default.MinSoldPerDay;
        private bool _vendorEnabled;
        private long _vendorMinCopper = VendorRule.Default.MinProfitCopper;
        private bool _modelEnabled;
        private double _modelMinPercent = ModelRule.Default.MinPredictedPercent;
        private int _modelMaxPerSnapshot = ModelRule.Default.MaxPerSnapshot;

        public WatchlistViewModel(HistoryStore? store, ILogger? logger = null)
        {
            _store = store;
            _logger = logger;
            AddCommand = new RelayCommand<ItemRow>(item => { if (item != null) Add(item); });
            RemoveCommand = new RelayCommand<WatchRowViewModel>(row => { if (row != null) Remove(row); });

            if (store != null)
            {
                _loading = true;
                try
                {
                    var scan = Try(store.GetScanRule) ?? ScanRule.Default;
                    _scanEnabled = scan.Enabled;
                    _scanMinDealPercent = scan.MinDealPercent;
                    _scanMinSoldPerDay = scan.MinSoldPerDay;
                    var vendor = Try(store.GetVendorRule) ?? VendorRule.Default;
                    _vendorEnabled = vendor.Enabled;
                    _vendorMinCopper = vendor.MinProfitCopper;
                    var model = Try(store.GetModelRule) ?? ModelRule.Default;
                    _modelEnabled = model.Enabled;
                    _modelMinPercent = model.MinPredictedPercent;
                    _modelMaxPerSnapshot = model.MaxPerSnapshot;
                }
                finally { _loading = false; }
            }
        }

        public ObservableCollection<WatchRowViewModel> Rows { get; } = new();

        private IReadOnlyList<WatchRowViewModel> _selectedRows = Array.Empty<WatchRowViewModel>();

        /// <summary>The rows highlighted in the grid (the window reports its selection here).</summary>
        public IReadOnlyList<WatchRowViewModel> SelectedRows => _selectedRows;
        public void SetSelectedRows(IEnumerable<WatchRowViewModel> rows) => _selectedRows = rows.ToList();
        public IRelayCommand<ItemRow> AddCommand { get; }
        public IRelayCommand<WatchRowViewModel> RemoveCommand { get; }

        public bool ScanEnabled { get => _scanEnabled; set { if (SetProperty(ref _scanEnabled, value)) SaveScan(); } }
        public double ScanMinDealPercent { get => _scanMinDealPercent; set { if (SetProperty(ref _scanMinDealPercent, value)) SaveScan(); } }
        public double ScanMinSoldPerDay { get => _scanMinSoldPerDay; set { if (SetProperty(ref _scanMinSoldPerDay, value)) SaveScan(); } }

        public bool VendorEnabled { get => _vendorEnabled; set { if (SetProperty(ref _vendorEnabled, value)) SaveVendor(); } }
        /// <summary>Smallest vendor profit per item that alerts, in gold.</summary>
        public double VendorMinGold
        {
            get => _vendorMinCopper / 10000.0;
            set
            {
                long copper = (long)Math.Round(AnalysisViews.CleanAmount(value) * 10000);
                if (SetProperty(ref _vendorMinCopper, copper, nameof(VendorMinGold))) SaveVendor();
            }
        }

        public bool ModelEnabled { get => _modelEnabled; set { if (SetProperty(ref _modelEnabled, value)) SaveModel(); } }
        public double ModelMinPercent { get => _modelMinPercent; set { if (SetProperty(ref _modelMinPercent, value)) SaveModel(); } }
        public int ModelMaxPerSnapshot { get => _modelMaxPerSnapshot; set { if (SetProperty(ref _modelMaxPerSnapshot, Math.Max(0, value))) SaveModel(); } }

        public bool Contains(string scope, string itemKey) =>
            Rows.Any(r => r.Scope == scope && r.ItemKey == itemKey);

        /// <summary>Watches the item (no prices yet, enabled). Does nothing if it is already watched or there is no store.</summary>
        public void Add(ItemRow item)
        {
            if (_store == null || Contains(item.Scope, item.ItemKey))
                return;
            var rule = new WatchRule(item.Scope, item.ItemKey, null, null, true);
            Try(() => _store.UpsertWatch(rule));
            Rows.Add(new WatchRowViewModel(rule, item.Name, OnRowChanged));
        }

        public void Remove(WatchRowViewModel row)
        {
            if (_store == null) return;
            Try(() => _store.RemoveWatch(row.Scope, row.ItemKey));
            Rows.Remove(row);
        }

        /// <summary>Reloads the rows from the database; <paramref name="nameLookup"/> supplies item names (null = unknown).</summary>
        public void Reload(Func<string, string, string?> nameLookup)
        {
            if (_store == null) return;
            var rules = Try(_store.GetWatches);
            if (rules == null) return;

            Rows.Clear();
            foreach (var rule in rules)
                Rows.Add(new WatchRowViewModel(rule, nameLookup(rule.Scope, rule.ItemKey) ?? rule.ItemKey, OnRowChanged));
        }

        private void OnRowChanged(WatchRowViewModel row)
        {
            if (_store != null)
                Try(() => _store.UpsertWatch(row.ToRule()));
        }

        private void SaveScan()
        {
            if (_loading || _store == null) return;
            Try(() => _store.SaveScanRule(new ScanRule(_scanEnabled, _scanMinDealPercent, _scanMinSoldPerDay)));
        }

        private void SaveVendor()
        {
            if (_loading || _store == null) return;
            Try(() => _store.SaveVendorRule(new VendorRule(_vendorEnabled, _vendorMinCopper)));
        }

        private void SaveModel()
        {
            if (_loading || _store == null) return;
            Try(() => _store.SaveModelRule(new ModelRule(_modelEnabled, _modelMinPercent, _modelMaxPerSnapshot)));
        }

        private void Try(Action action) => Try<object?>(() => { action(); return null; });

        private T? Try<T>(Func<T> func)
        {
            try { return func(); }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Watchlist database operation failed");
                return default;
            }
        }
    }
}
