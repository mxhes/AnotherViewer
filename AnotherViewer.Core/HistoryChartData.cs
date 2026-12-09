using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnotherViewer.Core
{
    /// <summary>Time windows offered by the history chart.</summary>
    public enum HistoryTimeframe { Last24Hours, Last7Days, Last30Days, Last90Days, All }

    public static class HistoryTimeframes
    {
        /// <summary>Earliest download_time to include (unix seconds); 0 means everything.</summary>
        public static long FromTime(HistoryTimeframe timeframe, DateTimeOffset now)
        {
            long seconds = timeframe switch
            {
                HistoryTimeframe.Last24Hours => 86400L,
                HistoryTimeframe.Last7Days => 7 * 86400L,
                HistoryTimeframe.Last30Days => 30 * 86400L,
                HistoryTimeframe.Last90Days => 90 * 86400L,
                _ => 0
            };
            return seconds == 0 ? 0 : now.ToUnixTimeSeconds() - seconds;
        }
    }

    /// <summary>Knows which stored fields are copper prices, their display names and a stable order.</summary>
    public static class FieldCatalog
    {
        private static readonly string[] Order =
        {
            "minBuyout", "marketValueRecent", "marketValue", "historical",
            "regionMarketValue", "regionHistorical", "regionSale",
            "numAuctions", "regionSoldPerDay", "regionSalePercent"
        };

        private static readonly HashSet<string> Prices = new(StringComparer.Ordinal)
        {
            "minBuyout", "marketValueRecent", "marketValue", "historical",
            "regionMarketValue", "regionHistorical", "regionSale"
        };

        /// <summary>Fields drawn when the user has not chosen any.</summary>
        public static IReadOnlyList<string> DefaultChartFields { get; } =
            new[] { "minBuyout", "marketValue", "regionMarketValue" };

        /// <summary>True for fields measured in copper (shown as gold); counts and rates are not.</summary>
        public static bool IsPrice(string field) => Prices.Contains(field);

        /// <summary>
        /// TSM stores sold-per-day and sale rate multiplied by 1000 (in-game tooltip shows raw / 1000,
        /// e.g. 653 is a sale rate of 0.653). Other fields are unscaled (divisor 1).
        /// </summary>
        public static double Divisor(string field) =>
            field is "regionSoldPerDay" or "regionSalePercent" ? 1000.0 : 1.0;

        /// <summary>"marketValueRecent" becomes "Market Value Recent".</summary>
        public static string DisplayName(string field)
        {
            if (string.IsNullOrEmpty(field)) return string.Empty;
            if (field == "regionSalePercent") return "Region Sale Rate";
            if (field == "regionSoldPerDay") return "Region Sold/Day";
            var sb = new StringBuilder();
            for (int i = 0; i < field.Length; i++)
            {
                if (i == 0) sb.Append(char.ToUpperInvariant(field[i]));
                else
                {
                    if (char.IsUpper(field[i])) sb.Append(' ');
                    sb.Append(field[i]);
                }
            }
            return sb.ToString();
        }

        /// <summary>Sorts known fields in a stable, meaningful order; unknown fields go last alphabetically.</summary>
        public static IEnumerable<string> Sort(IEnumerable<string> fields) =>
            fields.OrderBy(f => { int i = Array.IndexOf(Order, f); return i < 0 ? int.MaxValue : i; })
                  .ThenBy(f => f, StringComparer.Ordinal);
    }

    public enum ChartAxis { Gold, Count, Index }

    public sealed record ChartPoint(double UnixSeconds, double Value);

    public sealed record ChartSeries(string Field, string Title, ChartAxis Axis, IReadOnlyList<ChartPoint> Points);

    public static class HistoryChartData
    {
        /// <summary>
        /// Loads the requested fields for one item and converts them to chart series.
        /// Price fields are converted from copper to gold. With <paramref name="normalize"/> every series is
        /// shown as an index (first non-zero point = 100) so different scales can be compared on one axis.
        /// <paramref name="fieldScopes"/> optionally maps a field to the scope its history is stored under
        /// (defaults to <paramref name="scope"/>).
        /// Fields with no stored points (or an all-zero baseline when normalizing) are left out.
        /// </summary>
        public static List<ChartSeries> Build(HistoryStore store, string scope, string itemKey,
            IEnumerable<string> fields, long fromTime, bool normalize,
            IReadOnlyDictionary<string, string>? fieldScopes = null)
        {
            var result = new List<ChartSeries>();
            foreach (var field in FieldCatalog.Sort(fields.Distinct(StringComparer.Ordinal)))
            {
                // Region fields are stored under the region scope, not the realm scope
                var fieldScope = fieldScopes != null && fieldScopes.TryGetValue(field, out var s) ? s : scope;
                var raw = store.QueryHistory(fieldScope, itemKey, field, fromTime);
                if (raw.Count == 0)
                    continue;

                bool isPrice = FieldCatalog.IsPrice(field);
                double scale = isPrice ? 1.0 / 10000.0 : 1.0 / FieldCatalog.Divisor(field);

                List<ChartPoint> points;
                ChartAxis axis;
                if (normalize)
                {
                    var baseline = raw.Select(p => p.value).FirstOrDefault(v => v != 0);
                    if (baseline == 0)
                        continue;
                    points = raw.Select(p => new ChartPoint(p.downloadTime, 100.0 * p.value / baseline)).ToList();
                    axis = ChartAxis.Index;
                }
                else
                {
                    points = raw.Select(p => new ChartPoint(p.downloadTime, p.value * scale)).ToList();
                    axis = isPrice ? ChartAxis.Gold : ChartAxis.Count;
                }

                result.Add(new ChartSeries(field, FieldCatalog.DisplayName(field), axis, points));
            }
            return result;
        }
    }
}
