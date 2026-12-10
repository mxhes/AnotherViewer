using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AnotherViewer.Core
{
    /// <summary>The dashed forecast segment: from the newest Min Buyout point to the predicted price (values in gold).</summary>
    public sealed record ForecastLine(double FromUnixSeconds, double FromValue, double ToUnixSeconds, double ToValue, string Label);

    public static class ChartForecast
    {
        /// <summary>
        /// The model's forecast for the Min Buyout series, or null when there is nothing honest to draw: no score,
        /// no horizon, no Min Buyout series among those shown, normalized values (not prices), or a newest point
        /// older than the horizon. The model's return is net of the 5% auction house cut, so the predicted price is
        /// newest × (1 + return) ÷ 0.95.
        /// </summary>
        public static ForecastLine? For(IReadOnlyList<ChartSeries> shown, double? modelReturn, int horizonHours,
            bool normalized, DateTimeOffset now)
        {
            if (modelReturn is not double ret || double.IsNaN(ret) || horizonHours <= 0 || normalized)
                return null;
            var series = shown.FirstOrDefault(s => s.Field == "minBuyout" && s.Axis == ChartAxis.Gold);
            if (series == null || series.Points.Count == 0)
                return null;

            var newest = series.Points[^1];
            if (newest.UnixSeconds < now.ToUnixTimeSeconds() - horizonHours * 3600.0)
                return null;

            long price = (long)Math.Round(newest.Value * 10000.0 * (1 + ret) / 0.95, MidpointRounding.AwayFromZero);
            if (price < 0)
                price = 0;
            double percent = ret * 100;
            string sign = Math.Round(percent) < 0 ? "-" : "+";
            string label = string.Create(CultureInfo.InvariantCulture,
                $"Model: {PriceFormatter.Format(price)} in {horizonHours}h ({sign}{Math.Abs(percent):0}%, a guess)");
            return new ForecastLine(newest.UnixSeconds, newest.Value, newest.UnixSeconds + horizonHours * 3600.0, price / 10000.0, label);
        }
    }
}
