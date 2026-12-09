using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using TsmViewer.Core;

namespace TsmViewer.App.Converters
{
    /// <summary>Maps an item quality (int?) to a text brush; unknown or common quality keeps the default colour.</summary>
    public class QualityBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var hex = ItemQuality.ColorHex(value as int?);
            if (hex == null)
                return DependencyProperty.UnsetValue;
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
