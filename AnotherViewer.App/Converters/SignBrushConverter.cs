using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AnotherViewer.App.Converters
{
    /// <summary>Green for a positive number, red for a negative one, the default colour for zero or no value.</summary>
    public class SignBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            double? number = value switch { double d => d, float f => f, long l => l, int i => i, decimal m => (double)m, _ => null };
            if (number is null or 0 || double.IsNaN(number.Value))
                return DependencyProperty.UnsetValue;
            return Application.Current?.TryFindResource(number > 0 ? "UpBrush" : "DownBrush") ?? DependencyProperty.UnsetValue;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
