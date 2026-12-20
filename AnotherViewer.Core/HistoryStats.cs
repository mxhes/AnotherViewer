using System;
using System.Collections.Generic;

namespace AnotherViewer.Core
{
    /// <summary>How much price history is stored and how regularly it was collected (see <see cref="HistoryStore.GetStats"/>).</summary>
    /// <param name="Snapshots">Distinct snapshot times that carry minimum buyouts (the realm snapshots).</param>
    /// <param name="First">Time of the oldest snapshot; null when there are none.</param>
    /// <param name="Last">Time of the newest snapshot; null when there are none.</param>
    /// <param name="LongestGap">The longest time between two neighbouring snapshots.</param>
    /// <param name="GapsOverSixHours">How many neighbouring snapshots are more than 6 hours apart.</param>
    /// <param name="PerDay">Snapshots per UTC day, oldest day first.</param>
    /// <param name="Samples">Stored values (one per item, field and snapshot).</param>
    /// <param name="Series">Item and field combinations that have at least one value.</param>
    /// <param name="FileBytes">Size of the database file plus its write-ahead log.</param>
    public sealed record HistoryStats(
        int Snapshots, DateTimeOffset? First, DateTimeOffset? Last, TimeSpan LongestGap, int GapsOverSixHours,
        IReadOnlyList<(DateTime Day, int Snapshots)> PerDay, long Samples, long Series, long FileBytes)
    {
        public static readonly TimeSpan GapThreshold = TimeSpan.FromHours(6);

        /// <summary>Builds the statistics from the sorted snapshot times (unix seconds).</summary>
        public static HistoryStats FromTimes(IReadOnlyList<long> times, long samples, long series, long fileBytes)
        {
            var perDay = new List<(DateTime, int)>();
            var longest = TimeSpan.Zero;
            int gaps = 0;
            for (int i = 0; i < times.Count; i++)
            {
                var day = DateTimeOffset.FromUnixTimeSeconds(times[i]).UtcDateTime.Date;
                if (perDay.Count > 0 && perDay[^1].Item1 == day)
                    perDay[^1] = (day, perDay[^1].Item2 + 1);
                else
                    perDay.Add((day, 1));
                if (i == 0) continue;
                var gap = TimeSpan.FromSeconds(times[i] - times[i - 1]);
                if (gap > longest) longest = gap;
                if (gap > GapThreshold) gaps++;
            }
            return new HistoryStats(
                times.Count,
                times.Count == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(times[0]),
                times.Count == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(times[^1]),
                longest, gaps, perDay, samples, series, fileBytes);
        }

        /// <summary>The span from the first to the last snapshot.</summary>
        public TimeSpan Span => First.HasValue && Last.HasValue ? Last.Value - First.Value : TimeSpan.Zero;
    }
}
