using System.Windows;
using System.Windows.Controls;

namespace AnotherViewer.App
{
    /// <summary>A read-only grid column showing a copper amount with <see cref="PriceText"/>.</summary>
    public class PriceColumn : DataGridBoundColumn
    {
        public PriceColumn() { IsReadOnly = true; }

        protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
        {
            var text = new PriceText { HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(0) };
            if (Binding != null) text.SetBinding(PriceText.AmountProperty, Binding);
            return text;
        }

        protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem) =>
            GenerateElement(cell, dataItem);
    }
}
