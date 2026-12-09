using System;
using System.Collections.Generic;

namespace AnotherViewer.Core.Analysis
{
    /// <summary>
    /// Statistics over one price series. Everything that needs history returns null until the series
    /// is long enough to mean something (see <see cref="MinSamples"/> and <see cref="MinSpanHours"/>).
    /// </summary>
    public sealed record PriceStats(
        int Count,
        double SpanHours,
        long Latest,
        double Mean,
        long Min,
        long Max,
        double? Change24hPercent,
        double? Change7dPercent,
        double? VolatilityPercent,
        double? ZScore,
        double? TrendPercentPerDay,
        double Median = 0,
        IReadOnlyList<long>? Spark = null)
    {
        /// <summary>Fewest snapshots before volatility, z-score and trend are reported.</summary>
        public const int MinSamples = 6;
        /// <summary>Shortest time span before the trend is reported (a few hours of noise is not a trend).</summary>
        public const double MinSpanHours = 12;

        /// <summary>Computes the statistics of a time-ordered series, or null for an empty one.</summary>
        public static PriceStats? Compute(IReadOnlyList<(long downloadTime, long value)> points)
        {
            int n = points.Count;
            if (n == 0)
                return null;

            var first = points[0];
            var last = points[n - 1];
            double spanHours = (last.downloadTime - first.downloadTime) / 3600.0;

            double sum = 0;
            long min = long.MaxValue, max = long.MinValue;
            foreach (var (_, v) in points)
            {
                sum += v;
                if (v < min) min = v;
                if (v > max) max = v;
            }
            double mean = sum / n;

            double? change24 = ChangeOver(points, 24 * 3600L);
            double? change7d = ChangeOver(points, 7 * 24 * 3600L);

            double? volatility = null, z = null, trend = null;
            if (n >= MinSamples && mean > 0)
            {
                double variance = 0;
                foreach (var (_, v) in points)
                    variance += (v - mean) * (v - mean);
                double std = Math.Sqrt(variance / (n - 1));

                volatility = std / mean * 100;
                if (std > 0)
                    z = (last.value - mean) / std;

                if (spanHours >= MinSpanHours)
                    trend = SlopePercentPerDay(points, first.downloadTime, mean);
            }

            var sorted = new long[n];
            for (int i = 0; i < n; i++) sorted[i] = points[i].value;
            Array.Sort(sorted);
            double median = n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0;

            return new PriceStats(n, spanHours, last.value, mean, min, max, change24, change7d, volatility, z, trend, median, SparklineData.Downsample(points));
        }

        /// <summary>
        /// Percent change from the newest point at or before (latest - window) to the latest point; null if the
        /// series does not reach back that far or the old value is zero.
        /// </summary>
        private static double? ChangeOver(IReadOnlyList<(long downloadTime, long value)> points, long windowSeconds)
        {
            var last = points[^1];
            long target = last.downloadTime - windowSeconds;
            if (points[0].downloadTime > target)
                return null;

            long old = 0;
            for (int i = points.Count - 1; i >= 0; i--)
            {
                if (points[i].downloadTime <= target) { old = points[i].value; break; }
            }
            return old > 0 ? (last.value - old) * 100.0 / old : null;
        }

        /// <summary>Least-squares slope of value over time, as percent of the mean per day.</summary>
        private static double? SlopePercentPerDay(IReadOnlyList<(long downloadTime, long value)> points, long t0, double mean)
        {
            double n = points.Count, sx = 0, sy = 0, sxx = 0, sxy = 0;
            foreach (var (t, v) in points)
            {
                double x = (t - t0) / 3600.0;
                sx += x; sy += v; sxx += x * x; sxy += x * v;
            }
            double denominator = n * sxx - sx * sx;
            if (Math.Abs(denominator) < 1e-9)
                return null;
            double slopePerHour = (n * sxy - sx * sy) / denominator;
            return slopePerHour * 24 / mean * 100;
        }
    }
}
