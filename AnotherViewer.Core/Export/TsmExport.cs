using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnotherViewer.Core.Export
{
    /// <summary>An item to export; <see cref="MaxPriceCopper"/> is the most worth paying, or null for no limit.</summary>
    public sealed record TsmExportItem(string ItemKey, long? MaxPriceCopper);

    /// <summary>
    /// Builds the strings TradeSkillMaster imports. Formats as implemented by TSM v4.15.12:
    /// group import: LibTSMTypes/Source/ImportExport/GroupImport.lua; shopping search:
    /// LibTSMApp/Source/Shopping/Internal/FilterSearch.lua and LibTSMService/Source/Item/ItemFilter.lua.
    /// </summary>
    public static class TsmExport
    {
        private const string GroupRoot = "AnotherViewer";

        /// <summary>"i:&lt;id&gt;" for an item key (variants map to the base item), or null when TSM cannot import it (pets, junk).</summary>
        public static string? TsmItemString(string? itemKey) =>
            ItemKeys.TryGetItemId(itemKey, out int id) && id > 0 ? "i:" + id : null;

        /// <summary>A price as TSM reads it: whole copper as g/s/c, zero units left out, at least "1c".</summary>
        public static string MoneyText(long copper)
        {
            if (copper <= 0) return "1c";

            long gold = copper / 10000;
            long silver = (copper % 10000) / 100;
            long coins = copper % 100;

            var result = new StringBuilder();
            if (gold > 0) result.Append(gold).Append('g');
            if (silver > 0) result.Append(silver).Append('s');
            if (coins > 0) result.Append(coins).Append('c');
            return result.ToString();
        }

        /// <summary>Keeps letters, digits, spaces, '-', '(' and ')'; anything else becomes a space (TSM rejects backticks and commas in names).</summary>
        public static string CleanGroupName(string? name)
        {
            if (string.IsNullOrEmpty(name))
                return "Export";

            var cleaned = new StringBuilder(name.Length);
            foreach (char c in name)
                cleaned.Append(char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '(' || c == ')' ? c : ' ');

            var result = cleaned.ToString().Trim();
            while (result.Contains("  ", StringComparison.Ordinal))
                result = result.Replace("  ", " ", StringComparison.Ordinal);

            return result.Length == 0 ? "Export" : result;
        }

        /// <summary>A group import string: the items go into the group "AnotherViewer`&lt;name&gt;".</summary>
        public static string GroupString(string groupName, IEnumerable<string> itemKeys)
        {
            var sb = new StringBuilder("group:" + GroupRoot + "`" + CleanGroupName(groupName));
            foreach (var item in DistinctItems(itemKeys.Select(k => (key: k, price: (long?)null))))
                sb.Append(',').Append(item.text);
            return sb.ToString();
        }

        /// <summary>A shopping search string: "i:&lt;id&gt;/&lt;max price&gt;" per item joined with ';' (no "/" part when there is no max price).</summary>
        public static string ShoppingString(IEnumerable<TsmExportItem> items) =>
            string.Join(";", DistinctItems(items.Select(i => (key: i.ItemKey, price: i.MaxPriceCopper)))
                .Select(i => i.price.HasValue ? i.text + "/" + MoneyText(i.price.Value) : i.text));

        /// <summary>How many distinct items of the keys TSM can import.</summary>
        public static int CountExportable(IEnumerable<string> itemKeys) =>
            DistinctItems(itemKeys.Select(k => (key: k, price: (long?)null))).Count();

        // Exportable items in the given order; the first occurrence of each item wins
        private static IEnumerable<(string text, long? price)> DistinctItems(IEnumerable<(string key, long? price)> items)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (key, price) in items)
            {
                var text = TsmItemString(key);
                if (text != null && seen.Add(text))
                    yield return (text, price);
            }
        }
    }
}
