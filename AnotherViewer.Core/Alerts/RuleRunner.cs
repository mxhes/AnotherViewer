using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.Training;

namespace AnotherViewer.Core.Alerts
{
    /// <summary>
    /// Checks the watchlist, the scan rule and the model rule against a snapshot that was just stored, records the new
    /// alerts and the rule state, and tells the notifier. Used by the collector after every snapshot, and by the viewer
    /// when no collector is running. Never throws: a failing rule check must not turn a stored snapshot into a failure.
    /// </summary>
    public sealed class RuleRunner
    {
        private readonly HistoryStore _store;
        private readonly ILogger? _logger;
        private readonly Func<DateTimeOffset> _clock;

        /// <summary>History read by the scan statistics and the model; kept between snapshots so only new data is read.</summary>
        public SeriesCache Cache { get; }

        /// <summary>Where the saved model is read from for the model rule.</summary>
        public string ModelPath { get; set; } = ModelScorer.DefaultModelPath;

        /// <summary>Told about new alerts (e.g. Windows toasts); null = alerts are only stored.</summary>
        public IAlertNotifier? Notifier { get; set; }

        public RuleRunner(HistoryStore store, ILogger? logger = null, Func<DateTimeOffset>? clock = null)
        {
            _store = store;
            _logger = logger;
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            Cache = new SeriesCache(store);
        }

        /// <summary>
        /// Evaluates the rules on <paramref name="rows"/> (the item table of <paramref name="datasets"/>). Returns the new
        /// alerts (empty when nothing fired or the check failed).
        /// </summary>
        public IReadOnlyList<NewAlert> Run(List<Dataset> datasets, IReadOnlyList<ItemRow> rows)
        {
            try
            {
                var now = _clock();
                var watches = _store.GetWatches();
                var scan = _store.GetScanRule();
                var modelRule = _store.GetModelRule();
                var vendorRule = _store.GetVendorRule();
                var active = _store.GetActiveRuleKeys();
                if (watches.Count == 0 && !scan.Enabled && !modelRule.Enabled && !vendorRule.Enabled)
                {
                    if (active.Count > 0)
                        _store.SaveEvaluation(Array.Empty<NewAlert>(), new HashSet<string>(), now);
                    return Array.Empty<NewAlert>();
                }

                // Points older than any window used here are never needed again
                Cache.Prune((now - AnalysisEngine.HistoryWindow - TimeSpan.FromDays(1)).ToUnixTimeSeconds());

                IReadOnlyDictionary<(string, string), PriceStats>? stats = scan.Enabled ? ScanStatistics(rows, now) : null;

                IReadOnlyDictionary<(string scope, string itemKey), double>? scores = null;
                int horizon = 0;
                if (modelRule.Enabled)
                {
                    var model = TreeModel.TryLoad(ModelPath, out var problem);
                    if (model == null)
                        _logger?.LogWarning("Model alert rule is on but the model cannot be used: {Problem}", problem);
                    else
                    {
                        scores = ModelScorer.ScoreSnapshot(_store, datasets, model, Cache);
                        horizon = model.HorizonHours;
                    }
                }

                var result = AlertEvaluator.Evaluate(rows, watches, scan, active, modelRule, scores, horizon, stats, vendorRule);
                _store.SaveEvaluation(result.Alerts, result.ActiveKeys, now);

                foreach (var alert in result.Alerts)
                    _logger?.LogInformation("Alert ({Kind}) {Scope} {Item}: {Message}", alert.Kind, alert.Scope, alert.ItemKey, alert.Message);

                if (result.Alerts.Count > 0 && Notifier != null)
                {
                    try { Notifier.Notify(result.Alerts); }
                    catch (Exception ex) { _logger?.LogWarning(ex, "Alert notification failed"); }
                }
                return result.Alerts;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Evaluating alert rules failed");
                return Array.Empty<NewAlert>();
            }
        }

        /// <summary>The Analysis tab's 7-day minimum-buyout statistics for every realm in <paramref name="rows"/>.</summary>
        private Dictionary<(string, string), PriceStats> ScanStatistics(IReadOnlyList<ItemRow> rows, DateTimeOffset now)
        {
            var result = new Dictionary<(string, string), PriceStats>();
            long from = (now - AnalysisEngine.HistoryWindow).ToUnixTimeSeconds();
            foreach (var scope in rows.Select(r => r.Scope).Distinct(StringComparer.Ordinal))
            {
                foreach (var (itemKey, points) in Cache.Query(scope, "minBuyout", from))
                {
                    var stats = PriceStats.Compute(points);
                    if (stats != null)
                        result[(scope, itemKey)] = stats;
                }
            }
            return result;
        }
    }
}
