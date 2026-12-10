using System;
using System.Collections.Generic;
using System.Linq;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using AnotherViewer.Core;
using AnotherViewer.Core.Ledger;

namespace AnotherViewer.App
{
    /// <summary>Turns the Ledger's gold series and net-worth points into an OxyPlot model (drawing only, no logic).</summary>
    public static class WealthPlotBuilder
    {
        private static readonly OxyColor GoldColor = OxyColor.FromRgb(0xE6, 0x9F, 0x00);
        private static readonly OxyColor NetWorthColor = OxyColor.FromRgb(0x00, 0x72, 0xB2);

        public static PlotModel? Build(IReadOnlyList<(long Time, long Copper)> gold, IReadOnlyList<NetWorthPoint> netWorth)
        {
            if (gold.Count == 0 && netWorth.Count == 0)
                return null;

            bool dark = ThemeManager.IsDark;
            var text = dark ? OxyColor.FromRgb(0xE6, 0xE8, 0xEE) : OxyColor.FromRgb(0x1D, 0x23, 0x30);
            var grid = dark ? OxyColor.FromAColor(48, OxyColors.White) : OxyColor.FromAColor(40, OxyColors.Black);
            var model = new PlotModel
            {
                Background = OxyColors.Transparent,
                PlotAreaBorderColor = OxyColor.FromAColor(90, text),
                TextColor = text,
                TitleColor = text
            };
            model.Legends.Add(new Legend { LegendPosition = LegendPosition.TopLeft, LegendPlacement = LegendPlacement.Outside, LegendTextColor = text });
            model.Axes.Add(new DateTimeAxis
            {
                Position = AxisPosition.Bottom,
                TextColor = text, TitleColor = text, TicklineColor = text, AxislineColor = text
            });
            model.Axes.Add(new LinearAxis
            {
                Position = AxisPosition.Left,
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineColor = grid,
                LabelFormatter = value => PriceFormatter.Format((long)value),
                TextColor = text, TitleColor = text, TicklineColor = text, AxislineColor = text
            });

            if (gold.Count > 0)
            {
                var line = new PriceStepSeries { Title = "Gold", Color = GoldColor, StrokeThickness = 2 };
                line.Points.AddRange(gold.Select(p => new DataPoint(
                    DateTimeAxis.ToDouble(DateTimeOffset.FromUnixTimeSeconds(p.Time).LocalDateTime), p.Copper)));
                model.Series.Add(line);
            }
            if (netWorth.Count > 0)
            {
                var line = new PriceStepSeries
                {
                    Title = "Net worth (gold + items)", Color = NetWorthColor, StrokeThickness = 2,
                    MarkerType = MarkerType.Circle, MarkerSize = 3, MarkerFill = NetWorthColor
                };
                line.Points.AddRange(netWorth.OrderBy(p => p.Day).Select(p => new DataPoint(
                    DateTimeAxis.ToDouble(p.Day.ToDateTime(TimeOnly.MinValue)), p.Gold + p.ItemsValue)));
                model.Series.Add(line);
            }
            return model;
        }

        /// <summary>A step line whose hover text shows the value as gold, silver and copper.</summary>
        private sealed class PriceStepSeries : StairStepSeries
        {
            public override TrackerHitResult? GetNearestPoint(ScreenPoint point, bool interpolate)
            {
                var hit = base.GetNearestPoint(point, false);
                if (hit != null)
                    hit.Text = $"{Title}\n{DateTime.FromOADate(hit.DataPoint.X):yyyy-MM-dd HH:mm}\n{PriceFormatter.Format((long)hit.DataPoint.Y)}";
                return hit;
            }
        }
    }
}
