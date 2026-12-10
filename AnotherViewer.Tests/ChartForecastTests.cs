using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core;
using Xunit;

namespace AnotherViewer.Tests
{
    public class ChartForecastTests
    {
        private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        // values are gold, like ChartSeries from HistoryChartData
        private static ChartSeries MinBuyout(double newestGold, double ageHours = 1) =>
            new("minBuyout", "Min Buyout", ChartAxis.Gold, new[]
            {
                new ChartPoint(Now.ToUnixTimeSeconds() - (ageHours + 1) * 3600, newestGold * 0.9),
                new ChartPoint(Now.ToUnixTimeSeconds() - ageHours * 3600, newestGold),
            });

        [Fact]
        public void Forecast_PriceAndLabel()
        {
            var f = ChartForecast.For(new[] { MinBuyout(1.0) }, 0.14, 24, false, Now)!;
            Assert.Equal(1.0, f.FromValue, 9);
            Assert.Equal(Now.ToUnixTimeSeconds() - 3600, f.FromUnixSeconds);
            Assert.Equal(Now.ToUnixTimeSeconds() - 3600 + 24 * 3600, f.ToUnixSeconds);
            Assert.Equal(1.2, f.ToValue, 9);   // round(10000 * 1.14 / 0.95) = 12000 copper
            Assert.Equal("Model: 1g 20s 0c in 24h (+14%, a guess)", f.Label);
        }

        [Fact]
        public void Forecast_NegativeReturn_ShowsMinus()
        {
            var f = ChartForecast.For(new[] { MinBuyout(1.0) }, -0.10, 24, false, Now)!;
            Assert.True(f.ToValue < f.FromValue);
            Assert.Contains("(-10%, a guess)", f.Label);
        }

        [Fact]
        public void Forecast_HiddenWhenNormalizedNoScoreNoMinBuyoutOrStale()
        {
            var ok = new[] { MinBuyout(1.0) };
            Assert.NotNull(ChartForecast.For(ok, 0.1, 24, false, Now));
            Assert.Null(ChartForecast.For(ok, 0.1, 24, true, Now));
            Assert.Null(ChartForecast.For(ok, null, 24, false, Now));
            Assert.Null(ChartForecast.For(ok, 0.1, 0, false, Now));
            var other = new ChartSeries("marketValue", "Market Value", ChartAxis.Gold, ok[0].Points);
            Assert.Null(ChartForecast.For(new[] { other }, 0.1, 24, false, Now));
            Assert.Null(ChartForecast.For(Array.Empty<ChartSeries>(), 0.1, 24, false, Now));
            Assert.Null(ChartForecast.For(new[] { MinBuyout(1.0, ageHours: 30) }, 0.1, 24, false, Now));
            var empty = new ChartSeries("minBuyout", "Min Buyout", ChartAxis.Gold, new List<ChartPoint>());
            Assert.Null(ChartForecast.For(new[] { empty }, 0.1, 24, false, Now));
        }
    }
}
