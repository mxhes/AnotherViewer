using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace TsmViewer.Core
{
    /// <summary>Parses the data file and stores a snapshot whenever its dataset timestamps change.</summary>
    public sealed class SnapshotCollector
    {
        private readonly string _file;
        private readonly HistoryStore _store;
        private readonly ILogger _logger;
        private string? _lastSignature;
        private DateTimeOffset _lastThinned = DateTimeOffset.MinValue;

        /// <summary>Retention policy applied by <see cref="ThinIfDue"/>; null disables thinning.</summary>
        public RetentionPolicy? Retention { get; set; }

        public SnapshotCollector(string file, HistoryStore store, ILogger logger)
        {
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

        /// <summary>Runs until the process is stopped: file watcher plus a periodic poll as a safety net.</summary>
        public void Run(TimeSpan pollInterval)
        {
            using var wake = new AutoResetEvent(false);
            FileSystemWatcher? watcher = null;

            try
            {
                var dir = Path.GetDirectoryName(_file);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    watcher = new FileSystemWatcher(dir, Path.GetFileName(_file))
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                        EnableRaisingEvents = true
                    };
                    watcher.Changed += (_, _) => wake.Set();
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "File watcher unavailable; relying on polling");
            }

            using (watcher)
            {
                while (true)
                {
                    bool signalled = wake.WaitOne(pollInterval);
                    if (signalled)
                    {
                        // Debounce: wait until the writer has been quiet for 3 seconds
                        while (wake.WaitOne(TimeSpan.FromSeconds(3))) { }
                    }
                    CollectIfChanged();
                    ThinIfDue();
                }
            }
        }
    }
}
