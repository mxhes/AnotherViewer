using System;
using System.Collections.Generic;
using System.IO;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class ItemMetaTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"tsmv_meta_{Guid.NewGuid():N}.csv");

        public void Dispose() { try { File.Delete(_path); } catch { } }

        private CsvItemMetaProvider Provider(string content)
        {
            File.WriteAllText(_path, content);
            return new CsvItemMetaProvider(_path);
        }

        [Fact]
        public void Provider_ReadsRows()
        {
            var p = Provider("id,quality,class,subclass,sellprice\n100,4,2,7,12345\n200,1,7,0,0\n");
            Assert.Equal(2, p.Count);
            Assert.True(p.TryGetMeta("100", out var m));
            Assert.Equal(new ItemMeta(4, 2, 7, 12345), m);
        }

        [Fact]
        public void Meta_ReadsItemLevel_AndOldFilesStillLoad()
        {
            var p = Provider("id,quality,class,subclass,sellprice,itemlevel\n100,2,4,1,50,23\n101,2,4,1,50,xyz\n");
            Assert.True(p.TryGetMeta("100", out var m));
            Assert.Equal(23, m.ItemLevel);
            Assert.True(p.TryGetMeta("101", out var bad));
            Assert.Equal(0, bad.ItemLevel);

            var old = Provider("id,quality,class,subclass,sellprice\n100,2,4,1,50\n");
            Assert.True(old.TryGetMeta("100", out var o));
            Assert.Equal(0, o.ItemLevel);
            Assert.Equal(new ItemMeta(2, 4, 1, 50), o);
        }

        [Fact]
        public void Provider_MapsVariantKeyToBaseItem()
        {
            var p = Provider("id,quality,class,subclass,sellprice\n100,3,4,1,50\n");
            Assert.True(p.TryGetMeta("i:100::i1", out var m));
            Assert.Equal(3, m.Quality);
            Assert.False(p.TryGetMeta("i:101::i1", out _));
        }

        [Fact]
        public void Provider_MissingFile_IsEmpty()
        {
            var p = new CsvItemMetaProvider(Path.Combine(Path.GetTempPath(), "does_not_exist_" + Guid.NewGuid().ToString("N") + ".csv"));
            Assert.Equal(0, p.Count);
            Assert.False(p.TryGetMeta("1", out _));
            Assert.Equal(0, new CsvItemMetaProvider(null).Count);
        }

        [Fact]
        public void Provider_ShortAndGarbageRows_AreSkipped()
        {
            var p = Provider("id,quality,class,subclass,sellprice\n5,abc,1,1,0\n6,3\n7,2,0,0,9\n");
            Assert.Equal(1, p.Count);
            Assert.False(p.TryGetMeta("5", out _));
            Assert.False(p.TryGetMeta("6", out _));
            Assert.True(p.TryGetMeta("7", out var m));
            Assert.Equal(9, m.SellPrice);
        }

        [Fact]
        public void ItemTableBuilder_FillsMetaOnRows()
        {
            var p = Provider("id,quality,class,subclass,sellprice\n15510,4,2,7,999\n");
            {
                var rows = new ItemTableBuilder(itemMetaProvider: p).BuildItemTable(new List<Dataset>
                {
                    new("AUCTIONDB_NON_COMMODITY_DATA", "Realm-A", 1000, new[] { "itemString", "minBuyout" },
                        new List<DatasetRow> { new("15510", new long[] { 500 }), new("99999", new long[] { 600 }) })
                });
                var known = rows.Find(r => r.ItemKey == "15510")!;
                Assert.Equal(4, known.Quality);
                Assert.Equal(2, known.ClassId);
                Assert.Equal(999, known.VendorSellPrice);
                var unknown = rows.Find(r => r.ItemKey == "99999")!;
                Assert.Null(unknown.Meta);
                Assert.Null(unknown.ClassId);
            }
        }

        [Fact]
        public void ItemQuality_ColorHex_ForKnownQualities_AndNullForUnknown()
        {
            Assert.Equal("#0070DD", ItemQuality.ColorHex(3));
            Assert.Equal("#A335EE", ItemQuality.ColorHex(4));
            Assert.Null(ItemQuality.ColorHex(null));
            Assert.Null(ItemQuality.ColorHex(1));      // common items keep the normal text colour
            Assert.Null(ItemQuality.ColorHex(42));
        }

        [Fact]
        public void ItemClasses_NameOfKnownAndUnknown()
        {
            Assert.Equal("Weapon", ItemClasses.NameOf(2));
            Assert.Equal("Trade Goods", ItemClasses.NameOf(7));
            Assert.Equal("Class 99", ItemClasses.NameOf(99));
            Assert.Contains(ItemClasses.All, c => c.Id == 4 && c.Name == "Armor");
        }
    }
}
