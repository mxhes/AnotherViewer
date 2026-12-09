using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TsmViewer.Core
{
    /// <summary>
    /// Item name provider that loads names from a CSV file. Accepts a simple "id,name" file or a
    /// wago.tools-style table export (columns such as "ID" and "Display_lang"); quoted fields are supported.
    /// </summary>
    public class CsvItemNameProvider : IItemNameProvider
    {
        private static readonly string[] IdHeaders = { "id", "itemid", "item_id" };
        private static readonly string[] NameHeaders = { "name", "display_lang", "name_lang", "display", "itemname" };

        private readonly Dictionary<int, string> _byId = new();
        private readonly Dictionary<string, string> _byKey = new(StringComparer.Ordinal);

        public int Count => _byId.Count + _byKey.Count;

        public CsvItemNameProvider(string? csvFilePath)
        {
            if (string.IsNullOrEmpty(csvFilePath) || !File.Exists(csvFilePath))
                return;

            try
            {
                using var fs = new FileStream(csvFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(fs, Encoding.UTF8, true);

                int idCol = 0, nameCol = 1;
                bool first = true;
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    var fields = SplitCsvLine(line);
                    if (first)
                    {
                        first = false;
                        var i = IndexOfHeader(fields, IdHeaders);
                        var n = IndexOfHeader(fields, NameHeaders);
                        if (i >= 0 && n >= 0) { idCol = i; nameCol = n; }
                        continue; // header row
                    }

                    if (fields.Count <= Math.Max(idCol, nameCol))
                        continue;

                    var id = fields[idCol].Trim();
                    var name = fields[nameCol].Trim();
                    if (id.Length == 0 || name.Length == 0)
                        continue;

                    if (int.TryParse(id, out var numeric))
                        _byId[numeric] = name;
                    else
                        _byKey[id] = name;
                }
            }
            catch
            {
                // If we can't read the CSV, continue with whatever was loaded
            }
        }

        private static int IndexOfHeader(List<string> header, string[] wanted)
        {
            for (int i = 0; i < header.Count; i++)
            {
                var h = header[i].Trim().Trim('﻿');
                foreach (var w in wanted)
                    if (h.Equals(w, StringComparison.OrdinalIgnoreCase))
                        return i;
            }
            return -1;
        }

        /// <summary>Splits one CSV line, honouring double-quoted fields and "" escapes.</summary>
        internal static List<string> SplitCsvLine(string line)
        {
            var result = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else sb.Append(c);
                }
                else if (c == '"') inQuotes = true;
                else if (c == ',') { result.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            result.Add(sb.ToString());
            return result;
        }

        public bool TryGetName(string itemKey, out string name)
        {
            if (_byKey.TryGetValue(itemKey, out var byKey))
            {
                name = byKey;
                return true;
            }

            // Variant keys like "i:285282::i1" fall back to the base item's name
            if (ItemKeys.TryGetItemId(itemKey, out int id) && _byId.TryGetValue(id, out var byId))
            {
                name = byId;
                return true;
            }

            name = string.Empty;
            return false;
        }
    }
}
