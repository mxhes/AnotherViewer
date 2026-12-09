using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>Writes the item table as CSV: raw values plus a scaled column (gold for prices, TSM tooltip units for rates).</summary>
    public static class ItemsCsv
    {
        private static readonly (string Header, string Field, bool IsPrice)[] Columns =
        {
            ("Min Buyout", "minBuyout", true),
            ("Num Auctions", "numAuctions", false),
            ("Market Value Recent", "marketValueRecent", true),
            ("Market Value", "marketValue", true),
            ("Historical", "historical", true),
            ("Region Market Value", "regionMarketValue", true),
            ("Region Sold/Day", "regionSoldPerDay", false),
            ("Region Sale Rate", "regionSalePercent", false),
        };

        public static int Write(TextWriter writer, IEnumerable<ItemRow> items)
        {
            var header = new List<string> { "Realm", "Item Key", "Name" };
            foreach (var col in Columns)
            {
                header.Add(col.Header);
                if (col.IsPrice) header.Add(col.Header + " (gold)");
                else if (FieldCatalog.Divisor(col.Field) != 1.0) header.Add(col.Header + " (scaled)");
            }
            WriteLine(writer, header);

            int count = 0;
            foreach (var item in items)
            {
                var line = new List<string> { item.Scope, item.ItemKey, item.Name };
                foreach (var col in Columns)
                {
                    var value = item.GetValue(col.Field);
                    line.Add(value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
                    if (col.IsPrice)
                        line.Add(value.HasValue ? (value.Value / 10000.0).ToString("F4", CultureInfo.InvariantCulture) : string.Empty);
                    else if (FieldCatalog.Divisor(col.Field) != 1.0)
                        line.Add(value.HasValue ? (value.Value / FieldCatalog.Divisor(col.Field)).ToString("0.###", CultureInfo.InvariantCulture) : string.Empty);
                }
                WriteLine(writer, line);
                count++;
            }
            return count;
        }

        internal static void WriteLine(TextWriter writer, List<string> fields)
        {
            for (int i = 0; i < fields.Count; i++)
            {
                if (i > 0) writer.Write(',');
                writer.Write(Escape(fields[i]));
            }
            writer.Write("\r\n");
        }

        private static string Escape(string s) =>
            s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
