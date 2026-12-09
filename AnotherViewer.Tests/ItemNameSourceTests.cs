using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Xunit;
using AnotherViewer.Core;

namespace AnotherViewer.Tests
{
    public class ItemNameSourceTests
    {
        private const uint ItemSparseHash = 0x919BE54E;

        private static byte[] Entry(uint tableHash, int recordId, byte status, byte[] data)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("XFTH"));
            w.Write(93u); w.Write(-1); w.Write(0u); w.Write(tableHash);
            w.Write(recordId); w.Write((uint)data.Length);
            w.Write(status); w.Write(new byte[3]);
            w.Write(data);
            return ms.ToArray();
        }

        private static byte[] Strings(params string[] s)
        {
            var list = new List<byte>();
            foreach (var x in s) { list.AddRange(Encoding.UTF8.GetBytes(x)); list.Add(0); }
            list.AddRange(new byte[16]); // trailing numeric fields
            return list.ToArray();
        }

        private static string WriteCache(params byte[][] entries)
        {
            var path = Path.GetTempFileName();
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("XFTH")); w.Write(9u); w.Write(71309u); w.Write(new byte[32]);
            foreach (var e in entries) w.Write(e);
            File.WriteAllBytes(path, ms.ToArray());
            return path;
        }

        [Fact]
        public void ClientCache_ReadsFifthString_AndSkipsOtherTablesAndInvalidRecords()
        {
            var path = WriteCache(
                Entry(ItemSparseHash, 15510, 1, Strings("", "", "", "", "Grunt's Belt")),
                Entry(ItemSparseHash, 25, 1, Strings("Use: heals", "", "", "", "Worn Shortsword")),
                Entry(0x46c66698, 9005, 1, Strings("", "", "", "", "Pounce")),      // not ItemSparse
                Entry(ItemSparseHash, 99, 2, Strings("", "", "", "", "Removed Item")) // not valid
            );
            try
            {
                var p = new WowClientCacheNameProvider(path);
                Assert.Equal(2, p.Count);
                Assert.True(p.TryGetName("15510", out var n)); Assert.Equal("Grunt's Belt", n);
                Assert.True(p.TryGetName("25", out n)); Assert.Equal("Worn Shortsword", n);
                Assert.False(p.TryGetName("9005", out _));
                Assert.False(p.TryGetName("99", out _));
            }
            finally { File.Delete(path); }
        }

        // The real ItemSparse record: five strings, then a 302-byte fixed part with the sell price (u32) at 180 and the quality at 300
        private static byte[] WithFixedPart(int quality, uint sellPrice, int length = 302, params string[] strings)
        {
            var list = new List<byte>();
            foreach (var x in strings) { list.AddRange(Encoding.UTF8.GetBytes(x)); list.Add(0); }
            var tail = new byte[length];
            if (length >= 302) { BitConverter.GetBytes(sellPrice).CopyTo(tail, 180); tail[300] = (byte)quality; }
            list.AddRange(tail);
            return list.ToArray();
        }

        [Fact]
        public void ClientCache_ReadsQualityAndSellPrice_ForItemsTheWagoTablesLack()
        {
            var path = WriteCache(Entry(ItemSparseHash, 647, 1, WithFixedPart(4, 12345, 302, "", "", "", "", "Destiny")));
            try
            {
                var p = new WowClientCacheNameProvider(path);
                Assert.True(p.TryGetMeta("647", out var meta));
                Assert.Equal(4, meta.Quality);
                Assert.Equal(12345, meta.SellPrice);
                Assert.True(meta.ClassId < 0);   // the cache does not know the item class
                Assert.True(p.TryGetMeta("i:647::i1", out _));
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void ClientCache_AnUnexpectedRecordLayout_GivesNoMeta_ButStillTheName()
        {
            var path = WriteCache(
                Entry(ItemSparseHash, 1, 1, WithFixedPart(4, 5, 100, "", "", "", "", "Other Layout")),
                Entry(ItemSparseHash, 2, 1, WithFixedPart(99, 5, 302, "", "", "", "", "Odd Quality")));
            try
            {
                var p = new WowClientCacheNameProvider(path);
                Assert.True(p.TryGetName("1", out var n)); Assert.Equal("Other Layout", n);
                Assert.False(p.TryGetMeta("1", out _));
                Assert.False(p.TryGetMeta("2", out _));
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void CompositeMeta_PrefersTheEarlierProvider_AndFallsThrough()
        {
            var cache = WriteCache(
                Entry(ItemSparseHash, 1, 1, WithFixedPart(3, 10, 302, "", "", "", "", "A")),
                Entry(ItemSparseHash, 2, 1, WithFixedPart(4, 20, 302, "", "", "", "", "B")));
            var csv = Path.GetTempFileName();
            File.WriteAllText(csv, "id,quality,class,subclass,sellprice\n1,1,2,7,99\n");
            try
            {
                var p = new CompositeItemMetaProvider(new IItemMetaProvider?[] { new CsvItemMetaProvider(csv), null, new WowClientCacheNameProvider(cache) });
                Assert.True(p.TryGetMeta("1", out var m)); Assert.Equal(1, m.Quality);
                Assert.True(p.TryGetMeta("2", out m)); Assert.Equal(4, m.Quality);
                Assert.False(p.TryGetMeta("3", out _));
            }
            finally { File.Delete(cache); File.Delete(csv); }
        }

        [Fact]
        public void ClientCache_TruncatedOrMissingFile_DoesNotThrow()
        {
            var path = WriteCache(Entry(ItemSparseHash, 1, 1, Strings("", "", "", "", "Ok")));
            File.WriteAllBytes(path, File.ReadAllBytes(path)[..^10]);
            try
            {
                var p = new WowClientCacheNameProvider(path);
                Assert.False(p.TryGetName("1", out _));
                Assert.False(new WowClientCacheNameProvider(@"C:\nope\DBCache.bin").TryGetName("1", out _));
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void ClientCache_VariantKeyUsesBaseItemId()
        {
            var path = WriteCache(Entry(ItemSparseHash, 285282, 1, Strings("", "", "", "", "Variant Base")));
            try
            {
                var p = new WowClientCacheNameProvider(path);
                Assert.True(p.TryGetName("i:285282::i1", out var n));
                Assert.Equal("Variant Base", n);
                Assert.False(p.TryGetName("p:1234", out _));
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void Csv_ReadsWagoStyleHeaders_AndQuotedCommas()
        {
            var path = Path.GetTempFileName();
            File.WriteAllText(path,
                "ID,AllowableRace,Description_lang,Display3_lang,Display2_lang,Display1_lang,Display_lang\n" +
                "15510,-1,,,,,Grunt's Belt\n" +
                "17,0,\"x, y\",,,,\"Sword of Truth, Mk \"\"II\"\"\"\n");
            try
            {
                var p = new CsvItemNameProvider(path);
                Assert.True(p.TryGetName("15510", out var n)); Assert.Equal("Grunt's Belt", n);
                Assert.True(p.TryGetName("17", out n)); Assert.Equal("Sword of Truth, Mk \"II\"", n);
                Assert.True(p.TryGetName("i:17::i1", out n)); Assert.Equal("Sword of Truth, Mk \"II\"", n);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void Composite_PrefersEarlierProvider_AndFallsThrough()
        {
            var cache = WriteCache(Entry(ItemSparseHash, 1, 1, Strings("", "", "", "", "From Cache")));
            var csv = Path.GetTempFileName();
            File.WriteAllText(csv, "id,name\n1,From Csv\n2,Only In Csv\n");
            try
            {
                var p = new CompositeItemNameProvider(new IItemNameProvider?[]
                    { new WowClientCacheNameProvider(cache), null, new CsvItemNameProvider(csv) });
                Assert.True(p.TryGetName("1", out var n)); Assert.Equal("From Cache", n);
                Assert.True(p.TryGetName("2", out n)); Assert.Equal("Only In Csv", n);
                Assert.False(p.TryGetName("3", out n)); Assert.Empty(n);
            }
            finally { File.Delete(cache); File.Delete(csv); }
        }

        [Fact]
        public void FindCacheFile_WalksUpFromAppDataToFlavourFolder()
        {
            var root = Path.Combine(Path.GetTempPath(), "tsmv_" + Guid.NewGuid().ToString("N"));
            var appHelper = Path.Combine(root, "_forever_", "Interface", "AddOns", "TradeSkillMaster_AppHelper");
            var adb = Path.Combine(root, "_forever_", "Cache", "ADB", "enUS");
            Directory.CreateDirectory(appHelper); Directory.CreateDirectory(adb);
            File.WriteAllText(Path.Combine(appHelper, "AppData.lua"), "");
            File.WriteAllText(Path.Combine(adb, "DBCache.bin"), "x");
            try
            {
                Assert.Equal(Path.Combine(adb, "DBCache.bin"),
                    WowClientCacheNameProvider.FindCacheFile(Path.Combine(appHelper, "AppData.lua")));
                Assert.Null(WowClientCacheNameProvider.FindCacheFile(null));
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void RealClientCache_ResolvesNames_WhenPresent()
        {
            var appData = PathLocator.FindAppDataFile();
            if (appData == null) return; // no WoW install here
            var cache = WowClientCacheNameProvider.FindCacheFile(appData);
            Assert.NotNull(cache);

            var p = new WowClientCacheNameProvider(cache);
            Assert.True(p.Count > 1000);
            Assert.True(p.TryGetName("15510", out var n));
            Assert.Equal("Grunt's Belt", n);
        }
    }
}
