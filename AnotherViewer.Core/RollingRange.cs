using System;
using System.Collections.Generic;

namespace AnotherViewer.Core
{
    /// <summary>The typical range of a series at one point: rolling median and median ± 1 standard deviation.</summary>
    public sealed record RangePoint(double UnixSeconds, double Median, double Low, double High);

    /// <summary>Rolling median ± 1 sd over a trailing time window, for the history chart's "Typical range".</summary>
    public static class RollingRange
    {
        /// <summary>Fewest values in a window before a range is reported there.</summary>
        public const int MinValues = 4;

        public static TimeSpan WindowFor(HistoryTimeframe timeframe) => timeframe switch
        {
            HistoryTimeframe.Last24Hours or HistoryTimeframe.Last7Days => TimeSpan.FromHours(24),
            _ => TimeSpan.FromDays(7)
        };

        /// <summary>
        /// One entry per series point: the range over the points with time in (t − window, t], or null (a gap) when
        /// fewer than <see cref="MinValues"/> values fall in it. The standard deviation is the sample one (÷ n − 1),
        /// the same convention as the volatility in <c>PriceStats</c>.
        /// </summary>
        public static IReadOnlyList<RangePoint?> For(ChartSeries series, TimeSpan window)
        {
            var points = series.Points;
            var result = new RangePoint?[points.Count];
            double span = window.TotalSeconds;
            int start = 0;
            var buffer = new List<double>();
            for (int i = 0; i < points.Count; i++)
            {
                double t = points[i].UnixSeconds;
                while (start < i && points[start].UnixSeconds <= t - span)
                    start++;
                int n = i - start + 1;
                if (n < MinValues)
                    continue;

                buffer.Clear();
                double sum = 0;
                for (int j = start; j <= i; j++)
                {
                    buffer.Add(points[j].Value);
                    sum += points[j].Value;
                }
                double mean = sum / n;
                double ss = 0;
                foreach (var v in buffer)
                    ss += (v - mean) * (v - mean);
                double sd = Math.Sqrt(ss / (n - 1));

                buffer.Sort();
                double median = n % 2 == 1 ? buffer[n / 2] : (buffer[n / 2 - 1] + buffer[n / 2]) / 2;
                result[i] = new RangePoint(t, median, median - sd, median + sd);
            }
            return result;
        }
    }
}
