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
    public class VendorAlertTests : IDisposable
    {
        private readonly string _db = Path.Combine(Path.GetTempPath(), $"TsmVendor_{Guid.NewGuid():N}.db");

        public void Dispose()
        {
            SQLiteConnection.ClearAllPools();
            foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" }) try { File.Delete(f); } catch { }
        }

        private static readonly ScanRule ScanOff = new(false, 20, 5);
        private static readonly VendorRule On = new(true, 1000);
        private static readonly IReadOnlySet<string> NoKeys = new HashSet<string>();
        private static readonly string Key = AlertEvaluator.RuleKey(AlertKind.Vendor, "Realm-A", "1");

        private static ItemRow Item(string key, long? buyout, long? vendor, string scope = "Realm-A")
        {
            var row = new ItemRow(key, new Dictionary<string, long?> { ["minBuyout"] = buyout, ["numAuctions"] = 10 }) { Scope = scope };
            if (vendor != null) row.Meta = new ItemMeta(0, 15, 0, vendor.Value);
            return row;
        }

        private static EvaluationResult Eval(ItemRow[] items, IReadOnlySet<string>? active = null, VendorRule? rule = null) =>
            AlertEvaluator.Evaluate(items, Array.Empty<WatchRule>(), ScanOff, active ?? NoKeys, vendor: rule ?? On);

        [Fact]
        public void VendorRule_FiresOnce_ThenRearmsAfterClearing()
        {
            var first = Eval(new[] { Item("1", 3000, 5000) });
            var alert = Assert.Single(first.Alerts);
            Assert.Equal(AlertKind.Vendor, alert.Kind);
            Assert.Equal(3000, alert.Value);
            Assert.Equal($"{Item("1", 3000, 5000).Name}: min buyout {PriceFormatter.Format(3000)} is {PriceFormatter.Format(2000)} below the vendor price ({PriceFormatter.Format(5000)})", alert.Message);
            Assert.Equal(Key, Assert.Single(first.ActiveKeys));

            var second = Eval(new[] { Item("1", 3000, 5000) }, first.ActiveKeys);
            Assert.Empty(second.Alerts);
            Assert.Single(second.ActiveKeys);

            var cleared = Eval(new[] { Item("1", 5000, 5000) }, second.ActiveKeys);   // profit 0
            Assert.Empty(cleared.Alerts);
            Assert.Empty(cleared.ActiveKeys);

            Assert.Single(Eval(new[] { Item("1", 3000, 5000) }, cleared.ActiveKeys).Alerts);
        }

        [Fact]
        public void VendorRule_BelowTheMinimum_DoesNotFire()
        {
            var r = Eval(new[] { Item("1", 4500, 5000) });   // profit 500 < 1000
            Assert.Empty(r.Alerts);
            Assert.Empty(r.ActiveKeys);
        }

        [Fact]
        public void VendorRule_MissingVendorPriceOrNoAuctions_KeepsState()
        {
            var active = new HashSet<string> { Key };
            var noVendor = Eval(new[] { Item("1", 3000, null) }, active);
            Assert.Empty(noVendor.Alerts);
            Assert.Contains(Key, noVendor.ActiveKeys);

            var noAuctions = Eval(new[] { Item("1", 0, 5000) }, active);
            Assert.Empty(noAuctions.Alerts);
            Assert.Contains(Key, noAuctions.ActiveKeys);
        }

        [Fact]
        public void VendorRule_Disabled_DropsItsKeys()
        {
            var active = new HashSet<string> { Key };
            var r = Eval(new[] { Item("1", 3000, 5000) }, active, new VendorRule(false, 1000));
            Assert.Empty(r.Alerts);
            Assert.Empty(r.ActiveKeys);
        }

        [Fact]
        public void Store_SavesAndReadsTheVendorRule()
        {
            using var store = new HistoryStore(_db);
            Assert.Equal(VendorRule.Default, store.GetVendorRule());
            Assert.False(VendorRule.Default.Enabled);
            Assert.Equal(1000, VendorRule.Default.MinProfitCopper);

            store.SaveVendorRule(new VendorRule(true, 25000));
            Assert.Equal(new VendorRule(true, 25000), store.GetVendorRule());
        }
    }
}
