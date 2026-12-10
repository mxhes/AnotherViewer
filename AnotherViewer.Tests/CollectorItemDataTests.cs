using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class CollectorItemDataTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"tsmv_coll_{Guid.NewGuid():N}");

        public CollectorItemDataTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SQLiteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch { }
        }

        [Fact]
        public void FromCsv_GivesRowsTheirVendorPrice_AndTheVendorRuleFiresOnThem()
        {
            var names = Path.Combine(_dir, "names.csv");
            var meta = Path.Combine(_dir, "meta.csv");
            File.WriteAllText(names, "id,name\n1,Grey Rag\n");
            File.WriteAllText(meta, "id,quality,class,subclass,sellprice\n1,0,15,0,5000\n");

            var datasets = new List<Dataset>
            {
                new("T", "Realm-A", 100, new[] { "minBuyout", "numAuctions" }, new List<DatasetRow> { new("1", new long[] { 3000, 10 }) })
            };
            var rows = ItemTableBuilder.FromCsv(names, meta).BuildItemTable(datasets);
            Assert.Equal(5000, Assert.Single(rows).VendorSellPrice);

            using var store = new HistoryStore(Path.Combine(_dir, "h.db"));
            store.SaveVendorRule(new VendorRule(true, 1000));
            var alert = Assert.Single(new RuleRunner(store).Run(datasets, rows));
            Assert.Equal(AlertKind.Vendor, alert.Kind);
        }

        [Fact]
        public void FromCsv_WithoutAMetaFile_StillBuilds_WithoutVendorPrices()
        {
            var datasets = new List<Dataset>
            {
                new("T", "Realm-A", 100, new[] { "minBuyout" }, new List<DatasetRow> { new("1", new long[] { 3000 }) })
            };
            var rows = ItemTableBuilder.FromCsv("", "").BuildItemTable(datasets);
            Assert.Null(Assert.Single(rows).VendorSellPrice);
        }
    }
}
