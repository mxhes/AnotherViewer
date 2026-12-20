using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>One row of the Overview tab: a field with its raw value and the formatted value.</summary>
    public class FieldOverviewRow
    {
        public string Field { get; set; } = string.Empty;
        public string CopperValue { get; set; } = string.Empty;
        public string FormattedValue { get; set; } = string.Empty;
    }

    public sealed record TimeframeOption(string Display, HistoryTimeframe Value);

    /// <summary>A tickable field of the history overlay.</summary>
    public sealed class ChartFieldOption : ObservableObject
    {
        private readonly Action<ChartFieldOption> _changed;
        private bool _isChecked;

        public ChartFieldOption(string field, bool isChecked, Action<ChartFieldOption> changed)
        {
            Field = field;
            DisplayName = FieldCatalog.DisplayName(field);
            _isChecked = isChecked;
            _changed = changed;
        }

        public string Field { get; }
        public string DisplayName { get; }

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (SetProperty(ref _isChecked, value))
                    _changed(this);
            }
        }
    }

    /// <summary>
    /// Everything shown for the selected item: overview, raw sources and the history overlay. The view
    /// only draws <see cref="ChartSeries"/> (raised through <see cref="ChartChanged"/>).
    /// </summary>
    public sealed class ItemDetailViewModel : ObservableObject
    {
        private readonly HistoryStore? _store;
        private readonly ILogger? _logger;
        private readonly IUserDialogs _dialogs;
        // Fields the user has ticked; kept across items
        private readonly HashSet<string> _chartFields = new(FieldCatalog.DefaultChartFields, StringComparer.Ordinal);
        private bool _rebuilding;

        private ItemRow? _item;
        private IReadOnlyList<FieldOverviewRow> _overview = Array.Empty<FieldOverviewRow>();
        private string _rawText = string.Empty;
        private HistoryTimeframe _selectedTimeframe = HistoryTimeframe.All;
        private bool _normalize;
        private bool _showBands;
        private bool _showTypicalRange;
        private double? _modelReturn;
        private int _modelHorizonHours;
        private IReadOnlyList<ChartSeries> _chartSeries = Array.Empty<ChartSeries>();
        private string _chartMessage = "Select an item to view its history.";

        public ItemDetailViewModel(HistoryStore? store, IUserDialogs dialogs, ILogger? logger = null)
        {
            _store = store;
            _dialogs = dialogs;
            _logger = logger;
            ExportHistoryCommand = new RelayCommand(ExportHistory);
            ClearHistoryCommand = new RelayCommand(ClearHistory);
        }

        /// <summary>Supplies extra Overview rows for an item key (your own sales and purchases from the ledger); null = none.</summary>
        public Func<string, IReadOnlyList<FieldOverviewRow>>? PersonalRows { get; set; }

        public ItemRow? Item => _item;
        public string ChartTitle => _item?.Name ?? string.Empty;

        public IReadOnlyList<TimeframeOption> Timeframes { get; } = new[]
        {
            new TimeframeOption("Last 24 hours", HistoryTimeframe.Last24Hours),
            new TimeframeOption("Last 7 days", HistoryTimeframe.Last7Days),
            new TimeframeOption("Last 30 days", HistoryTimeframe.Last30Days),
            new TimeframeOption("Last 90 days", HistoryTimeframe.Last90Days),
            new TimeframeOption("All", HistoryTimeframe.All),
        };

        public ObservableCollection<ChartFieldOption> FieldOptions { get; } = new();

        public IReadOnlyList<FieldOverviewRow> Overview { get => _overview; private set => SetProperty(ref _overview, value); }
        public string RawText { get => _rawText; private set => SetProperty(ref _rawText, value); }

        public HistoryTimeframe SelectedTimeframe
        {
            get => _selectedTimeframe;
            set { if (SetProperty(ref _selectedTimeframe, value)) RebuildChart(); }
        }

        public bool Normalize
        {
            get => _normalize;
            set { if (SetProperty(ref _normalize, value)) RebuildChart(); }
        }

        /// <summary>Draws min/mean/max lines for every series. Only changes the drawing, not the loaded history.</summary>
        public bool ShowBands
        {
            get => _showBands;
            set { if (SetProperty(ref _showBands, value)) ChartChanged?.Invoke(this, EventArgs.Empty); }
        }

        /// <summary>Shades the rolling median ± 1 sd around every series. Only changes the drawing, not the loaded history.</summary>
        public bool ShowTypicalRange
        {
            get => _showTypicalRange;
            set { if (SetProperty(ref _showTypicalRange, value)) ChartChanged?.Invoke(this, EventArgs.Empty); }
        }

        /// <summary>
        /// The model's dashed forecast on the Min Buyout series, or null when there is none to draw (no score, no Min Buyout
        /// shown, Normalize on, or the newest point is older than the horizon).
        /// </summary>
        public ForecastLine? Forecast =>
            ChartForecast.For(_chartSeries, _modelReturn, _modelHorizonHours, _normalize, DateTimeOffset.UtcNow);

        /// <summary>Gives the shown item's predicted return (null when it has no score) and the model's horizon.</summary>
        public void SetModelForecast(double? modelReturn, int horizonHours)
        {
            _modelReturn = modelReturn;
            _modelHorizonHours = horizonHours;
            OnPropertyChanged(nameof(Forecast));
            ChartChanged?.Invoke(this, EventArgs.Empty);
        }

        public IReadOnlyList<ChartSeries> ChartSeries { get => _chartSeries; private set => SetProperty(ref _chartSeries, value); }
        public string ChartMessage { get => _chartMessage; private set => SetProperty(ref _chartMessage, value); }

        /// <summary>Raised whenever the series to draw (or the message to show instead) changed.</summary>
        public event EventHandler? ChartChanged;

        public IRelayCommand ExportHistoryCommand { get; }
        public IRelayCommand ClearHistoryCommand { get; }

        public void Show(ItemRow item, AnotherViewer.Core.Disenchant.DisenchantResult? disenchant = null)
        {
            _item = item;
            _modelReturn = null;   // the previous item's score must not follow to this one
            OnPropertyChanged(nameof(Item));
            OnPropertyChanged(nameof(ChartTitle));

            Overview = item.Values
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
            if (item.VendorSellPrice is long vendor)
                Overview = Overview.Append(new FieldOverviewRow
                {
                    Field = "Vendor price",
                    CopperValue = vendor.ToString(),
                    FormattedValue = PriceFormatter.Format(vendor)
                }).ToList();
            if (PersonalRows != null)
            {
                try { Overview = Overview.Concat(PersonalRows(item.ItemKey)).ToList(); }
                catch (Exception ex) { _logger?.LogWarning(ex, "Could not read your history of item {ItemKey}", item.ItemKey); }
            }
            if (disenchant != null)
                Overview = Overview.Append(new FieldOverviewRow
                {
                    Field = "Disenchant",
                    CopperValue = disenchant.Value.ToString(),
                    FormattedValue = DescribeDisenchant(item, disenchant)
                }).ToList();

            // Raw tab: the dataset tags and download times that fed this row
            var raw = new StringBuilder();
            raw.AppendLine($"Item Key: {item.ItemKey}");
            raw.AppendLine($"Scope: {item.Scope}");
            foreach (var source in item.SourceDatasets.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var local = source.Value > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(source.Value).LocalDateTime.ToString("g")
                    : "(unknown)";
                raw.AppendLine($"{source.Key}: downloadTime {local}");
            }
            RawText = raw.ToString();

            _rebuilding = true;
            try
            {
                FieldOptions.Clear();
                foreach (var field in FieldCatalog.Sort(item.Values.Keys))
                    FieldOptions.Add(new ChartFieldOption(field, _chartFields.Contains(field), OnFieldToggled));
            }
            finally { _rebuilding = false; }

            RebuildChart();
        }

        private static string DescribeDisenchant(ItemRow item, AnotherViewer.Core.Disenchant.DisenchantResult de)
        {
            string NameOf(int id) => item.NameProvider != null && item.NameProvider.TryGetName(id.ToString(), out var n) ? n : $"Item {id}";
            var parts = de.Materials.Select(m => $"{m.Amount.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture)} × {NameOf(m.MaterialId)}");
            return $"≈ {PriceFormatter.Format(de.Value)}: {string.Join(", ", parts)}";
        }

        private void OnFieldToggled(ChartFieldOption option)
        {
            if (_rebuilding) return;
            if (option.IsChecked) _chartFields.Add(option.Field);
            else _chartFields.Remove(option.Field);
            RebuildChart();
        }

        public void RebuildChart()
        {
            var series = (IReadOnlyList<ChartSeries>)Array.Empty<ChartSeries>();
            string message = string.Empty;

            if (_item == null)
                message = "Select an item to view its history.";
            else if (_store == null)
                message = "History storage is not available.";
            else
            {
                var shown = FieldCatalog.Sort(_item.Values.Keys.Where(_chartFields.Contains)).ToList();
                if (shown.Count == 0)
                    message = "Tick at least one field to draw.";
                else
                {
                    try
                    {
                        var built = HistoryChartData.Build(_store, _item.Scope, _item.ItemKey, shown,
                            HistoryTimeframes.FromTime(_selectedTimeframe, DateTimeOffset.UtcNow), _normalize, _item.FieldScopes);
                        if (built.Count == 0)
                            message = "No stored history for the selected fields in this timeframe yet.";
                        else
                        {
                            series = built;
                            if (built.Max(s => s.Points.Count) < 2)
                                message = "Only one snapshot so far. History builds each time the data changes.";
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogError(ex, "Failed to query history");
                        message = $"History query failed: {ex.Message}";
                    }
                }
            }

            ChartSeries = series;
            OnPropertyChanged(nameof(Forecast));
            ChartMessage = message;
            ChartChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ExportHistory()
        {
            if (_item == null || _store == null)
            {
                _dialogs.Info("Select an item first.", "Export History");
                return;
            }

            try
            {
                var path = _dialogs.PickSaveFile("CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                    $"history_{_item.ItemKey.Replace(':', '_')}.csv");
                if (path == null) return;

                int count;
                using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
                    count = HistoryCsv.Write(writer, _store, _item);
                _dialogs.Info($"Exported {count} history points.", "Export History");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error exporting history");
                _dialogs.Error($"Error exporting history: {ex.Message}", "Error");
            }
        }

        private void ClearHistory()
        {
            try
            {
                if (!_dialogs.Confirm("Are you sure you want to clear the history database?", "Confirm Clear History"))
                    return;
                if (_store == null)
                {
                    _dialogs.Warning("History storage is not available.", "Clear History");
                    return;
                }

                _store.ClearAll();
                RebuildChart();
                _dialogs.Info("History cleared successfully!", "Clear Complete");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error during history clear");
                _dialogs.Error($"Error clearing history: {ex.Message}", "Error");
            }
        }
    }
}
