using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class SparklineDataTests
    {
        private static List<(long, long)> Series(int n, System.Func<int, long> value) =>
            Enumerable.Range(0, n).Select(i => (1_000L + i * 3600L, value(i))).ToList();

        [Fact]
        public void Compute_KeepsEveryPointOfAShortSeries()
        {
            var stats = PriceStats.Compute(Series(10, i => 100 + i))!;
            Assert.Equal(Enumerable.Range(0, 10).Select(i => 100L + i), stats.Spark);
        }

        [Fact]
        public void Compute_DownsamplesALongSeries_KeepingTheEndsAndTheOrder()
        {
            var stats = PriceStats.Compute(Series(300, i => 1000 + i))!;

            Assert.Equal(SparklineData.MaxPoints, stats.Spark!.Count);
            Assert.Equal(1000, stats.Spark[0]);
            Assert.Equal(1299, stats.Spark[^1]);
            Assert.Equal(stats.Spark.OrderBy(v => v), stats.Spark);   // still rising
        }

        [Fact]
        public void Compute_ASinglePoint_HasNoSparkline()
        {
            // one point is not a line
            Assert.Null(PriceStats.Compute(Series(1, _ => 500))!.Spark);
        }
    }

    public class SparklineShapeTests
    {
        [Theory]
        [InlineData(new long[] { 100, 110, 120 }, SparklineTrend.Up)]
        [InlineData(new long[] { 120, 110, 100 }, SparklineTrend.Down)]
        [InlineData(new long[] { 100, 130, 100 }, SparklineTrend.Flat)]
        [InlineData(new long[] { 100, 100, 100 }, SparklineTrend.Flat)]
        [InlineData(new long[] { 100 }, SparklineTrend.Flat)]
        public void Trend_ComparesTheLastPointWithTheFirst(long[] values, SparklineTrend expected) =>
            Assert.Equal(expected, SparklineData.TrendOf(values));

        [Fact]
        public void Points_FillTheBox_WithHighValuesAtTheTop()
        {
            var pts = SparklineData.Points(new long[] { 10, 20, 30 }, width: 100, height: 20, padding: 2);

            Assert.Equal(3, pts.Count);
            Assert.Equal(2, pts[0].X, 3);
            Assert.Equal(98, pts[2].X, 3);
            Assert.Equal(18, pts[0].Y, 3);   // lowest value: bottom edge (inside the padding)
            Assert.Equal(2, pts[2].Y, 3);    // highest value: top edge
        }

        [Fact]
        public void Points_AFlatSeries_IsAHorizontalLineInTheMiddle()
        {
            var pts = SparklineData.Points(new long[] { 500, 500, 500 }, 100, 20, 2);
            Assert.All(pts, p => Assert.Equal(10, p.Y, 3));
        }

        [Fact]
        public void Points_FewerThanTwoValues_DrawNothing()
        {
            Assert.Empty(SparklineData.Points(new long[] { 5 }, 100, 20, 2));
            Assert.Empty(SparklineData.Points(System.Array.Empty<long>(), 100, 20, 2));
        }
    }

    public class SparklineColumnTests
    {
        [Fact]
        public void TheCatalogHasAPriceChartColumn_ThatCannotBeASortPath()
        {
            Assert.True(AnalysisColumns.IsKnown("Sparkline"));
            Assert.Equal("Sparkline", AnalysisColumns.IdForHeader("Price 7d"));

            var cleaned = AnalysisViews.Sanitize(AnalysisViews.Default with { Name = "x", SortPath = "Sparkline" });
            Assert.Equal("FlipProfit", cleaned!.SortPath);   // not sortable: falls back like Flags
        }
    }
}
