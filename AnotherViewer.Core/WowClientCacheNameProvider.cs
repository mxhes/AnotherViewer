using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Reads item names from the WoW client's own cache (Cache\ADB\&lt;locale&gt;\DBCache.bin, read-only).
    /// The cache holds ItemSparse records for items the client has seen, so coverage is partial; it also covers items the
    /// downloaded wago.tools tables lack (the client is sent those separately). Besides the name, each record's fixed part
    /// gives the quality and the vendor sell price (not the item class).
    /// </summary>
    public class WowClientCacheNameProvider : IItemNameProvider, IItemMetaProvider
    {
        private const uint ItemSparseTableHash = 0x919BE54E;
        private const int FileHeaderSize = 44;   // "XFTH", version, build, 32-byte hash
        private const int EntryHeaderSize = 32;  // magic, region, pushId, uniqueId, tableHash, recordId, size, status+pad

        // Layout of a record after its five strings (checked against the wago.tools tables for this client): a fixed part of
        // this many bytes, the sell price as u32 at SellPriceOffset and the quality as a byte at QualityOffset
        private const int FixedPartSize = 302;
        private const int SellPriceOffset = 180;
        private const int QualityOffset = 300;

        private readonly Dictionary<int, string> _names = new();
        private readonly Dictionary<int, ItemMeta> _meta = new();

        public int Count => _names.Count;

        public WowClientCacheNameProvider(string? dbCachePath, ILogger? logger = null)
        {
            if (string.IsNullOrEmpty(dbCachePath) || !File.Exists(dbCachePath))
                return;

            try
            {
                byte[] data;
                using (var fs = new FileStream(dbCachePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    data = new byte[fs.Length];
                    fs.ReadExactly(data);
                }
                Parse(data);
                logger?.LogInformation("Loaded {Count} item names from WoW client cache {Path}", _names.Count, dbCachePath);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Could not read WoW client cache {Path}", dbCachePath);
            }
        }

        /// <summary>
        /// Finds Cache\ADB\&lt;locale&gt;\DBCache.bin for the WoW flavour that contains the given
        /// AppData.lua (…\&lt;flavour&gt;\Interface\AddOns\TradeSkillMaster_AppHelper\AppData.lua).
        /// </summary>
        public static string? FindCacheFile(string? appDataPath)
        {
            if (string.IsNullOrEmpty(appDataPath))
                return null;

            var flavour = WowPaths.FlavourDirectory(appDataPath);
            if (flavour == null)
                return null;

            var adb = Path.Combine(flavour.FullName, "Cache", "ADB");
            if (!Directory.Exists(adb))
                return null;

            string? best = null;
            DateTime bestTime = DateTime.MinValue;
            foreach (var locale in Directory.GetDirectories(adb))
            {
                var candidate = Path.Combine(locale, "DBCache.bin");
                if (!File.Exists(candidate))
                    continue;
                var time = File.GetLastWriteTimeUtc(candidate);
                if (time > bestTime)
                {
                    best = candidate;
                    bestTime = time;
                }
            }
            return best;
        }

        private void Parse(byte[] d)
        {
            if (d.Length < FileHeaderSize || d[0] != 'X' || d[1] != 'F' || d[2] != 'T' || d[3] != 'H')
                return;

            int off = FileHeaderSize;
            while (off + EntryHeaderSize <= d.Length)
            {
                if (d[off] != 'X' || d[off + 1] != 'F' || d[off + 2] != 'T' || d[off + 3] != 'H')
                    break; // lost sync; keep what we have

                uint tableHash = BitConverter.ToUInt32(d, off + 16);
                int recordId = BitConverter.ToInt32(d, off + 20);
                uint size = BitConverter.ToUInt32(d, off + 24);
                byte status = d[off + 28];
                int dataStart = off + EntryHeaderSize;

                if (size > int.MaxValue || dataStart + (long)size > d.Length)
                    break;

                // status 1 = valid record; others are removed/invalid
                if (tableHash == ItemSparseTableHash && status == 1)
                {
                    var name = ReadFifthString(d, dataStart, (int)size, out int fixedStart);
                    if (!string.IsNullOrEmpty(name))
                        _names[recordId] = name;
                    // an unexpected size means another layout: better no quality than a wrong one
                    int end = dataStart + (int)size;
                    if (name != null && end - fixedStart == FixedPartSize && d[fixedStart + QualityOffset] <= 7)
                        _meta[recordId] = new ItemMeta(d[fixedStart + QualityOffset], -1, 0, BitConverter.ToUInt32(d, fixedStart + SellPriceOffset));
                }

                off = dataStart + (int)size;
            }
        }

        /// <summary>
        /// ItemSparse records start with five inline strings: Description, Display3, Display2, Display1,
        /// then Display (the item name).
        /// </summary>
        private static string? ReadFifthString(byte[] d, int start, int size, out int fixedStart)
        {
            fixedStart = 0;
            int pos = start;
            int end = start + size;
            for (int i = 0; i < 5; i++)
            {
                int zero = Array.IndexOf(d, (byte)0, pos, end - pos);
                if (zero < 0)
                    return null;
                if (i == 4)
                {
                    fixedStart = zero + 1;
                    return Encoding.UTF8.GetString(d, pos, zero - pos);
                }
                pos = zero + 1;
            }
            return null;
        }

        public bool TryGetMeta(string itemKey, out ItemMeta meta)
        {
            if (ItemKeys.TryGetItemId(itemKey, out int id) && _meta.TryGetValue(id, out var found))
            {
                meta = found;
                return true;
            }
            meta = null!;
            return false;
        }

        public bool TryGetName(string itemKey, out string name)
        {
            if (ItemKeys.TryGetItemId(itemKey, out int id) && _names.TryGetValue(id, out var found))
            {
                name = found;
                return true;
            }

            name = string.Empty;
            return false;
        }
    }
}
