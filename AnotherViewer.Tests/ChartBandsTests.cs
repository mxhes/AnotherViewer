using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class ChartBandsTests
    {
        private static ChartSeries Series(params double[] values) =>
            new("minBuyout", "Min buyout", ChartAxis.Gold, values.Select((v, i) => new ChartPoint(1000 + i * 60, v)).ToList());

        [Fact]
        public void For_ReturnsMinMeanAndMaxOfTheShownPoints()
        {
            var bands = ChartBands.For(Series(10, 30, 20, 40));

            Assert.NotNull(bands);
            Assert.Equal(10, bands!.Min);
            Assert.Equal(25, bands.Mean);
            Assert.Equal(40, bands.Max);
        }

        [Fact]
        public void For_SpansTheSeriesFromFirstToLastPoint()
        {
            var bands = ChartBands.For(Series(1, 2, 3))!;

            Assert.Equal(1000, bands.FromUnixSeconds);
            Assert.Equal(1120, bands.ToUnixSeconds);
        }

        [Fact]
        public void For_ASinglePoint_HasNoBands()
        {
            // one point has no range: three lines on top of the marker would only add clutter
            Assert.Null(ChartBands.For(Series(5)));
            Assert.Null(ChartBands.For(Series()));
        }

        [Fact]
        public void For_AnAllZeroSeries_StillHasBands()
        {
            var bands = ChartBands.For(Series(0, 0, 0))!;
            Assert.Equal(0, bands.Min);
            Assert.Equal(0, bands.Max);
        }
    }

    public class ShowBandsViewModelTests
    {
        [Fact]
        public void ShowBands_IsOffByDefault_AndRaisesChartChangedWithoutChangingTheSeries()
        {
            var detail = new ItemDetailViewModel(null, new FakeDialogs());
            int redraws = 0;
            detail.ChartChanged += (_, _) => redraws++;
            var before = detail.ChartSeries;

            Assert.False(detail.ShowBands);
            detail.ShowBands = true;

            Assert.True(detail.ShowBands);
            Assert.Equal(1, redraws);
            Assert.Same(before, detail.ChartSeries);   // only the drawing changes; no reload of history
        }
    }
}
