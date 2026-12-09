using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using AnotherViewer.Core;
using AnotherViewer.Core.Analysis;

namespace AnotherViewer.App
{
    /// <summary>A small price line: green when the week ends higher than it started, red when lower, muted when level.</summary>
    public class SparklineControl : FrameworkElement
    {
        public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
            nameof(Values), typeof(IReadOnlyList<long>), typeof(SparklineControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SparklineControl)d).UpdateToolTip()));

        public IReadOnlyList<long>? Values
        {
            get => (IReadOnlyList<long>?)GetValue(ValuesProperty);
            set => SetValue(ValuesProperty, value);
        }

        public SparklineControl()
        {
            Width = 90;
            Height = 18;
            SnapsToDevicePixels = false;
            System.Windows.Controls.ToolTipService.SetInitialShowDelay(this, 300);
        }

        private void UpdateToolTip()
        {
            var v = Values;
            ToolTip = v is { Count: >= 2 }
                ? $"Last 7 days: {PriceFormatter.Format(v[0])} to {PriceFormatter.Format(v[^1])} (low {PriceFormatter.Format(v.Min())}, high {PriceFormatter.Format(v.Max())})"
                : null;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var values = Values;
            if (values == null || values.Count < 2 || ActualWidth <= 0)
                return;

            var points = SparklineData.Points(values, ActualWidth, ActualHeight, padding: 2);
            string key = SparklineData.TrendOf(values) switch { SparklineTrend.Up => "UpBrush", SparklineTrend.Down => "DownBrush", _ => "MutedTextBrush" };
            var brush = TryFindResource(key) as Brush ?? Brushes.Gray;

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(new Point(points[0].X, points[0].Y), false, false);
                ctx.PolyLineTo(points.Skip(1).Select(p => new Point(p.X, p.Y)).ToList(), true, true);
            }
            geometry.Freeze();

            var pen = new Pen(brush, 1.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, pen, geometry);
            dc.DrawEllipse(brush, null, new Point(points[^1].X, points[^1].Y), 2, 2);   // marks "now"
        }
    }

    /// <summary>A read-only grid column drawing <see cref="SparklineControl"/> from a list of values.</summary>
    public class SparklineColumn : System.Windows.Controls.DataGridBoundColumn
    {
        public SparklineColumn() { IsReadOnly = true; CanUserSort = false; }

        protected override FrameworkElement GenerateElement(System.Windows.Controls.DataGridCell cell, object dataItem)
        {
            var spark = new SparklineControl { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (Binding != null) spark.SetBinding(SparklineControl.ValuesProperty, Binding);
            return spark;
        }

        protected override FrameworkElement GenerateEditingElement(System.Windows.Controls.DataGridCell cell, object dataItem) =>
            GenerateElement(cell, dataItem);
    }
}
