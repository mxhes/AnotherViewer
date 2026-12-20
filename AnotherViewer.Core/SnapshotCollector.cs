using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>Parses the data file and stores a snapshot whenever its dataset timestamps change.</summary>
    public sealed class SnapshotCollector
    {
        private readonly HistoryStore _store;
        private readonly ILogger _logger;
        private readonly RuleRunner _rules;
        private string _file;
        private ItemTableBuilder _builder;
        private string? _lastSignature;
        // write time and length of the file the signature came from: an unchanged file is not parsed again every poll
        private (DateTime WriteUtc, long Length)? _lastStamp;
        private DateTimeOffset _lastThinned = DateTimeOffset.MinValue;
        private readonly AutoResetEvent _check = new AutoResetEvent(false);

        /// <summary>What the collector is doing, for a tray icon or other UI.</summary>
        public CollectorStatus Status { get; init; } = new CollectorStatus();

        /// <summary>While true nothing is collected, thinned or alerted. Unpausing triggers a cycle at once.</summary>
        public bool Paused
        {
            get => Status.Paused;
            set
            {
                bool was = Status.Paused;
                Status.Paused = value;
                if (was && !value)
                    RequestCheck();
            }
        }

        /// <summary>Makes <see cref="Run"/> start a cycle now, without the quiet-period wait. Safe before and after Run.</summary>
        public void RequestCheck()
        {
            try { _check.Set(); } catch (ObjectDisposedException) { }
        }

        /// <summary>Where the saved model is read from for the model alert rule (the viewer's default location).</summary>
        public string ModelPath { get => _rules.ModelPath; set => _rules.ModelPath = value; }

        /// <summary>Retention policy applied by <see cref="ThinIfDue"/>; null disables thinning.</summary>
        public RetentionPolicy? Retention { get; set; }

        /// <summary>Told about new alerts after a snapshot is stored (e.g. Windows toasts); null = alerts are only stored.</summary>
        public IAlertNotifier? Notifier { get => _rules.Notifier; set => _rules.Notifier = value; }

        /// <summary>
        /// Called by <see cref="Run"/> before every collection, so the host can pick up changed settings (see
        /// <see cref="Reconfigure"/>). Exceptions are logged and ignored.
        /// </summary>
        public Action? BeforeCycle { get; set; }

        /// <summary>The data file currently collected from.</summary>
        public string File => _file;

        /// <param name="builder">Builds the item table alerts are evaluated on (give it a name provider to get readable alert messages).</param>
        public SnapshotCollector(string file, HistoryStore store, ILogger logger, ItemTableBuilder? builder = null)
        {
            _builder = builder ?? new ItemTableBuilder();
            _file = file;
            _store = store;
            _logger = logger;
            _rules = new RuleRunner(store, logger);
        }

        /// <summary>
        /// Switches to another data file and/or item table builder (e.g. after the settings changed). A new file is
        /// collected from at once on the next cycle, and <see cref="Run"/> moves its file watcher to it.
        /// </summary>
        public void Reconfigure(string file, ItemTableBuilder? builder = null)
        {
            if (!string.Equals(file, _file, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation("Data file changed: now collecting from {File}", file);
                _file = file;
                _lastSignature = null;
            }
            if (builder != null)
                _builder = builder;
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
                _rules.Cache.Clear();   // thinning rewrote old history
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
            if (Paused)
                return false;
            try
            {
                var stamp = FileStamp(_file);
                if (_lastSignature != null && stamp != null && stamp == _lastStamp)
                {
                    Status.CheckedOk();
                    return false;
                }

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
                {
                    _lastStamp = stamp;
                    Status.CheckedOk();
                    return false;
                }

                _store.InsertDatasetValues(datasets);
                _lastSignature = signature;
                _lastStamp = stamp;
                int items = EvaluateRules(datasets);
                Status.Snapshot(DateTimeOffset.Now, items);
                _logger.LogInformation("Snapshot collected: {Count} datasets, {Skipped} skipped rows",
                    datasets.Count, parse.SkippedRowCount);
                return true;
            }
            catch (Exception ex)
            {
                // Locked/partial files are normal while TSM writes; try again on the next trigger
                _logger.LogWarning(ex, "Collection attempt failed");
                Status.Failed(ex.Message);
                return false;
            }
        }

        private static (DateTime, long)? FileStamp(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists ? (info.LastWriteTimeUtc, info.Length) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }

        /// <summary>Checks the alert rules against the snapshot just stored; returns the item count. Never throws.</summary>
        private int EvaluateRules(List<Dataset> datasets)
        {
            try
            {
                var table = _builder.BuildItemTable(datasets);
                _rules.Run(datasets, table);
                return table.Count;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Evaluating alert rules failed");
                return 0;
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
            string? watched = null;

            void Arm()
            {
                bool sameFile = string.Equals(watched, _file, StringComparison.OrdinalIgnoreCase);
                watcher?.Dispose();
                watcher = null;
                watched = _file;
                try
                {
                    // an event already in flight can arrive after Run disposed the event; that must not end the process
                    watcher = DataFileWatcher.Watch(_file, () => { try { wake.Set(); } catch (ObjectDisposedException) { } });
                    if (watcher == null && !sameFile)   // retried every cycle: say it once per file
                        _logger.LogWarning("The folder of {File} does not exist; relying on polling", _file);
                }
                catch (Exception ex)
                {
                    if (!sameFile)
                        _logger.LogWarning(ex, "File watcher unavailable; relying on polling");
                }
            }

            Arm();
            var handles = new WaitHandle[] { wake, cancellation.WaitHandle, _check };
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    int which = WaitHandle.WaitAny(handles, pollInterval);
                    if (which == 1)
                        break;
                    if (which == 0)   // 2 = Check now: no quiet period
                    {
                        // Debounce: wait until the writer has been quiet for 3 seconds
                        int next;
                        while ((next = WaitHandle.WaitAny(handles, TimeSpan.FromSeconds(3))) == 0) { }
                        if (next == 1)
                            break;
                    }

                    if (Paused)
                        continue;   // a file change while paused is picked up after unpausing (RequestCheck)

                    try { BeforeCycle?.Invoke(); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Reloading the settings failed"); }
                    // a new file, or a watcher that could not start (folder missing at the time): watch again
                    if (!string.Equals(watched, _file, StringComparison.OrdinalIgnoreCase) || watcher == null)
                        Arm();

                    CollectIfChanged();
                    ThinIfDue();
                }
            }
            finally
            {
                watcher?.Dispose();
            }

            _logger.LogInformation("Collector stopped");
        }
    }
}
