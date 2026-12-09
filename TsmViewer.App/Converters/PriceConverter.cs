using System;
using System.Globalization;
using System.Windows.Data;

namespace TsmViewer.App.Converters
{
    public class PriceConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // Null renders as an empty cell (plan §7.2)
            if (value == null)
                return string.Empty;

            if (value is long price)
            {
                // Convert copper to gold/silver/copper format
                long gold = price / 10000;
                long silver = (price % 10000) / 100;
                long copper = price % 100;

                if (gold > 0)
                    return $"{gold}g {silver}s {copper}c";
                else if (silver > 0)
                    return $"{silver}s {copper}c";
                else
                    return $"{copper}c";
            }

            if (value is int priceInt)
            {
                // Convert copper to gold/silver/copper format
                long gold = priceInt / 10000;
                long silver = (priceInt % 10000) / 100;
                long copper = priceInt % 100;

                if (gold > 0)
                    return $"{gold}g {silver}s {copper}c";
                else if (silver > 0)
                    return $"{silver}s {copper}c";
                else
                    return $"{copper}c";
            }

            return "0c";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}