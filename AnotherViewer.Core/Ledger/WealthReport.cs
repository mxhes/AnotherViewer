namespace AnotherViewer.Core.Ledger
{
    /// <summary>Newest net-worth figures and the change over 7 and 30 days (null until there is a point that far back).</summary>
    public sealed record WealthSummary(long? Gold, long? ItemsValue, long? NetWorth, long? Change7d, long? Change30d, int UnpricedCount);

    public static class WealthReport
    {
        /// <summary>
        /// Total gold over time: at every time any log changed, the sum of each log's last value at or before it
        /// (a log counts 0 before its first point). Times are unix seconds.
        /// </summary>
        public static IReadOnlyList<(long Time, long Copper)> GoldSeries(IReadOnlyList<IReadOnlyList<(long Minute, long Copper)>> logs)
        {
            var times = logs.SelectMany(l => l.Select(p => p.Minute)).Distinct().OrderBy(m => m).ToList();
            var sorted = logs.Select(l => l.OrderBy(p => p.Minute).ToList()).ToList();
            var cursor = new int[sorted.Count];   // index of the next unread point per log
            var last = new long[sorted.Count];
            var result = new List<(long, long)>(times.Count);
            foreach (long minute in times)
            {
                long total = 0;
                for (int i = 0; i < sorted.Count; i++)
                {
                    while (cursor[i] < sorted[i].Count && sorted[i][cursor[i]].Minute <= minute)
                        last[i] = sorted[i][cursor[i]++].Copper;
                    total += last[i];
                }
                result.Add((minute * 60, total));
            }
            return result;
        }

        /// <summary>The newest point, and its net worth compared with the newest point at or before today−7 and today−30 days.</summary>
        public static WealthSummary Summarize(IReadOnlyList<NetWorthPoint> points, DateOnly today)
        {
            if (points.Count == 0)
                return new WealthSummary(null, null, null, null, null, 0);

            var ordered = points.OrderBy(p => p.Day).ToList();
            var newest = ordered[^1];
            long net = newest.Gold + newest.ItemsValue;

            long? Change(int days)
            {
                var cutoff = today.AddDays(-days);
                var basis = ordered.Take(ordered.Count - 1).LastOrDefault(p => p.Day <= cutoff);   // never the newest point itself
                return basis == null ? null : net - (basis.Gold + basis.ItemsValue);
            }

            return new WealthSummary(newest.Gold, newest.ItemsValue, net, Change(7), Change(30), newest.UnpricedCount);
        }
    }
}
