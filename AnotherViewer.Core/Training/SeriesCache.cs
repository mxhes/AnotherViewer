using System;
using System.Collections.Generic;
using System.Linq;

namespace AnotherViewer.Core.Training
{
    /// <summary>
    /// Keeps recently read history series in memory so a long-running process (the collector) does not read the same
    /// days of history again after every snapshot. Each refresh re-reads only the newest <see cref="Overlap"/> of a
    /// series, which also picks up a dataset that arrived a little out of order. Call <see cref="Prune"/> now and then
    /// to drop old points, and <see cref="Clear"/> after anything that rewrites old history (thinning, clearing).
    /// </summary>
    public sealed class SeriesCache
    {
        /// <summary>How much of the newest history is read again on every refresh.</summary>
        public static readonly TimeSpan Overlap = TimeSpan.FromHours(24);

        private sealed class Entry
        {
            public long From;
            public long Newest = long.MinValue;
            public Dictionary<string, List<(long downloadTime, long value)>> Series = new(StringComparer.Ordinal);
        }

        private readonly HistoryStore _store;
        private readonly Dictionary<(string scope, string field), Entry> _entries = new();

        public SeriesCache(HistoryStore store) => _store = store;

        /// <summary>Number of database reads done so far (for tests and diagnostics).</summary>
        public int StoreReads { get; private set; }

        /// <summary>
        /// Same result as <see cref="HistoryStore.QueryFieldForScope"/>: every item's points of <paramref name="field"/>
        /// at or after <paramref name="fromTime"/>, ordered by time. The lists are copies the caller may keep.
        /// </summary>
        public Dictionary<string, List<(long downloadTime, long value)>> Query(string scope, string field, long fromTime)
        {
            if (!_entries.TryGetValue((scope, field), out var entry) || fromTime < entry.From)
            {
                entry = new Entry { From = fromTime, Series = Read(scope, field, fromTime) };
                _entries[(scope, field)] = entry;
            }
            else
            {
                long again = entry.Newest == long.MinValue
                    ? entry.From
                    : Math.Max(entry.From, entry.Newest - (long)Overlap.TotalSeconds);
                var fresh = Read(scope, field, again);
                foreach (var list in entry.Series.Values)
                    list.RemoveAll(p => p.downloadTime >= again);
                foreach (var (key, points) in fresh)
                {
                    if (!entry.Series.TryGetValue(key, out var list))
                        entry.Series[key] = list = new List<(long, long)>();
                    list.AddRange(points);
                }
                foreach (var key in entry.Series.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList())
                    entry.Series.Remove(key);
            }

            entry.Newest = entry.Series.Values.Select(l => l[^1].downloadTime).DefaultIfEmpty(long.MinValue).Max();

            var result = new Dictionary<string, List<(long downloadTime, long value)>>(StringComparer.Ordinal);
            foreach (var (key, list) in entry.Series)
            {
                var copy = fromTime <= entry.From ? new List<(long, long)>(list) : list.Where(p => p.downloadTime >= fromTime).ToList();
                if (copy.Count > 0)
                    result[key] = copy;
            }
            return result;
        }

        /// <summary>Forgets points older than <paramref name="keepFrom"/>; a later query reaching further back reads the store again.</summary>
        public void Prune(long keepFrom)
        {
            foreach (var entry in _entries.Values)
            {
                if (entry.From >= keepFrom) continue;
                foreach (var list in entry.Series.Values)
                    list.RemoveAll(p => p.downloadTime < keepFrom);
                foreach (var key in entry.Series.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList())
                    entry.Series.Remove(key);
                entry.From = keepFrom;
            }
        }

        /// <summary>Forgets everything (after thinning or clearing changed old history).</summary>
        public void Clear() => _entries.Clear();

        private Dictionary<string, List<(long downloadTime, long value)>> Read(string scope, string field, long fromTime)
        {
            StoreReads++;
            return _store.QueryFieldForScope(scope, field, fromTime);
        }
    }
}
