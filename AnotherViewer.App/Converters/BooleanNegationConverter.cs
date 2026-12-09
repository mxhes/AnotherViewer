using System;
using System.Globalization;
using System.Windows.Data;

namespace AnotherViewer.App.Converters
{
    /// <summary>
    /// Converts boolean values to their negated form
    /// </summary>
    public class BooleanNegationConverter : IValueConverter
    {
        /// <summary>
        /// Converts a boolean value to its negated form
        /// </summary>
        /// <param name="value">The boolean value to convert</param>
        /// <param name="targetType">Target type (not used)</param>
        /// <param name="parameter">Converter parameter (not used)</param>
        /// <param name="culture">Culture information (not used)</param>
        /// <returns>Negated boolean value</returns>
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool boolValue)
            {
                return !boolValue;
            }
            return true;
        }

        /// <summary>
        /// Converts back from negated form to original boolean value
        /// </summary>
        /// <param name="value">The negated value</param>
        /// <param name="targetType">Target type (not used)</param>
        /// <param name="parameter">Converter parameter (not used)</param>
        /// <param name="culture">Culture information (not used)</param>
        /// <returns>Original boolean value</returns>
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool boolValue)
            {
                return !boolValue;
            }
            return true;
        }
    }
}