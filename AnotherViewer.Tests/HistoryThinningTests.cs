using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class HistoryThinningTests : IDisposable
    {
        private readonly string _db = Path.Combine(Path.GetTempPath(), $"TsmThin_{Guid.NewGuid():N}.db");
        private readonly HistoryStore _store;
        // 2027-01-15 12:34:56 UTC: deliberately not on a day or week boundary
        private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_016_496);

        public HistoryThinningTests() { _store = new HistoryStore(_db); }

        public void Dispose()
        {
            _store.Dispose();
            SQLiteConnection.ClearAllPools();
            foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" })
                try { File.Delete(f); } catch { }
        }

        private void Insert(string itemKey, IEnumerable<long> times, string scope = "Normal-Horde", string field = "minBuyout")
        {
            // One batched call (a single transaction) keeps the tests fast
            var datasets = times.Select(t => new Dataset("AUCTIONDB_NON_COMMODITY_DATA", scope, t, new[] { field },
                new List<DatasetRow> { new DatasetRow(itemKey, new long[] { t % 100000 }) })).ToList();
            _store.InsertDatasetValues(datasets);
        }

        private static IEnumerable<long> Hourly(DateTimeOffset now, int days) =>
            Enumerable.Range(0, days * 24).Select(h => now.ToUnixTimeSeconds() - h * 3600L).Reverse();

        private List<long> Times(string itemKey, string scope = "Normal-Horde", string field = "minBuyout") =>
            _store.QueryHistory(scope, itemKey, field, 0).Select(p => p.downloadTime).ToList();

        [Fact]
        public void Policy_CutoffsAreAlignedAndOrdered()
        {
            var p = new RetentionPolicy();
            Assert.Equal(0, p.FullResolutionCutoff(Now) % 86400);
            Assert.Equal(0, p.DailyCutoff(Now) % (7 * 86400));
            Assert.True(p.DailyCutoff(Now) <= p.FullResolutionCutoff(Now));
            Assert.True(p.FullResolutionCutoff(Now) <= Now.ToUnixTimeSeconds() - 6 * 86400);
        }

        [Fact]
        public void Thin_KeepsEverythingRecent()
        {
            var times = Hourly(Now, 5).ToList();
            Insert("15510", times);
            var result = _store.Thin(now: Now);
            Assert.Equal(0, result.Total);
            Assert.Equal(times.Count, Times("15510").Count);
        }

        [Fact]
        public void Thin_DailyZone_KeepsLatestPointOfEachDay()
        {
            var policy = new RetentionPolicy();
            var all = Hourly(Now, 60).ToList();            // 60 days hourly: recent + daily zones only
            Insert("15510", all);
            long full = policy.FullResolutionCutoff(Now);

            _store.Thin(policy, Now);
            var kept = Times("15510");

            // recent zone untouched
            Assert.Equal(all.Count(t => t >= full), kept.Count(t => t >= full));

            // older zone: exactly one per UTC day, and it is that day's latest original point
            var olderKept = kept.Where(t => t < full).ToList();
            Assert.Equal(olderKept.Count, olderKept.Select(t => t / 86400).Distinct().Count());
            var expectedLatest = all.Where(t => t < full).GroupBy(t => t / 86400).Select(g => g.Max()).OrderBy(t => t);
            Assert.Equal(expectedLatest, olderKept);
        }

        [Fact]
        public void Thin_WeeklyZone_KeepsLatestPointOfEachWeek()
        {
            var policy = new RetentionPolicy(7, 90);
            var all = Hourly(Now, 150).ToList();
            Insert("15510", all);
            long daily = policy.DailyCutoff(Now);

            _store.Thin(policy, Now);
            var kept = Times("15510");

            var weekly = kept.Where(t => t < daily).ToList();
            Assert.Equal(weekly.Count, weekly.Select(t => t / (7 * 86400)).Distinct().Count());
            var expected = all.Where(t => t < daily).GroupBy(t => t / (7 * 86400)).Select(g => g.Max()).OrderBy(t => t);
            Assert.Equal(expected, weekly);

            // the daily zone still has one point per day
            var dailyZone = kept.Where(t => t >= daily && t < policy.FullResolutionCutoff(Now)).ToList();
            Assert.Equal(dailyZone.Count, dailyZone.Select(t => t / 86400).Distinct().Count());
        }

        [Fact]
        public void Thin_IsIdempotent()
        {
            Insert("15510", Hourly(Now, 100));
            var first = _store.Thin(now: Now);
            Assert.True(first.Total > 0);
            var before = Times("15510");
            var second = _store.Thin(now: Now);
            Assert.Equal(0, second.Total);
            Assert.Equal(before, Times("15510"));
        }

        [Fact]
        public void Thin_RunningLaterOnlyThinsFurther_NeverLosesABucket()
        {
            var all = Hourly(Now, 30).ToList();
            Insert("15510", all);
            _store.Thin(now: Now);
            var daysAfterFirst = Times("15510").Select(t => t / 86400).Distinct().ToList();

            _store.Thin(now: Now.AddDays(20));  // time passes, no new data
            var daysAfterSecond = Times("15510").Select(t => t / 86400).Distinct().ToList();
            Assert.Equal(daysAfterFirst, daysAfterSecond);   // still one point per day that had data (30 days < 90)
        }

        [Fact]
        public void Thin_TreatsSeriesIndependently()
        {
            Insert("15510", Hourly(Now, 30));
            Insert("15510", Hourly(Now, 30), field: "numAuctions");
            Insert("25", Hourly(Now, 30), scope: "Other-Realm");
            Insert("99", new long[] { Now.ToUnixTimeSeconds() - 20 * 86400 });   // single old point

            _store.Thin(now: Now);

            Assert.Equal(Times("15510"), Times("15510", field: "minBuyout"));
            Assert.Equal(Times("15510").Count, Times("15510", field: "numAuctions").Count);
            Assert.NotEmpty(Times("25", "Other-Realm"));
            Assert.Single(Times("99"));                 // a lone old point is never deleted
        }

        [Fact]
        public void Thin_InvalidPolicy_Throws()
        {
            Assert.Throws<ArgumentException>(() => _store.Thin(new RetentionPolicy(30, 10), Now));
            Assert.Throws<ArgumentException>(() => _store.Thin(new RetentionPolicy(0, 10), Now));
        }

        [Fact]
        public void ThinIfDue_RunsAtMostOncePerDay()
        {
            var file = Path.Combine(Path.GetTempPath(), "none.lua");
            var c = new SnapshotCollector(file, _store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)
            { Retention = new RetentionPolicy() };
            Assert.NotNull(c.ThinIfDue(Now));
            Assert.Null(c.ThinIfDue(Now.AddHours(3)));
            Assert.NotNull(c.ThinIfDue(Now.AddHours(25)));
            c.Retention = null;
            Assert.Null(c.ThinIfDue(Now.AddDays(5)));
        }

        [Fact]
        public void FromSettings_KeepFullHistory_DisablesThinning()
        {
            Assert.Null(RetentionPolicy.FromSettings(new Settings { KeepFullHistory = true }));
        }

        [Fact]
        public void FromSettings_UsesConfiguredDays_OrDefaultsWhenInvalid()
        {
            Assert.Equal(new RetentionPolicy(14, 120),
                RetentionPolicy.FromSettings(new Settings { HistoryFullResolutionDays = 14, HistoryDailyDays = 120 }));
            Assert.Equal(new RetentionPolicy(),
                RetentionPolicy.FromSettings(new Settings { HistoryFullResolutionDays = 30, HistoryDailyDays = 10 }));
        }

        [Fact]
        public void KeepFullHistory_DefaultsOff_AndSurvivesSaveLoad()
        {
            Assert.False(new Settings().KeepFullHistory);
            var path = Path.Combine(Path.GetTempPath(), "av-settings-" + Guid.NewGuid() + ".json");
            try
            {
                var m = new SettingsManager(path);
                m.Current.KeepFullHistory = true;
                m.Save();
                var m2 = new SettingsManager(path);
                m2.Load();
                Assert.True(m2.Current.KeepFullHistory);
            }
            finally { File.Delete(path); }
        }
    }
}
