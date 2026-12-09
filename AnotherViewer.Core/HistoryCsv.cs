using System;
using System.Globalization;
using System.IO;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>Writes the stored history of one item as CSV: raw values plus a scaled column (gold for prices, TSM tooltip units for rates).</summary>
    public static class HistoryCsv
    {
        /// <summary>Writes the header plus one line per stored point; returns the number of points written.</summary>
        public static int Write(TextWriter writer, HistoryStore store, ItemRow item)
        {
            writer.Write("item_key,scope,field,download_time_utc,download_time_unix,value,value_scaled\r\n");
            int count = 0;

            foreach (var field in FieldCatalog.Sort(item.Values.Keys))
            {
                // Region fields are stored under the region scope
                var scope = item.FieldScopes.TryGetValue(field, out var s) ? s : item.Scope;
                bool isPrice = FieldCatalog.IsPrice(field);

                foreach (var (time, value) in store.QueryHistory(scope, item.ItemKey, field, 0))
                {
                    var utc = DateTimeOffset.FromUnixTimeSeconds(time).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
                    writer.Write(string.Join(",",
                        Escape(item.ItemKey), Escape(scope), Escape(field), utc,
                        time.ToString(CultureInfo.InvariantCulture),
                        value.ToString(CultureInfo.InvariantCulture),
                        isPrice ? (value / 10000.0).ToString("F4", CultureInfo.InvariantCulture)
                            : FieldCatalog.Divisor(field) != 1.0 ? (value / FieldCatalog.Divisor(field)).ToString("0.###", CultureInfo.InvariantCulture)
                            : string.Empty));
                    writer.Write("\r\n");
                    count++;
                }
            }
            return count;
        }

        private static string Escape(string s) =>
            s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
