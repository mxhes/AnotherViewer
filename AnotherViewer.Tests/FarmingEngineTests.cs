using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Farming;
using AnotherViewer.Core.Models;
using Xunit;

namespace AnotherViewer.Tests
{
    public class FarmingEngineTests
    {
        private static ItemRow Row(string key, int cls, int sub, long? market = 10000, long? buyout = 9000, long? sold = 5000)
        {
            var row = new ItemRow(key, new Dictionary<string, long?>
            {
                ["minBuyout"] = buyout, ["marketValue"] = market, ["regionSoldPerDay"] = sold,
            }) { Scope = "Realm" };
            row.Meta = new ItemMeta(1, cls, sub, 5);
            return row;
        }

        [Fact]
        public void Build_KeepsGatheredAndDroppedMaterials_AndNothingElse()
        {
            var items = new List<ItemRow>
            {
                Row("1", 7, 9),    // herb
                Row("2", 7, 7),    // metal & stone
                Row("3", 7, 6),    // leather
                Row("4", 7, 5),    // cloth
                Row("5", 7, 8),    // meat
                Row("6", 7, 10),   // elemental
                Row("7", 7, 12),   // enchanting: not farmed
                Row("8", 4, 9),    // armour with the same subclass number
                new ItemRow("9", new Dictionary<string, long?> { ["minBuyout"] = 1 }),   // no item data
            };

            var rows = FarmingEngine.Build(items, "Realm", null, DateTimeOffset.UtcNow, new HashSet<int>());

            Assert.Equal(new[] { "1", "2", "3", "4", "5", "6" }, rows.Select(r => r.ItemKey));
            Assert.Equal(new[] { "Herb", "Metal & Stone", "Leather", "Cloth", "Meat", "Elemental" }, rows.Select(r => r.CategoryName));
        }

        [Fact]
        public void Build_ListsFishingCatchesWhateverTheirItemClass()
        {
            var items = new List<ItemRow>
            {
                Row("6291", 7, 8),    // Raw Brilliant Smallfish (Trade Goods)
                Row("6359", 7, 11),   // Firefin Snapper (Trade Goods, other)
                Row("13755", 0, 5),   // Raw Winter Squid (Consumable)
                Row("6355", 15, 0),   // Sturdy Locked Chest (Miscellaneous)
                Row("6645", 15, 4),   // Bloated Mud Snapper (Miscellaneous)
                Row("6300", 7, 8),    // some other cooking material stays "Meat"
                Row("6301", 15, 0),   // some other miscellaneous item is not farmed
            };

            var rows = FarmingEngine.Build(items, "Realm", null, DateTimeOffset.UtcNow, new HashSet<int>());

            Assert.Equal(new[] { "6291", "6359", "13755", "6355", "6645", "6300" }, rows.Select(r => r.ItemKey));
            Assert.Equal(new[] { "Fishing", "Fishing", "Fishing", "Fishing", "Fishing", "Meat" }, rows.Select(r => r.CategoryName));
        }

        [Fact]
        public void Build_LeavesOutItemsThatARecipeMakes()
        {
            var items = new List<ItemRow> { Row("2840", 7, 7), Row("2770", 7, 7) };   // bar and ore

            var rows = FarmingEngine.Build(items, "Realm", null, DateTimeOffset.UtcNow, new HashSet<int> { 2840 });

            Assert.Equal("2770", Assert.Single(rows).ItemKey);
        }

        [Fact]
        public void ValuePerDay_IsMarketValueAfterTheCutTimesSalesPerDay()
        {
            // regionSoldPerDay is stored x1000: 5000 = 5 per day; 10000 copper x 0.95 x 5 = 47500
            var row = FarmingEngine.Build(new[] { Row("1", 7, 9, market: 10000, sold: 5000) }, "Realm", null, DateTimeOffset.UtcNow, new HashSet<int>()).Single();

            Assert.Equal(47500, row.ValuePerDay);
        }

        [Fact]
        public void ValuePerDay_IsUnknownWithoutMarketValueOrSales()
        {
            var noMarket = FarmingEngine.Build(new[] { Row("1", 7, 9, market: null, sold: 5000) }, "Realm", null, DateTimeOffset.UtcNow, new HashSet<int>()).Single();
            var noSales = FarmingEngine.Build(new[] { Row("2", 7, 9, market: 10000, sold: null) }, "Realm", null, DateTimeOffset.UtcNow, new HashSet<int>()).Single();

            Assert.Null(noMarket.ValuePerDay);
            Assert.Null(noSales.ValuePerDay);
        }
    }
}
