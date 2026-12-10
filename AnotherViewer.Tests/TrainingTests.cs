using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.Training;

namespace AnotherViewer.Tests
{
    public class TrainingTests
    {
        private const long T0 = 1_800_000_000;
        private const long H = 3600;
        private static readonly BacktestOptions Loose = new(TopK: 2, TestFraction: 0.5, EmbargoHours: 24, MinSoldPerDay: 0, MinAuctions: 0, MinBuyoutCopper: 0);

        private static TimeSeries Series(params (long t, long v)[] points) => new(points);

        private static TimeSeries Hourly(int hours, Func<int, long> value) =>
            Series(Enumerable.Range(0, hours).Select(h => (T0 + h * H, value(h))).ToArray());

        private static Dictionary<string, Dictionary<string, TimeSeries>> Realm(string item, TimeSeries buyout, long market = 20000, int hours = 40) =>
            new()
            {
                ["minBuyout"] = new() { [item] = buyout },
                ["marketValue"] = new() { [item] = Hourly(hours, _ => market) },
                ["numAuctions"] = new() { [item] = Hourly(hours, _ => 10) },
            };

        private static readonly Dictionary<string, Dictionary<string, TimeSeries>> NoRegion = new();

        [Fact]
        public void TimeSeries_Lookups()
        {
            var s = Series((100, 1), (200, 2), (300, 3));
            Assert.Equal(0, s.IndexAtOrBefore(150));
            Assert.Equal(1, s.IndexAtOrBefore(200));
            Assert.Equal(-1, s.IndexAtOrBefore(50));
            Assert.Equal(2, s.IndexAtOrAfter(250));
            Assert.Equal(-1, s.IndexAtOrAfter(301));
            Assert.Equal(1, s.IndexAt(200));
            Assert.Equal(-1, s.IndexAt(201));
            Assert.Equal(2, s.ValueAsOf(250, 100));
            Assert.Null(s.ValueAsOf(250, 10));
        }

        [Fact]
        public void Label_IsNetReturnOfBuyingNowAndSellingAtTheHorizon()
        {
            // 10000 for the first day, 12000 afterwards
            var rows = TrainingDataBuilder.Build(
                Realm("i:1", Hourly(40, h => h < 24 ? 10000 : 12000)), NoRegion, new TrainingOptions(HorizonHours: 24));
            var first = rows.First(r => r.Time == T0);
            Assert.Equal(12000 * 0.95 / 10000 - 1, first.NetReturn!.Value, 9);
            Assert.Equal(0.5, first.Feature(TrainingFeatures.DealMarket), 9);   // (20000 - 10000) / 20000
        }

        [Fact]
        public void Unlabeled_WhenNoSnapshotNearTheHorizon()
        {
            var rows = TrainingDataBuilder.Build(Realm("i:1", Hourly(10, _ => 10000), hours: 10), NoRegion, new TrainingOptions(HorizonHours: 24));
            Assert.NotEmpty(rows);
            Assert.All(rows, r => Assert.False(r.HasLabel));
        }

        [Fact]
        public void Features_DoNotUseDataAfterTheAnchor()
        {
            var calm = TrainingDataBuilder.Build(Realm("i:1", Hourly(60, _ => 10000), hours: 60), NoRegion, new TrainingOptions(HorizonHours: 24));
            // Same history up to hour 30, then wild prices
            var wild = TrainingDataBuilder.Build(Realm("i:1", Hourly(60, h => h <= 30 ? 10000 : 99999), hours: 60), NoRegion, new TrainingOptions(HorizonHours: 24));
            foreach (var a in calm.Where(r => r.Time <= T0 + 30 * H))
            {
                var b = wild.Single(r => r.Time == a.Time);
                Assert.Equal(a.Features, b.Features);   // NaN compares equal in arrays of double via Equals
            }
        }

        [Fact]
        public void Item_NotListedAtASnapshot_GetsNoRowThere()
        {
            var realm = Realm("i:1", Series((T0, 100), (T0 + 2 * H, 100)));
            realm["minBuyout"]["i:2"] = Hourly(3, _ => 100);   // defines the snapshots at +0h, +1h, +2h
            var rows = TrainingDataBuilder.Build(realm, NoRegion, new TrainingOptions(HorizonHours: 1));
            Assert.DoesNotContain(rows, r => r.ItemKey == "i:1" && r.Time == T0 + H);
            Assert.Contains(rows, r => r.ItemKey == "i:2" && r.Time == T0 + H);
        }

        [Fact]
        public void Region_FieldsAreScaled()
        {
            var region = new Dictionary<string, Dictionary<string, TimeSeries>>
            {
                ["regionSoldPerDay"] = new() { ["i:1"] = Hourly(40, _ => 2500) },
                ["regionMarketValue"] = new() { ["i:1"] = Hourly(40, _ => 15000) },
            };
            var row = TrainingDataBuilder.Build(Realm("i:1", Hourly(40, _ => 10000)), region, new TrainingOptions(HorizonHours: 24)).First();
            Assert.Equal(2.5, row.Feature(TrainingFeatures.SoldPerDay), 9);
            Assert.Equal((15000 - 10000) / 15000.0, row.Feature(TrainingFeatures.RegionGap), 9);
        }

        [Fact]
        public void Region_StatsStayKnownBetweenTheirDailyUpdates()
        {
            // The region data was published once, 30 hours before the anchor we look at
            var region = new Dictionary<string, Dictionary<string, TimeSeries>>
            {
                ["regionSoldPerDay"] = new() { ["i:1"] = Series((T0, 3000)) },
            };
            var rows = TrainingDataBuilder.Build(Realm("i:1", Hourly(40, _ => 10000)), region, new TrainingOptions(HorizonHours: 24));
            Assert.Equal(3.0, rows.Single(r => r.Time == T0 + 30 * H).Feature(TrainingFeatures.SoldPerDay), 9);
        }

        [Fact]
        public void Builder_RejectsInvalidOptions()
        {
            Assert.Throws<ArgumentException>(() =>
                TrainingDataBuilder.Build(Realm("i:1", Hourly(5, _ => 1)), NoRegion, new TrainingOptions(HorizonHours: 0)));
        }

        private static TrainingExample Example(long time, string key, double score, double ret)
        {
            var f = new double[TrainingFeatures.Count];
            Array.Fill(f, double.NaN);
            f[TrainingFeatures.DealMarket] = score;
            return new TrainingExample(time, key, 10000, f, ret);
        }

        private sealed class Recorder : IStrategy
        {
            public string Name => "recorder";
            public List<TrainingExample> Trained = new();
            public void Fit(IReadOnlyList<TrainingExample> train) => Trained = train.ToList();
            public double? Score(TrainingExample e) => e.Feature(TrainingFeatures.DealMarket);
        }

        private static List<TrainingExample> Synthetic(int hours)
        {
            // 4 items per hour; the one with the highest score always returns +30%, the rest -5%
            var list = new List<TrainingExample>();
            for (int h = 0; h < hours; h++)
                for (int k = 0; k < 4; k++)
                    list.Add(Example(T0 + h * H, "i:" + k, score: k, ret: k == 3 ? 0.30 : -0.05));
            return list;
        }

        [Fact]
        public void Backtest_RewardsAStrategyThatFindsTheWinner()
        {
            var report = BacktestRunner.Run(Synthetic(100), new[] { new Recorder() }, Loose with { TopK = 1 });
            Assert.Equal(0.30, report.Strategies[0].MeanReturn, 9);
            Assert.Equal(-0.05 * 3 / 4 + 0.30 / 4, report.Universe.MeanReturn, 9);
            Assert.Equal(0.30 - 0.0375, report.Strategies[0].MeanLift, 9);
        }

        [Fact]
        public void Backtest_TrainsOnlyBeforeTheEmbargo()
        {
            var rec = new Recorder();
            var report = BacktestRunner.Run(Synthetic(100), new[] { rec }, Loose);
            long testStart = T0 + 50 * H;
            Assert.NotEmpty(rec.Trained);
            Assert.True(rec.Trained.Max(e => e.Time) <= testStart - 24 * H);
            Assert.Equal(rec.Trained.Count, report.TrainRows);
        }

        [Fact]
        public void Backtest_CapsExtremeReturns()
        {
            var rows = Synthetic(20).Select(e => e.ItemKey == "i:3" ? e with { NetReturn = 500.0 } : e).ToList();
            var report = BacktestRunner.Run(rows, new[] { new Recorder() }, Loose with { TopK = 1, ReturnCap = 2.0 });
            Assert.Equal(2.0, report.Strategies[0].MeanReturn, 9);
        }

        [Fact]
        public void Backtest_FiltersIlliquidCandidates()
        {
            var rows = Synthetic(20);   // SoldPerDay is NaN everywhere
            var report = BacktestRunner.Run(rows, new[] { new Recorder() }, Loose with { MinSoldPerDay = 1 });
            Assert.Equal(0, report.Universe.Picks);
        }

        [Fact]
        public void Backtest_WithoutOutcomes_ExplainsWhy()
        {
            var rows = Synthetic(5).Select(e => e with { NetReturn = null }).ToList();
            var ex = Assert.Throws<InvalidOperationException>(() => BacktestRunner.Run(rows, new[] { new Recorder() }, Loose));
            Assert.Contains("horizon", ex.Message);
        }

        [Fact]
        public void Csv_HasOneCellPerHeaderColumn_AndEmptyForUnknown()
        {
            var e = Example(T0, "i:1,odd", 0.5, 0.1);
            using var w = new StringWriter();
            TrainingCsv.Write(w, new[] { e });
            var lines = w.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Assert.Equal(3 + TrainingFeatures.Count + 1, lines[0].Split(',').Length);
            Assert.StartsWith($"{T0},\"i:1,odd\",10000,,", lines[1]);   // quoted key, then NaN logBuyout as empty
            Assert.EndsWith(",0.1", lines[1]);
        }

        [Fact]
        public void Builder_ReadsFromTheHistoryStore()
        {
            var db = Path.Combine(Path.GetTempPath(), $"TsmTrain_{Guid.NewGuid():N}.db");
            try
            {
                using (var store = new HistoryStore(db))
                {
                    var sets = Enumerable.Range(0, 30).Select(h => new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Realm-A", T0 + h * H,
                        new[] { "minBuyout", "marketValue", "numAuctions" },
                        new List<DatasetRow> { new("i:7", new long[] { h < 24 ? 10000 : 11000, 20000, 5 }) })).ToList();
                    store.InsertDatasetValues(sets);

                    Assert.Contains(store.ListSeries(), s => s.scope == "Realm-A" && s.field == "minBuyout" && s.items == 1);
                    var rows = TrainingDataBuilder.Build(store, "Realm-A", null, new TrainingOptions(HorizonHours: 24));
                    Assert.Equal(30, rows.Count);
                    Assert.Equal(11000 * 0.95 / 10000 - 1, rows.First(r => r.Time == T0).NetReturn!.Value, 9);
                }
            }
            finally
            {
                SQLiteConnection.ClearAllPools();
                foreach (var f in new[] { db, db + "-wal", db + "-shm" })
                    try { File.Delete(f); } catch { }
            }
        }
    }
}
