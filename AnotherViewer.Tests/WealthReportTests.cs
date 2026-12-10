using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core.Ledger;

namespace AnotherViewer.Tests
{
    public class WealthReportTests
    {
        private static readonly DateOnly Today = new(2026, 12, 10);

        private static NetWorthPoint Point(DateOnly day, long gold, long items, int unpriced = 0) =>
            new("Normal-Horde", day, gold, items, 5, unpriced, DateTimeOffset.UnixEpoch);

        [Fact]
        public void GoldSeries_CarriesEachCharactersLastValueForward()
        {
            var main = new[] { (10L, 100L), (14L, 150L) };
            var bank = new[] { (12L, 1000L), (16L, 0L) };
            var series = WealthReport.GoldSeries(new IReadOnlyList<(long Minute, long Copper)>[] { main, bank });
            Assert.Equal(new[]
            {
                (600L, 100L),          // minute 10: only Main exists yet
                (720L, 1100L),         // minute 12: Bank joins
                (840L, 1150L),         // minute 14
                (960L, 150L),          // minute 16: Bank drops to 0
            }, series.ToArray());
        }

        [Fact]
        public void GoldSeries_NoLogs_IsEmpty()
        {
            Assert.Empty(WealthReport.GoldSeries(Array.Empty<IReadOnlyList<(long Minute, long Copper)>>()));
        }

        [Fact]
        public void Summarize_ChangesAreNullUntilThereIsHistory()
        {
            var s = WealthReport.Summarize(new[] { Point(Today, 100, 50, unpriced: 2) }, Today);
            Assert.Equal(100, s.Gold);
            Assert.Equal(50, s.ItemsValue);
            Assert.Equal(150, s.NetWorth);
            Assert.Null(s.Change7d);
            Assert.Null(s.Change30d);
            Assert.Equal(2, s.UnpricedCount);
        }

        [Fact]
        public void Summarize_NoPoints_IsAllBlank()
        {
            var s = WealthReport.Summarize(Array.Empty<NetWorthPoint>(), Today);
            Assert.Null(s.Gold);
            Assert.Null(s.NetWorth);
            Assert.Null(s.Change7d);
        }

        [Fact]
        public void Summarize_ComparesWithThePointAtOrBefore7DaysAgo()
        {
            var points = new[]
            {
                Point(Today.AddDays(-40), 10, 0),
                Point(Today.AddDays(-9), 100, 0),    // newest at or before today-7
                Point(Today.AddDays(-5), 500, 0),    // too recent to compare with
                Point(Today, 700, 100),
            };
            var s = WealthReport.Summarize(points, Today);
            Assert.Equal(800, s.NetWorth);
            Assert.Equal(800 - 100, s.Change7d);
            Assert.Equal(800 - 10, s.Change30d);
        }

        [Fact]
        public void Summarize_ANewestPointOlderThanTheWindow_IsNotComparedWithItself()
        {
            var s = WealthReport.Summarize(new[] { Point(Today.AddDays(-10), 100, 0) }, Today);
            Assert.Equal(100, s.NetWorth);
            Assert.Null(s.Change7d);
        }
    }
}
