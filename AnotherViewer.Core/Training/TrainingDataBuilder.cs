using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Analysis;

namespace AnotherViewer.Core.Training
{
    /// <summary>Settings for <see cref="TrainingDataBuilder"/>.</summary>
    /// <param name="HorizonHours">How long after the anchor the outcome is measured.</param>
    /// <param name="StepHours">Minimum spacing between anchors (1 = every snapshot).</param>
    /// <param name="FutureToleranceHours">
    /// How late after the horizon the outcome snapshot may be and still count; later means unlabeled.
    /// </param>
    public sealed record TrainingOptions(int HorizonHours = 24, int StepHours = 1, int FutureToleranceHours = 3)
    {
        public bool IsValid => HorizonHours >= 1 && StepHours >= 1 && FutureToleranceHours >= 0;
    }

    /// <summary>
    /// Turns the stored history into supervised-learning rows. For every anchor snapshot and every item listed in it,
    /// the features use only data at or before the anchor; the label is the realized net return of buying at the
    /// anchor's min buyout and selling at the min buyout one horizon later.
    /// </summary>
    public static class TrainingDataBuilder
    {
        private const long Hour = 3600;
        private static readonly string[] RealmFields =
            { "minBuyout", "marketValue", "marketValueRecent", "historical", "numAuctions" };
        private static readonly string[] RegionFields =
            { "regionMarketValue", "regionSoldPerDay", "regionSalePercent" };

        /// <summary>Reads the series from the store and builds the rows. <paramref name="regionScope"/> may be null.</summary>
        public static List<TrainingExample> Build(HistoryStore store, string realmScope, string? regionScope, TrainingOptions options)
        {
            var (realm, region) = LoadSeries(store, realmScope, regionScope, 0);
            return Build(realm, region, options);
        }

        /// <summary>
        /// Features of the newest snapshot only (outcomes are unknown, so every row is unlabeled): what a model scores.
        /// Reads just the last few days of history, enough for the longest feature window. Empty when there is no data.
        /// </summary>
        public static List<TrainingExample> BuildLatest(HistoryStore store, string realmScope, string? regionScope, SeriesCache? cache = null)
        {
            long? latest = store.GetLatestDownloadTime(realmScope, "minBuyout");
            if (latest == null)
                return new List<TrainingExample>();
            var (realm, region) = LoadSeries(store, realmScope, regionScope, latest.Value - LookbackHours * Hour, cache);
            return Build(realm, region, new TrainingOptions(), new[] { latest.Value });
        }

        /// <summary>The longest feature window is 72h; a little more covers the 6h tolerance of the lagged values.</summary>
        public const int LookbackHours = 80;

        private static (Dictionary<string, Dictionary<string, TimeSeries>> realm, Dictionary<string, Dictionary<string, TimeSeries>> region)
            LoadSeries(HistoryStore store, string realmScope, string? regionScope, long fromTime, SeriesCache? cache = null)
        {
            var realm = new Dictionary<string, Dictionary<string, TimeSeries>>(StringComparer.Ordinal);
            foreach (var field in RealmFields)
                realm[field] = Load(store, cache, realmScope, field, fromTime);

            var region = new Dictionary<string, Dictionary<string, TimeSeries>>(StringComparer.Ordinal);
            if (regionScope != null)
                foreach (var field in RegionFields)
                    region[field] = Load(store, cache, regionScope, field, fromTime);
            return (realm, region);
        }

        private static Dictionary<string, TimeSeries> Load(HistoryStore store, SeriesCache? cache, string scope, string field, long fromTime) =>
            (cache != null ? cache.Query(scope, field, fromTime) : store.QueryFieldForScope(scope, field, fromTime))
                 .ToDictionary(kv => kv.Key, kv => new TimeSeries(kv.Value), StringComparer.Ordinal);

        /// <summary>Builds the rows from already loaded series (field name, then item key). Used by the tests.</summary>
        public static List<TrainingExample> Build(
            IReadOnlyDictionary<string, Dictionary<string, TimeSeries>> realm,
            IReadOnlyDictionary<string, Dictionary<string, TimeSeries>> region,
            TrainingOptions options, IReadOnlyList<long>? onlyAnchors = null)
        {
            if (!options.IsValid)
                throw new ArgumentException("Invalid training options", nameof(options));
            var result = new List<TrainingExample>();
            if (!realm.TryGetValue("minBuyout", out var buyouts) || buyouts.Count == 0)
                return result;

            var anchors = onlyAnchors ?? PickAnchors(buyouts, options.StepHours * Hour);
            long horizon = options.HorizonHours * Hour;
            long tolerance = options.FutureToleranceHours * Hour;

            foreach (var (itemKey, buyoutSeries) in buyouts)
            {
                TimeSeries? S(string field) =>
                    realm.TryGetValue(field, out var d) && d.TryGetValue(itemKey, out var s) ? s : null;
                TimeSeries? R(string field) =>
                    region.TryGetValue(field, out var d) && d.TryGetValue(itemKey, out var s) ? s : null;

                var market = S("marketValue"); var recent = S("marketValueRecent"); var historical = S("historical");
                var auctions = S("numAuctions");
                var rMarket = R("regionMarketValue"); var rSold = R("regionSoldPerDay"); var rRate = R("regionSalePercent");

                foreach (long t in anchors)
                {
                    int i = buyoutSeries.IndexAt(t);          // only items actually listed in this snapshot
                    if (i < 0) continue;
                    long buyout = buyoutSeries.Values[i];
                    if (buyout <= 0) continue;

                    var f = Features(t, i, buyout, buyoutSeries, market, recent, historical, auctions, rMarket, rSold, rRate);

                    double? label = null;
                    int j = buyoutSeries.IndexAtOrAfter(t + horizon);
                    if (j >= 0 && buyoutSeries.Times[j] <= t + horizon + tolerance && buyoutSeries.Values[j] > 0)
                        label = buyoutSeries.Values[j] * (1 - AnalysisEngine.AuctionHouseCut) / buyout - 1;

                    result.Add(new TrainingExample(t, itemKey, buyout, f, label));
                }
            }
            result.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : string.CompareOrdinal(a.ItemKey, b.ItemKey));
            return result;
        }

        private static List<long> PickAnchors(Dictionary<string, TimeSeries> buyouts, long minSpacing)
        {
            var times = new SortedSet<long>();
            foreach (var s in buyouts.Values)
                foreach (var t in s.Times) times.Add(t);
            var anchors = new List<long>();
            long last = long.MinValue;
            foreach (var t in times)
            {
                if (last == long.MinValue || t - last >= minSpacing)
                {
                    anchors.Add(t);
                    last = t;
                }
            }
            return anchors;
        }

        private static double[] Features(long t, int idx, long buyout, TimeSeries buyouts,
            TimeSeries? market, TimeSeries? recent, TimeSeries? historical, TimeSeries? auctions,
            TimeSeries? rMarket, TimeSeries? rSold, TimeSeries? rRate)
        {
            var f = new double[TrainingFeatures.Count];
            Array.Fill(f, double.NaN);
            const long MaxAge = 12 * Hour;          // a realm field older than this at the anchor is treated as unknown
            const long RegionMaxAge = 72 * Hour;    // region statistics are only republished about once a day

            double? mv = Pos(market?.ValueAsOf(t, MaxAge));
            double? mvr = Pos(recent?.ValueAsOf(t, MaxAge));
            double? hist = Pos(historical?.ValueAsOf(t, MaxAge));
            double? rmv = Pos(rMarket?.ValueAsOf(t, RegionMaxAge));
            double? sold = rSold?.ValueAsOf(t, RegionMaxAge) is long s ? s / FieldCatalog.Divisor("regionSoldPerDay") : null;
            double? rate = rRate?.ValueAsOf(t, RegionMaxAge) is long r ? r / FieldCatalog.Divisor("regionSalePercent") : null;
            double? aucNow = auctions?.ValueAsOf(t, MaxAge);

            f[TrainingFeatures.LogBuyout] = Math.Log(buyout / 10000.0);
            Set(f, TrainingFeatures.NumAuctions, aucNow);
            Set(f, TrainingFeatures.DealMarket, Deal(mv, buyout));
            Set(f, TrainingFeatures.DealRecent, Deal(mvr, buyout));
            Set(f, TrainingFeatures.DealHistorical, Deal(hist, buyout));
            Set(f, TrainingFeatures.RegionGap, Deal(rmv, buyout));
            Set(f, TrainingFeatures.SoldPerDay, sold);
            Set(f, TrainingFeatures.SaleRate, rate);

            // Same basis as the Analysis tab: own market value, region value as the fallback
            double? ref_ = mv ?? rmv;
            if (ref_.HasValue)
            {
                double profit = (ref_.Value * (1 - AnalysisEngine.AuctionHouseCut) - buyout) / 10000.0;
                f[TrainingFeatures.FlipProfitGold] = profit;
                if (sold.HasValue) f[TrainingFeatures.FlipProfitPerDay] = profit * sold.Value;
            }

            Set(f, TrainingFeatures.Return6h, LagReturn(buyouts, t, buyout, 6));
            Set(f, TrainingFeatures.Return24h, LagReturn(buyouts, t, buyout, 24));
            Set(f, TrainingFeatures.Return72h, LagReturn(buyouts, t, buyout, 72));

            var w24 = Window(buyouts, idx, t - 24 * Hour);
            var w72 = Window(buyouts, idx, t - 72 * Hour);
            f[TrainingFeatures.Points72h] = w72.Count;
            if (w24.Count >= PriceStats.MinSamples)
            {
                var (mean, std) = MeanStd(w24);
                if (mean > 0) f[TrainingFeatures.Volatility24h] = std / mean;
                if (std > 0) f[TrainingFeatures.Z24h] = (buyout - mean) / std;
            }
            if (w72.Count >= PriceStats.MinSamples)
            {
                var (mean, std) = MeanStd(w72);
                if (std > 0) f[TrainingFeatures.Z72h] = (buyout - mean) / std;
                var sorted = w72.OrderBy(v => v).ToArray();
                double median = sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2.0;
                if (median > 0) f[TrainingFeatures.RelMedian72h] = buyout / median - 1;
            }

            if (aucNow.HasValue && auctions != null)
            {
                long? before = auctions.ValueAsOf(t - 24 * Hour, 3 * Hour);
                if (before is > 0) f[TrainingFeatures.AuctionChange24h] = aucNow.Value / before.Value - 1;
            }

            var time = DateTimeOffset.FromUnixTimeSeconds(t);
            f[TrainingFeatures.HourUtc] = time.Hour;
            f[TrainingFeatures.DayOfWeekUtc] = (int)time.DayOfWeek;
            return f;
        }

        private static double? Pos(long? v) => v is > 0 ? v : null;
        private static double? Deal(double? reference, long buyout) => reference.HasValue ? (reference.Value - buyout) / reference.Value : null;
        private static void Set(double[] f, int index, double? v) { if (v.HasValue) f[index] = v.Value; }

        /// <summary>buyout / buyout <paramref name="hours"/> ago - 1, using a point no more than 3h off the target time.</summary>
        private static double? LagReturn(TimeSeries s, long t, long buyout, int hours)
        {
            long? before = s.ValueAsOf(t - hours * Hour, 3 * Hour);
            return before is > 0 ? (double)buyout / before.Value - 1 : null;
        }

        /// <summary>Values from <paramref name="fromTime"/> up to and including point <paramref name="lastIndex"/>.</summary>
        private static List<long> Window(TimeSeries s, int lastIndex, long fromTime)
        {
            int start = s.IndexAtOrAfter(fromTime);
            var list = new List<long>();
            if (start < 0) return list;
            for (int k = start; k <= lastIndex; k++) list.Add(s.Values[k]);
            return list;
        }

        private static (double mean, double std) MeanStd(List<long> values)
        {
            double mean = values.Average();
            double ss = 0;
            foreach (var v in values) ss += (v - mean) * (v - mean);
            return (mean, Math.Sqrt(ss / (values.Count - 1)));
        }
    }
}
