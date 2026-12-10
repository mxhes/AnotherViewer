using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.Training;

namespace AnotherViewer.Core
{
    /// <summary>Parses the data file and stores a snapshot whenever its dataset timestamps change.</summary>
    public sealed class SnapshotCollector
    {
        private readonly string _file;
        private readonly HistoryStore _store;
        private readonly ILogger _logger;
        private readonly ItemTableBuilder _builder;
        private string? _lastSignature;
        private DateTimeOffset _lastThinned = DateTimeOffset.MinValue;

        /// <summary>Where the saved model is read from for the model alert rule (the viewer's default location).</summary>
        public string ModelPath { get; set; } = ModelScorer.DefaultModelPath;

        /// <summary>Retention policy applied by <see cref="ThinIfDue"/>; null disables thinning.</summary>
        public RetentionPolicy? Retention { get; set; }

        /// <summary>Told about new alerts after a snapshot is stored (e.g. Windows toasts); null = alerts are only stored.</summary>
        public IAlertNotifier? Notifier { get; set; }

        /// <param name="builder">Builds the item table alerts are evaluated on (give it a name provider to get readable alert messages).</param>
        public SnapshotCollector(string file, HistoryStore store, ILogger logger, ItemTableBuilder? builder = null)
        {
            _builder = builder ?? new ItemTableBuilder();
            _file = file;
            _store = store;
            _logger = logger;
        }

        /// <summary>Thins old history at most once every 24 hours. Returns the result when it ran.</summary>
        public ThinResult? ThinIfDue(DateTimeOffset? now = null)
        {
            var time = now ?? DateTimeOffset.UtcNow;
            if (Retention == null || time - _lastThinned < TimeSpan.FromHours(24))
                return null;

            try
            {
                var result = _store.Thin(Retention, time);
                _lastThinned = time;
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Thinning failed; will retry on the next trigger");
                return null;
            }
        }

        /// <summary>Returns true if a new snapshot was written.</summary>
        public bool CollectIfChanged()
        {
            try
            {
                var parse = AppDataParser.ParseFile(_file, _logger);
                var datasets = parse.Datasets.Where(d => d.Tag != "APP_INFO").ToList();
                if (datasets.Count == 0)
                {
                    _logger.LogWarning("No datasets parsed from {File}; TSM may still be writing it", _file);
                    return false;
                }

                var signature = string.Join(";", datasets
                    .OrderBy(d => d.Tag, StringComparer.Ordinal).ThenBy(d => d.Scope, StringComparer.Ordinal)
                    .Select(d => $"{d.Tag}|{d.Scope}|{d.DownloadTime}"));
                if (signature == _lastSignature)
                    return false;

                _store.InsertDatasetValues(datasets);
                _lastSignature = signature;
                EvaluateRules(datasets);
                _logger.LogInformation("Snapshot collected: {Count} datasets, {Skipped} skipped rows",
                    datasets.Count, parse.SkippedRowCount);
                return true;
            }
            catch (Exception ex)
            {
                // Locked/partial files are normal while TSM writes; try again on the next trigger
                _logger.LogWarning(ex, "Collection attempt failed");
                return false;
            }
        }

        /// <summary>
        /// Checks the watchlist and scan rule against the snapshot just stored, records new alerts and notifies.
        /// Never throws: a failure here must not turn a stored snapshot into a failed collection.
        /// </summary>
        private void EvaluateRules(List<Dataset> datasets)
        {
            try
            {
                var watches = _store.GetWatches();
                var scan = _store.GetScanRule();
                var modelRule = _store.GetModelRule();
                var active = _store.GetActiveRuleKeys();
                if (watches.Count == 0 && !scan.Enabled && !modelRule.Enabled)
                {
                    if (active.Count > 0)
                        _store.SaveEvaluation(Array.Empty<NewAlert>(), new HashSet<string>(), DateTimeOffset.UtcNow);
                    return;
                }

                var rows = _builder.BuildItemTable(datasets);
                IReadOnlyDictionary<(string scope, string itemKey), double>? scores = null;
                int horizon = 0;
                if (modelRule.Enabled)
                {
                    var model = TreeModel.TryLoad(ModelPath, out var problem);
                    if (model == null)
                        _logger.LogWarning("Model alert rule is on but the model cannot be used: {Problem}", problem);
                    else
                    {
                        scores = ModelScorer.ScoreSnapshot(_store, datasets, model);
                        horizon = model.HorizonHours;
                    }
                }
                var result = AlertEvaluator.Evaluate(rows, watches, scan, active, modelRule, scores, horizon);
                _store.SaveEvaluation(result.Alerts, result.ActiveKeys, DateTimeOffset.UtcNow);

                foreach (var alert in result.Alerts)
                    _logger.LogInformation("Alert ({Kind}) {Scope} {Item}: {Message}", alert.Kind, alert.Scope, alert.ItemKey, alert.Message);

                if (result.Alerts.Count > 0 && Notifier != null)
                {
                    try { Notifier.Notify(result.Alerts); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Alert notification failed"); }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Evaluating alert rules failed");
            }
        }

        /// <summary>
        /// Runs until <paramref name="cancellation"/> is signalled: file watcher plus a periodic poll as a safety net.
        /// Cancelling lets a collection or thinning that is already running finish, then returns.
        /// </summary>
        public void Run(TimeSpan pollInterval, CancellationToken cancellation = default)
        {
            using var wake = new AutoResetEvent(false);
            FileSystemWatcher? watcher = null;

            try
            {
                watcher = DataFileWatcher.Watch(_file, () => wake.Set());
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "File watcher unavailable; relying on polling");
            }

            var handles = new[] { wake, cancellation.WaitHandle };
            using (watcher)
            {
                while (!cancellation.IsCancellationRequested)
                {
                    int which = WaitHandle.WaitAny(handles, pollInterval);
                    if (which == 1)
                        break;
                    if (which == 0)
                    {
                        // Debounce: wait until the writer has been quiet for 3 seconds
                        int next;
                        while ((next = WaitHandle.WaitAny(handles, TimeSpan.FromSeconds(3))) == 0) { }
                        if (next == 1)
                            break;
                    }
                    CollectIfChanged();
                    ThinIfDue();
                }
            }

            _logger.LogInformation("Collector stopped");
        }
    }
}
