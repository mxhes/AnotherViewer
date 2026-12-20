using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AnotherViewer.Core;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Farming;
using AnotherViewer.Core.Models;

namespace AnotherViewer.App.Converters
{
    /// <summary>
    /// Builds the hover tooltip of an item row (an <see cref="ItemRow"/>, an analysed item or a farming row) from what the viewer knows:
    /// name, quality, item level, class, vendor price and TSM's prices. Other values give no tooltip.
    /// </summary>
    public class ItemTooltipConverter : IValueConverter
    {
        private static readonly QualityBrushConverter QualityBrush = new();

        public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            ItemRow? item = value switch
            {
                ItemRow r => r,
                ItemAnalysis a => a.Item,
                FarmRow f => f.Item,
                _ => null,
            };
            if (item == null)
                return null;

            var info = ItemTooltipInfo.From(item);
            var panel = new StackPanel { MinWidth = 180 };

            var name = new TextBlock { Text = info.Name, FontWeight = FontWeights.SemiBold };
            name.SetValue(TextBlock.ForegroundProperty, QualityBrush.Convert((object?)info.Quality ?? DBNull.Value, typeof(object), null!, culture));
            panel.Children.Add(name);

            if (info.QualityName != null && info.Quality != 1)
                panel.Children.Add(Muted(info.QualityName));
            if (info.ItemLevel is int level)
                panel.Children.Add(Line($"Item level {level}"));
            if (info.ClassName != null)
                panel.Children.Add(Line(info.ClassName));
            if (info.VendorSellPrice is long vendor)
                panel.Children.Add(PriceLine("Sells to a vendor for", vendor));
            if (info.MinBuyout is long buyout)
                panel.Children.Add(PriceLine("Min buyout", buyout));
            if (info.MarketValue is long market)
                panel.Children.Add(PriceLine("Market value", market));
            if (info.RegionMarketValue is long region)
                panel.Children.Add(PriceLine("Region market value", region));
            if (info.ItemId is int id)
                panel.Children.Add(Muted($"Item ID {id}"));

            return panel;
        }

        private static TextBlock Line(string text) => new() { Text = text };

        private static TextBlock Muted(string text)
        {
            var block = new TextBlock { Text = text };
            block.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            return block;
        }

        private static TextBlock PriceLine(string label, long copper)
        {
            var block = new TextBlock();
            block.Inlines.Add(new System.Windows.Documents.Run(label + " "));
            var price = new PriceText { Amount = copper };
            block.Inlines.Add(new System.Windows.Documents.InlineUIContainer(price) { BaselineAlignment = BaselineAlignment.Center });
            return block;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
