using System;
using System.Collections.Generic;
using System.Linq;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using TsmViewer.Core;

namespace TsmViewer.App
{
    /// <summary>Turns chart series from the view model into an OxyPlot model (drawing only, no logic).</summary>
    public static class HistoryPlotBuilder
    {
        // Okabe-Ito colour-blind-safe palette (yellow dropped: poor contrast on white)
        private static readonly OxyColor[] SeriesColors =
        {
            OxyColor.FromRgb(0x00, 0x72, 0xB2), OxyColor.FromRgb(0xD5, 0x5E, 0x00), OxyColor.FromRgb(0x00, 0x9E, 0x73),
            OxyColor.FromRgb(0xCC, 0x79, 0xA7), OxyColor.FromRgb(0xE6, 0x9F, 0x00), OxyColor.FromRgb(0x56, 0xB4, 0xE9),
            OxyColor.FromRgb(0x33, 0x33, 0x33), OxyColor.FromRgb(0x99, 0x99, 0x99), OxyColor.FromRgb(0x88, 0x33, 0x66),
            OxyColor.FromRgb(0x44, 0x77, 0x33)
        };

        public static PlotModel? Build(IReadOnlyList<ChartSeries> series, string title, HistoryTimeframe timeframe, bool showBands = false)
        {
            if (series.Count == 0)
                return null;

            var model = new PlotModel { Title = title };
            model.Legends.Add(new Legend { LegendPosition = LegendPosition.TopLeft, LegendPlacement = LegendPlacement.Outside });
            model.Axes.Add(new DateTimeAxis
            {
                Position = AxisPosition.Bottom,
                // null lets OxyPlot pick day or time labels to match the visible range
                StringFormat = timeframe == HistoryTimeframe.Last24Hours ? "HH:mm" : null,
                Title = "Snapshot time"
            });

            bool hasGold = series.Any(s => s.Axis == ChartAxis.Gold);
            bool hasCount = series.Any(s => s.Axis == ChartAxis.Count);
            bool hasIndex = series.Any(s => s.Axis == ChartAxis.Index);

            if (hasGold || hasIndex)
                model.Axes.Add(new LinearAxis
                {
                    Key = "primary",
                    Position = AxisPosition.Left,
                    Title = hasIndex ? "Index (first point = 100)" : "Gold",
                    StringFormat = hasIndex ? "0" : "0.####",
                    MajorGridlineStyle = LineStyle.Solid,
                    MajorGridlineColor = OxyColor.FromAColor(40, OxyColors.Black)
                });
            if (hasCount)
                model.Axes.Add(new LinearAxis
                {
                    // Counts share the left axis only if there is no gold axis to compete with
                    Key = "secondary",
                    Position = hasGold ? AxisPosition.Right : AxisPosition.Left,
                    Title = "Count / raw value",
                    StringFormat = "0"
                });

            for (int i = 0; i < series.Count; i++)
            {
                var s = series[i];
                var color = SeriesColors[i % SeriesColors.Length];
                var line = new LineSeries
                {
                    Title = s.Title + (s.Axis == ChartAxis.Count && hasGold ? " (right axis)" : string.Empty),
                    Color = color,
                    StrokeThickness = 2,
                    LineStyle = s.Field.StartsWith("region", StringComparison.Ordinal) ? LineStyle.Dash : LineStyle.Solid,
                    MarkerType = s.Points.Count <= 40 ? MarkerType.Circle : MarkerType.None,
                    MarkerSize = 3,
                    MarkerFill = color,
                    YAxisKey = s.Axis == ChartAxis.Count ? "secondary" : "primary",
                    TrackerFormatString = "{0}\n{2:MM-dd HH:mm}\n{4:0.####}"
                };
                line.Points.AddRange(s.Points.Select(p => new DataPoint(
                    DateTimeAxis.ToDouble(DateTimeOffset.FromUnixTimeSeconds((long)p.UnixSeconds).LocalDateTime), p.Value)));
                model.Series.Add(line);

                if (showBands && ChartBands.For(s) is { } bands)
                    foreach (var (label, value) in new[] { ("min", bands.Min), ("mean", bands.Mean), ("max", bands.Max) })
                        model.Series.Add(BandLine(s.Title, label, value, bands, color, line.YAxisKey));
            }
            return model;
        }

        // A thin dotted horizontal line over the shown range; not in the legend, named in the hover tracker
        private static LineSeries BandLine(string seriesTitle, string label, double value, ChartBands bands, OxyColor color, string yAxisKey)
        {
            var band = new LineSeries
            {
                Title = $"{seriesTitle} {label}",
                RenderInLegend = false,
                Color = color,
                StrokeThickness = 1,
                LineStyle = LineStyle.Dot,
                YAxisKey = yAxisKey,
                TrackerFormatString = "{0}\n{4:0.####}"
            };
            band.Points.Add(new DataPoint(ToAxis(bands.FromUnixSeconds), value));
            band.Points.Add(new DataPoint(ToAxis(bands.ToUnixSeconds), value));
            return band;
        }

        private static double ToAxis(double unixSeconds) =>
            DateTimeAxis.ToDouble(DateTimeOffset.FromUnixTimeSeconds((long)unixSeconds).LocalDateTime);
    }
}
