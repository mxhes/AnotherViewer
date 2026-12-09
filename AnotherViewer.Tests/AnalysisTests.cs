using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class PriceStatsTests
    {
        private const long Hour = 3600;
        private static List<(long, long)> Series(params long[] values) =>
            values.Select((v, i) => (1_800_000_000L + i * Hour, v)).ToList();

        [Fact]
        public void Empty_IsNull() => Assert.Null(PriceStats.Compute(new List<(long, long)>()));

        [Fact]
        public void ShortSeries_ReportsBasicsButNoStatistics()
        {
            var s = PriceStats.Compute(Series(100, 110, 120))!;
            Assert.Equal(3, s.Count);
            Assert.Equal(120, s.Latest);
            Assert.Equal(100, s.Min);
            Assert.Equal(120, s.Max);
            Assert.Equal(110, s.Mean);
            Assert.Null(s.VolatilityPercent);
            Assert.Null(s.ZScore);
            Assert.Null(s.TrendPercentPerDay);
            Assert.Null(s.Change24hPercent);     // series does not reach back 24 h
        }

        [Fact]
        public void FlatSeries_HasNoZScoreAndZeroTrend()
        {
            var s = PriceStats.Compute(Series(Enumerable.Repeat(500L, 30).ToArray()))!;
            Assert.Equal(0, s.VolatilityPercent!.Value, 6);
            Assert.Null(s.ZScore);                              // std = 0: undefined, not infinite
            Assert.Equal(0, s.TrendPercentPerDay!.Value, 6);
        }

        [Fact]
        public void RisingSeries_HasPositiveTrendChangeAndZScore()
        {
            // 100,101,...,129 hourly (30 points, 29 h)
            var s = PriceStats.Compute(Series(Enumerable.Range(0, 30).Select(i => 100L + i).ToArray()))!;
            Assert.True(s.TrendPercentPerDay > 0);
            // slope 1 per hour -> 24 per day on a mean of 114.5 = 20.96 %/day
            Assert.Equal(24 / 114.5 * 100, s.TrendPercentPerDay!.Value, 3);
            Assert.True(s.ZScore > 1);
            Assert.Equal((129 - 105) * 100.0 / 105, s.Change24hPercent!.Value, 6);   // point 24 h earlier is index 5 -> 105
            Assert.Null(s.Change7dPercent);
        }

        [Fact]
        public void SuddenDrop_ShowsAsNegativeZScore()
        {
            var values = Enumerable.Repeat(1000L, 40).Concat(new[] { 700L }).ToArray();
            var s = PriceStats.Compute(Series(values))!;
            Assert.True(s.ZScore < -3, $"z = {s.ZScore}");
            Assert.True(s.Change24hPercent < 0);
        }

        [Fact]
        public void ChangeOver_UsesNewestPointAtOrBeforeTheWindowStart()
        {
            // points every 10 h; latest at t=40h; 24 h earlier = 16 h -> newest point <= 16 h is the one at 10 h
            var pts = new List<(long, long)> { (0, 100), (10 * Hour, 200), (20 * Hour, 300), (30 * Hour, 400), (40 * Hour, 500) };
            Assert.Equal((500 - 200) * 100.0 / 200, PriceStats.Compute(pts)!.Change24hPercent!.Value, 6);
        }

        [Fact]
        public void Median_OddAndEvenCounts()
        {
            Assert.Equal(2, PriceStats.Compute(Series(1, 3, 2))!.Median);
            Assert.Equal(2.5, PriceStats.Compute(Series(1, 2, 3, 4))!.Median);
        }

        [Fact]
        public void ZeroOldValue_GivesNoChange()
        {
            var pts = new List<(long, long)> { (0, 0), (30 * Hour, 100) };
            Assert.Null(PriceStats.Compute(pts)!.Change24hPercent);
        }
    }

    public class AnalysisEngineTests : IDisposable
    {
        private readonly string _db = Path.Combine(Path.GetTempPath(), $"TsmAn_{Guid.NewGuid():N}.db");
        public void Dispose()
        {
            SQLiteConnection.ClearAllPools();
            foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" }) try { File.Delete(f); } catch { }
        }

        private static ItemRow Item(string key, long? buyout, long? market, long? region = null, long? sold = null, long? rate = null,
            string scope = "Realm-A")
        {
            var v = new Dictionary<string, long?> { ["minBuyout"] = buyout, ["marketValue"] = market, ["regionMarketValue"] = region,
                ["regionSoldPerDay"] = sold, ["regionSalePercent"] = rate };
            return new ItemRow(key, v) { Scope = scope };
        }

        [Fact]
        public void FlipMaths_UseTheAuctionHouseCut()
        {
            // buy 8000, market 10000: deal 20 %, sell nets 9500 -> profit 1500, margin 18.75 %
            var a = AnalysisEngine.Analyze(Item("1", 8000, 10000, 12500, 5000, 700), null);
            Assert.Equal(20.0, a.DealPercent!.Value, 6);
            Assert.Equal(1500, a.FlipProfit);
            Assert.Equal(18.75, a.FlipMarginPercent!.Value, 6);
            Assert.Equal(36.0, a.RegionGapPercent!.Value, 6);          // (12500-8000)/12500
            Assert.Equal(5.0, a.SoldPerDay!.Value, 6);                // raw / 1000, like the TSM tooltip
            Assert.Equal(0.7, a.SaleRate!.Value, 6);
        }

        [Fact]
        public void OverpricedItem_HasNegativeProfit()
        {
            var a = AnalysisEngine.Analyze(Item("1", 10000, 10000), null);
            Assert.Equal(0, a.DealPercent);
            Assert.Equal(-500, a.FlipProfit);                          // the 5 % cut makes a break-even buy a loss
        }

        [Fact]
        public void MissingOrZeroPrices_GiveNoIndicators()
        {
            var a = AnalysisEngine.Analyze(Item("1", null, 10000), null);
            Assert.Null(a.DealPercent); Assert.Null(a.FlipProfit); Assert.Null(a.FlipMarginPercent);

            var z = AnalysisEngine.Analyze(Item("2", 0, 10000), null);   // 0 means "no auctions", not "free"
            Assert.Null(z.FlipProfit);
            var z2 = AnalysisEngine.Analyze(Item("3", 100, 0), null);
            Assert.Null(z2.DealPercent);
        }

        [Fact]
        public void Analyze_AttachesHistoryStats_FromTheStore()
        {
            using var store = new HistoryStore(_db);
            long now = 1_800_100_000;
            var datasets = new List<Dataset>();
            for (int h = 0; h < 10; h++)
                datasets.Add(new("T", "Realm-A", now - (9 - h) * 3600L, new[] { "minBuyout" },
                    new List<DatasetRow> { new("1", new long[] { 1000 + h * 10 }) }));
            store.InsertDatasetValues(datasets);

            var rows = AnalysisEngine.Analyze(new[] { Item("1", 1090, 1500), Item("2", 500, 800) }, "Realm-A", store,
                DateTimeOffset.FromUnixTimeSeconds(now));

            Assert.Equal(10, rows[0].Stats!.Count);
            Assert.Null(rows[1].Stats);                                  // no history for item 2
        }

        [Fact]
        public void QueryFieldForScope_ReturnsOrderedSeriesPerItem_AndRespectsScopeAndTime()
        {
            using var store = new HistoryStore(_db);
            store.InsertDatasetValues(new List<Dataset>
            {
                new("T", "Realm-A", 300, new[] { "minBuyout" }, new List<DatasetRow> { new("1", new long[] { 3 }), new("2", new long[] { 30 }) }),
                new("T", "Realm-A", 100, new[] { "minBuyout" }, new List<DatasetRow> { new("1", new long[] { 1 }) }),
                new("T", "Realm-A", 200, new[] { "minBuyout" }, new List<DatasetRow> { new("1", new long[] { 2 }) }),
                new("T", "Realm-B", 100, new[] { "minBuyout" }, new List<DatasetRow> { new("1", new long[] { 99 }) }),
            });

            var all = store.QueryFieldForScope("Realm-A", "minBuyout", 0);
            Assert.Equal(new[] { 1L, 2L, 3L }, all["1"].Select(p => p.value));
            Assert.Equal(new[] { 100L, 200L, 300L }, all["1"].Select(p => p.downloadTime));
            Assert.Single(all["2"]);

            var recent = store.QueryFieldForScope("Realm-A", "minBuyout", 200);
            Assert.Equal(new[] { 2L, 3L }, recent["1"].Select(p => p.value));
        }

        [Fact]
        public void Filter_AppliesLiquidityValueProfitAndSearch()
        {
            var rows = new[]
            {
                AnalysisEngine.Analyze(Item("1", 8000, 100000, null, 50000, 500), null),   // profitable, liquid
                AnalysisEngine.Analyze(Item("2", 8000, 100000, null, 500, 500), null),     // illiquid (0.5/day)
                AnalysisEngine.Analyze(Item("3", 8000, 9000, null, 50000, 500), null),     // cheap item (< 1 g) and 5% cut kills margin
                AnalysisEngine.Analyze(Item("4", 99999, 100000, null, 50000, 500), null),  // not profitable
            };
            var f = new AnalysisFilter(MinSoldPerDay: 10, MinMarketValueCopper: 10000, OnlyProfitable: true);
            Assert.Equal(new[] { "1" }, f.Apply(rows).Select(r => r.ItemKey));
            Assert.Equal(4, new AnalysisFilter().Apply(rows).Count());
            Assert.Single(new AnalysisFilter(Search: "4").Apply(rows));
        }

        [Fact]
        public async Task ViewModel_SortsByBestFirst_NullsLast_AndSupersedesStaleUpdates()
        {
            var items = new[]
            {
                Item("1", 8000, 100000, null, 50000, 500), Item("2", 50000, 100000, null, 50000, 500),
                Item("3", null, 100000, null, 50000, 500),
            };
            var vm = new AnalysisViewModel(null);
            vm.OnlyProfitable = false; vm.MinSoldPerDay = 0; vm.MinMarketGold = 0;
            await vm.UpdateAsync(items, "Realm-A");

            Assert.Equal(new[] { "1", "2", "3" }, vm.Rows.Select(r => r.ItemKey));   // default: flip profit, best first, missing last
            Assert.True(vm.SortBy("DealPercent"));
            Assert.Equal(new[] { "1", "2", "3" }, vm.Rows.Select(r => r.ItemKey));
            Assert.True(vm.SortBy("DealPercent"));                                   // toggled to ascending
            Assert.Equal(new[] { "2", "1", "3" }, vm.Rows.Select(r => r.ItemKey));
            Assert.False(vm.SortBy("Nope"));

            Assert.Contains("history", vm.Status, StringComparison.OrdinalIgnoreCase);
            Assert.False(vm.IsBusy);
        }

        private static ItemRow ItemWithClass(string key, int cls)
        {
            var row = ItemWithAuctions(key, 8000, 100000, null, 50000, 20);
            row.Meta = new ItemMeta(3, cls, 0, 5);
            return row;
        }

        [Fact]
        public void AnalysisFilter_ClassId_FiltersRows()
        {
            var rows = new[]
            {
                AnalysisEngine.Analyze(ItemWithClass("a", 2), null),
                AnalysisEngine.Analyze(ItemWithClass("b", 7), null),
                AnalysisEngine.Analyze(Item("c", 8000, 100000, null, 50000), null),   // no metadata
            };
            Assert.Equal(new[] { "b" }, new AnalysisFilter(ClassId: 7).Apply(rows).Select(r => r.ItemKey));
            Assert.Equal(3, new AnalysisFilter().Apply(rows).Count());
            Assert.Equal(3, rows[0].Quality);
        }

        [Fact]
        public async Task ViewModel_ClassChoicesAndSelectedClass_FilterRows()
        {
            var vm = NewVm();
            await vm.UpdateAsync(new[] { ItemWithClass("a", 2), ItemWithClass("b", 7) }, "Realm-A");

            Assert.True(vm.HasMeta);
            Assert.Equal(new int?[] { null, 2, 7 }, vm.ClassChoices.Select(c => c.Id));
            vm.SelectedClass = vm.ClassChoices.First(c => c.Id == 2);
            Assert.Equal(new[] { "a" }, vm.Rows.Select(r => r.ItemKey));

            await vm.UpdateAsync(new[] { ItemWithClass("a", 2), ItemWithClass("b", 7) }, "Realm-A");   // refresh keeps the choice
            Assert.Equal(2, vm.SelectedClass!.Id);
            Assert.Equal(new[] { "a" }, vm.Rows.Select(r => r.ItemKey));

            await vm.UpdateAsync(new[] { ItemWithClass("b", 7) }, "Realm-A");                         // class vanished: back to All
            Assert.Null(vm.SelectedClass!.Id);
        }

        private static ItemRow ItemKeyed(string key) => Item(key, 1, 1);

        private static AnalysisViewModel NewVm()
        {
            var vm = new AnalysisViewModel(null);
            vm.OnlyProfitable = false; vm.MinSoldPerDay = 0; vm.MinMarketGold = 0;
            return vm;
        }

        [Fact]
        public async Task HideFlagged_DefaultTrue_HidesThinMarketRows_AndFalseShowsThem()
        {
            var items = new[] { ItemWithAuctions("good", 8000, 100000, null, 50000, 20), ItemWithAuctions("thin", 8000, 100000, null, 50000, 1) };
            var vm = NewVm();
            await vm.UpdateAsync(items, "Realm-A");

            Assert.True(vm.HideFlagged);
            Assert.Equal(new[] { "good" }, vm.Rows.Select(r => r.ItemKey));
            vm.HideFlagged = false;
            Assert.Equal(2, vm.Rows.Count);
        }

        [Fact]
        public async Task SortBy_ProfitPerDay_DescendingFirst_NullsLast()
        {
            var items = new[]
            {
                ItemWithAuctions("low", 90000, 100000, null, 10000, 20),
                ItemWithAuctions("high", 50000, 100000, null, 50000, 20),
                ItemWithAuctions("none", 50000, 100000, null, null, 20),
            };
            var vm = NewVm();
            await vm.UpdateAsync(items, "Realm-A");

            Assert.True(vm.SortBy("ProfitPerDay"));
            Assert.Equal(new[] { "high", "low", "none" }, vm.Rows.Select(r => r.ItemKey));
        }

        private static ItemRow ItemWithAuctions(string key, long? buyout, long? market, long? region, long? sold, long? auctions)
        {
            var row = Item(key, buyout, market, region, sold);
            row.SetValue("numAuctions", auctions);
            return row;
        }

        private static PriceStats StatsWith(int count, double median, double? z) =>
            new(count, 24, 1000, 1000, 900, 1100, null, null, 5, z, 0, median);

        [Fact]
        public void ProfitPerDay_IsFlipProfitTimesSoldPerDay()
        {
            var a = AnalysisEngine.Analyze(Item("1", 800000, 1000000, null, 5000), null);
            Assert.Equal(150000, a.FlipProfit);
            Assert.Equal(750000, a.ProfitPerDay!.Value, 6);
            Assert.Null(AnalysisEngine.Analyze(Item("2", 800000, 1000000), null).ProfitPerDay);
        }

        [Fact]
        public void ProfitPerDayCopper_IsWholeCopperForDisplay_NullWhenUnknown()
        {
            var a = AnalysisEngine.Analyze(Item("1", 800000, 1000000, null, 5500), null);   // 5.5/day
            Assert.Equal(150000 * 5.5, a.ProfitPerDay!.Value, 6);
            Assert.Equal(825000L, a.ProfitPerDayCopper);
            Assert.Null(AnalysisEngine.Analyze(Item("2", 800000, 1000000), null).ProfitPerDayCopper);
        }

        [Fact]
        public void ThinMarket_FlaggedForFewAuctionsOrLowSales()
        {
            Assert.True(AnalysisEngine.Analyze(ItemWithAuctions("1", 8000, 10000, null, 5000, 2), null).Flags.HasFlag(AnalysisFlags.ThinMarket));
            Assert.True(AnalysisEngine.Analyze(ItemWithAuctions("2", 8000, 10000, null, 500, 10), null).Flags.HasFlag(AnalysisFlags.ThinMarket));
            Assert.False(AnalysisEngine.Analyze(ItemWithAuctions("3", 8000, 10000, null, 5000, 10), null).Flags.HasFlag(AnalysisFlags.ThinMarket));
        }

        [Fact]
        public void RegionFallback_UsesRegionValueWhenMarketMissing()
        {
            var fallback = AnalysisEngine.Analyze(Item("1", 800000, null, 1000000), null);
            Assert.Equal(20.0, fallback.DealPercent!.Value, 6);
            Assert.True(fallback.Flags.HasFlag(AnalysisFlags.RegionFallback));

            var normal = AnalysisEngine.Analyze(Item("2", 800000, 1000000, 1000000), null);
            Assert.False(normal.Flags.HasFlag(AnalysisFlags.RegionFallback));
        }

        [Fact]
        public void SpikeAndDip_FromZScore()
        {
            Assert.True(AnalysisEngine.Analyze(Item("1", 1, 1), StatsWith(10, 1, 2.5)).Flags.HasFlag(AnalysisFlags.Spike));
            Assert.True(AnalysisEngine.Analyze(Item("2", 1, 1), StatsWith(10, 1, -2.5)).Flags.HasFlag(AnalysisFlags.Dip));
            var calm = AnalysisEngine.Analyze(Item("3", 1, 1), StatsWith(10, 1, 1.9)).Flags;
            Assert.False(calm.HasFlag(AnalysisFlags.Spike) || calm.HasFlag(AnalysisFlags.Dip));
        }

        [Fact]
        public void InflatedValue_WhenMarketAboveOnePointFiveTimesMedian()
        {
            Assert.True(AnalysisEngine.Analyze(Item("1", 900, 1600), StatsWith(8, 1000, 0)).Flags.HasFlag(AnalysisFlags.InflatedValue));
            Assert.False(AnalysisEngine.Analyze(Item("2", 900, 1400), StatsWith(8, 1000, 0)).Flags.HasFlag(AnalysisFlags.InflatedValue));
            Assert.False(AnalysisEngine.Analyze(Item("3", 900, 1600), StatsWith(5, 1000, 0)).Flags.HasFlag(AnalysisFlags.InflatedValue));   // below MinSamples
        }

        [Fact]
        public void IsHidden_IgnoresDipAndRegionFallback_AndHideFlaggedFiltersRows()
        {
            var dip = AnalysisEngine.Analyze(Item("1", 800000, 1000000, null, 5000), StatsWith(10, 800000, -3));
            var fallback = AnalysisEngine.Analyze(Item("2", 800000, null, 1000000, 5000), null);
            var spike = AnalysisEngine.Analyze(Item("3", 800000, 1000000, null, 5000), StatsWith(10, 800000, 3));
            Assert.False(dip.IsHidden);
            Assert.False(fallback.IsHidden);
            Assert.True(spike.IsHidden);

            var rows = new[] { dip, fallback, spike };
            Assert.Equal(new[] { "1", "2" }, new AnalysisFilter(HideFlagged: true).Apply(rows).Select(r => r.ItemKey));
            Assert.Equal(3, new AnalysisFilter().Apply(rows).Count());
            Assert.Contains("Spike", spike.FlagsText);
            Assert.Equal(string.Empty, AnalysisEngine.Analyze(Item("4", 800000, 1000000, null, 5000), null).FlagsText);
        }
    }
}
