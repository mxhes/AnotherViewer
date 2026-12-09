using System;
using System.Collections.Generic;

namespace AnotherViewer.Core.Analysis
{
    public enum SparklineTrend { Flat, Up, Down }

    /// <summary>The numbers behind the small price line in the Analysis grid (drawing is left to the window).</summary>
    public static class SparklineData
    {
        /// <summary>A week of snapshots can be hundreds of points; a line a few dozen pixels wide needs far fewer.</summary>
        public const int MaxPoints = 24;

        /// <summary>At most <see cref="MaxPoints"/> values, evenly spread over the series with both ends kept; null for fewer than two points.</summary>
        public static IReadOnlyList<long>? Downsample(IReadOnlyList<(long downloadTime, long value)> points)
        {
            int n = points.Count;
            if (n < 2)
                return null;
            int k = Math.Min(n, MaxPoints);
            var result = new long[k];
            for (int i = 0; i < k; i++)
                result[i] = points[k == n ? i : (int)Math.Round(i * (n - 1.0) / (k - 1))].value;
            return result;
        }

        /// <summary>Up when the last value is above the first, Down when below, otherwise Flat.</summary>
        public static SparklineTrend TrendOf(IReadOnlyList<long> values)
        {
            if (values.Count < 2) return SparklineTrend.Flat;
            long first = values[0], last = values[^1];
            return last > first ? SparklineTrend.Up : last < first ? SparklineTrend.Down : SparklineTrend.Flat;
        }

        /// <summary>Positions (y grows downward, so high values are near the top) inside a box with the given padding; empty for fewer than two values.</summary>
        public static IReadOnlyList<(double X, double Y)> Points(IReadOnlyList<long> values, double width, double height, double padding)
        {
            if (values.Count < 2)
                return Array.Empty<(double, double)>();

            long min = long.MaxValue, max = long.MinValue;
            foreach (var v in values) { if (v < min) min = v; if (v > max) max = v; }

            double innerW = Math.Max(0, width - 2 * padding), innerH = Math.Max(0, height - 2 * padding);
            var result = new (double, double)[values.Count];
            for (int i = 0; i < values.Count; i++)
            {
                double x = padding + innerW * i / (values.Count - 1);
                double y = max == min ? height / 2 : padding + innerH * (max - values[i]) / (double)(max - min);
                result[i] = (x, y);
            }
            return result;
        }
    }
}
