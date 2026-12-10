using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Item metadata from a compact "id,quality,class,subclass,sellprice[,itemlevel]" CSV (written by the item-data download).
    /// Unreadable files and malformed rows are skipped; the provider keeps whatever it could read.
    /// </summary>
    public sealed class CsvItemMetaProvider : IItemMetaProvider
    {
        private readonly Dictionary<int, ItemMeta> _byId = new();

        public int Count => _byId.Count;

        public CsvItemMetaProvider(string? csvFilePath)
        {
            if (string.IsNullOrEmpty(csvFilePath) || !File.Exists(csvFilePath))
                return;

            try
            {
                using var fs = new FileStream(csvFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(fs, Encoding.UTF8, true);

                bool first = true;
                foreach (var f in CsvRecordReader.Read(reader))
                {
                    if (first) { first = false; continue; }   // header
                    if (f.Count < 5) continue;
                    if (!int.TryParse(f[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ||
                        !int.TryParse(f[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int quality) ||
                        !int.TryParse(f[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cls) ||
                        !int.TryParse(f[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sub) ||
                        !long.TryParse(f[4].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long price))
                        continue;
                    int ilvl = f.Count > 5 && int.TryParse(f[5].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int l) && l > 0 ? l : 0;
                    _byId[id] = new ItemMeta(quality, cls, sub, price, ilvl);
                }
            }
            catch
            {
                // keep whatever was loaded
            }
        }

        public bool TryGetMeta(string itemKey, out ItemMeta meta)
        {
            if (ItemKeys.TryGetItemId(itemKey, out int id) && _byId.TryGetValue(id, out var found))
            {
                meta = found;
                return true;
            }
            meta = null!;
            return false;
        }
    }
}
