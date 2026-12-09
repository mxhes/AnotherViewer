using System.Linq;

namespace AnotherViewer.Core
{
    /// <summary>Min, mean and max of the points a chart series currently shows, and the time span they cover.</summary>
    public sealed record ChartBands(double Min, double Mean, double Max, double FromUnixSeconds, double ToUnixSeconds)
    {
        /// <summary>Null when the series has fewer than two points: a single point has no range to summarise.</summary>
        public static ChartBands? For(ChartSeries series)
        {
            var points = series.Points;
            if (points.Count < 2)
                return null;

            var values = points.Select(p => p.Value).ToList();
            return new ChartBands(values.Min(), values.Average(), values.Max(),
                points.Min(p => p.UnixSeconds), points.Max(p => p.UnixSeconds));
        }
    }
}
