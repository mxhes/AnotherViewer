using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AnotherViewer.App.Converters
{
    /// <summary>Collapsed for a null or empty string, Visible otherwise.</summary>
    public class StringToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
