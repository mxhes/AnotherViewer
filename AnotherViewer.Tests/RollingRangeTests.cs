using System;
using System.Linq;
using AnotherViewer.Core;
using Xunit;

namespace AnotherViewer.Tests
{
    public class RollingRangeTests
    {
        private static ChartSeries Series(params (double t, double v)[] pts) =>
            new("minBuyout", "Min Buyout", ChartAxis.Gold, pts.Select(p => new ChartPoint(p.t, p.v)).ToList());

        private const double Hour = 3600;

        [Fact]
        public void WindowFor_MatchesTheTimeframes()
        {
            Assert.Equal(TimeSpan.FromHours(24), RollingRange.WindowFor(HistoryTimeframe.Last24Hours));
            Assert.Equal(TimeSpan.FromHours(24), RollingRange.WindowFor(HistoryTimeframe.Last7Days));
            Assert.Equal(TimeSpan.FromDays(7), RollingRange.WindowFor(HistoryTimeframe.Last30Days));
            Assert.Equal(TimeSpan.FromDays(7), RollingRange.WindowFor(HistoryTimeframe.Last90Days));
            Assert.Equal(TimeSpan.FromDays(7), RollingRange.WindowFor(HistoryTimeframe.All));
        }

        [Fact]
        public void For_FewerThan4ValuesInWindow_IsNull()
        {
            var r = RollingRange.For(Series((0, 1), (Hour, 2), (2 * Hour, 3)), TimeSpan.FromHours(24));
            Assert.Equal(3, r.Count);
            Assert.All(r, p => Assert.Null(p));
            Assert.Empty(RollingRange.For(Series(), TimeSpan.FromHours(24)));
        }

        [Fact]
        public void For_ComputesMedianAndSd()
        {
            // sample sd (n-1), like the volatility in PriceStats
            var even = RollingRange.For(Series((0, 1), (Hour, 2), (2 * Hour, 3), (3 * Hour, 4)), TimeSpan.FromHours(24));
            var p4 = even[3]!;
            Assert.Equal(3 * Hour, p4.UnixSeconds);
            Assert.Equal(2.5, p4.Median, 6);
            Assert.Equal(2.5 - Math.Sqrt(5.0 / 3), p4.Low, 6);
            Assert.Equal(2.5 + Math.Sqrt(5.0 / 3), p4.High, 6);

            var odd = RollingRange.For(Series((0, 1), (Hour, 2), (2 * Hour, 3), (3 * Hour, 4), (4 * Hour, 5)), TimeSpan.FromHours(24));
            Assert.Equal(3, odd[4]!.Median, 6);
            Assert.Equal(3 + Math.Sqrt(2.5), odd[4]!.High, 6);
            Assert.Null(odd[2]);
        }

        [Fact]
        public void For_WindowIsTrailingAndExcludesTheOldEdge()
        {
            // window 3 h: at t=4h the window is (1h, 4h] = 2h,3h,4h -> 3 values -> gap
            var r = RollingRange.For(Series((0, 1), (Hour, 2), (2 * Hour, 3), (3 * Hour, 4), (4 * Hour, 5)), TimeSpan.FromHours(3));
            Assert.Null(r[2]);
            Assert.Null(r[3]);   // (0,3h] = 1h,2h,3h
            Assert.Null(r[4]);
        }

        [Fact]
        public void For_GapLongerThanTheWindow_Breaks()
        {
            double d = 2 * 86400;
            var r = RollingRange.For(Series((0, 1), (Hour, 2), (2 * Hour, 3), (3 * Hour, 4), (d, 5), (d + Hour, 6), (d + 2 * Hour, 7)),
                TimeSpan.FromHours(24));
            Assert.NotNull(r[3]);
            Assert.Null(r[4]);
            Assert.Null(r[5]);
            Assert.Null(r[6]);
        }
    }
}
