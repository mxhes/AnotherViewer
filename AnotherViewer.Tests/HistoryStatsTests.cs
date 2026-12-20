using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class HistoryStatsTests : IDisposable
    {
        private const long Day0 = 1_796_774_400;   // a UTC midnight
        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"AnotherViewerStats_{Guid.NewGuid()}");
        private readonly HistoryStore _store;

        public HistoryStatsTests()
        {
            Directory.CreateDirectory(_dir);
            _store = new HistoryStore(Path.Combine(_dir, "history.db"));
        }

        public void Dispose()
        {
            System.Data.SQLite.SQLiteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }

        private void Add(long time, string item, long buyout) =>
            _store.InsertDatasetValues(new List<Dataset>
            {
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", time,
                    new[] { "itemString", "minBuyout" }, new List<DatasetRow> { new DatasetRow(item, new long[] { 1, buyout }) })
            });

        [Fact]
        public void FromTimes_NoSnapshots_IsEmpty()
        {
            var stats = HistoryStats.FromTimes(Array.Empty<long>(), 0, 0, 0);
            Assert.Equal(0, stats.Snapshots);
            Assert.Null(stats.First);
            Assert.Equal(TimeSpan.Zero, stats.Span);
            Assert.Empty(stats.PerDay);
        }

        [Fact]
        public void FromTimes_FindsLongestGap_GapCount_AndPerDayCounts()
        {
            var times = new long[]
            {
                Day0 + 3600, Day0 + 7200, Day0 + 10800,                // day 1: three snapshots one hour apart
                Day0 + 86400 + 3600 * 10,                              // day 2: first one 31 h after the previous
                Day0 + 86400 + 3600 * 12                               // 2 h later
            };
            var stats = HistoryStats.FromTimes(times, 100, 10, 2048);

            Assert.Equal(5, stats.Snapshots);
            Assert.Equal(TimeSpan.FromHours(31), stats.LongestGap);
            Assert.Equal(1, stats.GapsOverSixHours);
            Assert.Equal(new[] { 3, 2 }, stats.PerDay.Select(d => d.Snapshots).ToArray());
            Assert.Equal(TimeSpan.FromHours(35), stats.Span);
            Assert.Equal(100, stats.Samples);
            Assert.Equal(2048, stats.FileBytes);
        }

        [Fact]
        public void GetStats_CountsSnapshotsOnceAcrossItems()
        {
            foreach (long t in new[] { Day0 + 3600, Day0 + 7200, Day0 + 3600 * 20 })
            {
                Add(t, "100", 500);
                Add(t, "200", 900);
            }

            var stats = _store.GetStats();

            Assert.Equal(3, stats.Snapshots);
            Assert.Equal(4, stats.Series);   // two items, two fields each
            Assert.Equal(12, stats.Samples);   // itemString and minBuyout for two items at three times
            Assert.Equal(1, stats.GapsOverSixHours);
            Assert.True(stats.FileBytes > 0);
        }

        [Fact]
        public void BackupTo_CopiesTheHistory_AndLeavesNoTempFile()
        {
            Add(Day0 + 3600, "100", 500);
            string target = Path.Combine(_dir, "backups", "copy.db");

            _store.BackupTo(target);

            Assert.True(File.Exists(target));
            Assert.False(File.Exists(target + ".tmp"));
            using var copy = new HistoryStore(target);
            var points = copy.QueryHistory("Normal-Horde", "100", "minBuyout", 0);
            Assert.Single(points);
            Assert.Equal(500, points[0].value);
        }

        [Fact]
        public void BackupTo_ReplacesAnExistingFile()
        {
            Add(Day0 + 3600, "100", 500);
            string target = Path.Combine(_dir, "copy.db");
            File.WriteAllText(target, "old");

            _store.BackupTo(target);

            using var copy = new HistoryStore(target);
            Assert.Single(copy.QueryHistory("Normal-Horde", "100", "minBuyout", 0));
        }
    }
}
