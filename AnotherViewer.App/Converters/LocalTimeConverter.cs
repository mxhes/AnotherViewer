using System;
using System.Globalization;
using System.Windows.Data;

namespace AnotherViewer.App.Converters
{
    /// <summary>Shows a DateTimeOffset in the user's local time zone.</summary>
    public class LocalTimeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is DateTimeOffset t ? t.LocalDateTime : value;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
