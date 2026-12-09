using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using AnotherViewer.Core;

namespace AnotherViewer.App.Converters
{
    /// <summary>Maps an item quality (int?) to a text brush; unknown or common quality keeps the default colour.</summary>
    public class QualityBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var hex = ItemQuality.ColorHex(value as int?);
            // Common quality (and unknown): the theme's own text colour, so it stays readable on dark
            if (hex == null)
                return Application.Current?.TryFindResource("TextBrush") ?? DependencyProperty.UnsetValue;
            var color = (Color)ColorConverter.ConvertFromString(hex);
            if (ThemeManager.IsDark)
                color = Color.FromRgb(Mix(color.R), Mix(color.G), Mix(color.B));   // lift the dark quality colours off a dark background
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static byte Mix(byte c) => (byte)(c + (255 - c) * 0.35);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
