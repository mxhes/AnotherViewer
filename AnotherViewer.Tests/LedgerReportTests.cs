using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Ledger;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class LedgerReportTests
    {
        private static readonly HashSet<string> Own = new() { "Main", "Bank" };
        private static readonly HashSet<string> Faction = new() { "Main", "Bank" };
        private static readonly LedgerFilter NoFilter = new(null, LedgerSourceFilter.All, null, "");
        private static string NameOf(string key) => "Item " + key;

        private static LedgerRecord Sale(string item, int qty, long price, string source = "Auction", string other = "Stranger", string player = "Main", long time = 1000) =>
            new(LedgerKind.Sale, "Normal", item, 1, qty, price, other, player, time, source);
        private static LedgerRecord Buy(string item, int qty, long price, string source = "Auction", string other = "Stranger", string player = "Main", long time = 1000) =>
            new(LedgerKind.Buy, "Normal", item, 1, qty, price, other, player, time, source);
        private static LedgerRecord Expired(string item, int qty, string player = "Main", long time = 1000, LedgerKind kind = LedgerKind.Expired) =>
            new(kind, "Normal", item, 1, qty, 0, "", player, time, "");
        private static LedgerRecord Money(LedgerKind kind, string type, long amount, string other = "", string player = "Main", long time = 1000) =>
            new(kind, "Normal", "", 0, 0, amount, other, player, time, type);

        private static (IReadOnlyList<LedgerItemRow> Rows, LedgerTotals Totals) Build(IReadOnlyList<LedgerRecord> records, LedgerFilter? filter = null,
            IReadOnlyDictionary<int, long>? craft = null) =>
            LedgerReport.Build(records, Own, Faction, filter ?? NoFilter, NameOf, craft);

        [Fact]
        public void Build_SumsSalesAndBuys_PerBaseItem()
        {
            var (rows, totals) = Build(new[]
            {
                Sale("i:5", 2, 100), Sale("i:5::1", 3, 200, time: 2000), Buy("i:5", 4, 50),
            });
            var row = Assert.Single(rows);
            Assert.Equal("5", row.ItemKey);
            Assert.Equal("Item 5", row.Name);
            Assert.Equal(5, row.Sold);
            Assert.Equal(2 * 100 + 3 * 200, row.Revenue);
            Assert.Equal(4, row.Bought);
            Assert.Equal(200, row.Spend);
            Assert.Equal(600, row.NetCash);
            Assert.Equal(160, row.AvgSell);
            Assert.Equal(50, row.AvgBuy);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(2000), row.LastSale);
            Assert.Equal("Auction", row.Sources);
            Assert.Equal(800, totals.Revenue);
            Assert.Equal(200, totals.Spend);
            Assert.Equal(600, totals.NetCash);
        }

        [Fact]
        public void Build_BlankAveragesWhenNothingSoldOrBought()
        {
            var row = Assert.Single(Build(new[] { Buy("i:5", 1, 50) }).Rows);
            Assert.Null(row.AvgSell);
            Assert.Null(row.LastSale);
            Assert.Equal(50, row.AvgBuy);
        }

        [Fact]
        public void Build_ExcludesTradesWithOwnCharacters()
        {
            var (rows, totals) = Build(new[]
            {
                Sale("i:5", 1, 100), Sale("i:5", 10, 999, other: "Bank"), Buy("i:5", 10, 999, other: "Main", player: "Bank"),
                Money(LedgerKind.Income, "Money Transfer", 5000, other: "Bank"),
                Money(LedgerKind.Income, "Money Transfer", 700, other: "Friend"),
                Money(LedgerKind.Income, "Quest Reward", 50),
                Money(LedgerKind.Expense, "Repair Bill", 300),
                Money(LedgerKind.Expense, "Postage", 20),
            });
            var row = Assert.Single(rows);
            Assert.Equal(1, row.Sold);
            Assert.Equal(0, row.Bought);
            Assert.Equal(100, totals.Revenue);
            Assert.Equal(750, totals.OtherIncome);
            Assert.Equal(20, totals.OtherExpense);
            Assert.Equal(300, totals.RepairBills);
        }

        [Fact]
        public void Build_SellThrough_UsesAuctionSalesOnly()
        {
            var row = Assert.Single(Build(new[]
            {
                Sale("i:5", 3, 100), Sale("i:5", 1, 10, source: "Vendor"),
                Expired("i:5", 1), Expired("i:5", 0, kind: LedgerKind.Cancelled),
            }).Rows);
            Assert.Equal(75.0, row.SellThroughPercent);
            Assert.Equal("Auction, Vendor", row.Sources);
        }

        [Fact]
        public void Build_SellThrough_BlankWithoutAuctionActivity()
        {
            var row = Assert.Single(Build(new[] { Sale("i:5", 1, 10, source: "Vendor") }).Rows);
            Assert.Null(row.SellThroughPercent);
        }

        [Fact]
        public void Build_FiltersByPeriodSourceCharacterAndSearch()
        {
            var records = new[]
            {
                Sale("i:1", 1, 100, time: 100),
                Sale("i:2", 1, 100, time: 5000),
                Sale("i:3", 1, 100, source: "Vendor", time: 5000),
                Sale("i:4", 1, 100, player: "Bank", time: 5000),
            };
            Assert.Equal(4, Build(records).Rows.Count);

            var recent = Build(records, NoFilter with { From = DateTimeOffset.FromUnixTimeSeconds(1000) });
            Assert.DoesNotContain(recent.Rows, r => r.ItemKey == "1");
            Assert.Equal(3, recent.Rows.Count);

            Assert.Equal(new[] { "3" }, Build(records, NoFilter with { Source = LedgerSourceFilter.Vendor }).Rows.Select(r => r.ItemKey).ToArray());
            Assert.Equal(3, Build(records, NoFilter with { Source = LedgerSourceFilter.Auction }).Rows.Count);
            Assert.Equal(new[] { "4" }, Build(records, NoFilter with { Character = "Bank" }).Rows.Select(r => r.ItemKey).ToArray());
            Assert.Equal(new[] { "2" }, Build(records, NoFilter with { Search = "item 2" }).Rows.Select(r => r.ItemKey).ToArray());
            Assert.Equal(new[] { "3" }, Build(records, NoFilter with { Search = "3" }).Rows.Select(r => r.ItemKey).ToArray());
        }

        [Fact]
        public void Build_UnknownPlayersAreKept_ButOtherFactionCharactersAreNot()
        {
            var own = new HashSet<string> { "Main", "Bank", "Elsewhere" };
            var faction = new HashSet<string> { "Main", "Bank" };
            var (rows, _) = LedgerReport.Build(new[]
            {
                Sale("i:1", 1, 100, player: "Main"),
                Sale("i:2", 1, 100, player: "Elsewhere"),
                Sale("i:3", 1, 100, player: "Unknown"),
            }, own, faction, NoFilter, NameOf, null);
            Assert.Equal(new[] { "1", "3" }, rows.Select(r => r.ItemKey).OrderBy(k => k).ToArray());
        }

        [Fact]
        public void Build_ItemsThatDoNotMapToAnItemAreNotShown()
        {
            Assert.Empty(Build(new[] { Sale("p:77", 1, 100) }).Rows);
        }

        [Fact]
        public void Build_SortsByNetCashDescending()
        {
            var rows = Build(new[] { Sale("i:1", 1, 10), Sale("i:2", 1, 500), Sale("i:3", 1, 50) }).Rows;
            Assert.Equal(new[] { "2", "3", "1" }, rows.Select(r => r.ItemKey).ToArray());
        }

        [Fact]
        public void Build_EstCraftProfit_BlankWithoutACompleteRecipe()
        {
            var records = new[] { Sale("i:5", 4, 300), Sale("i:6", 4, 300) };
            var rows = Build(records, craft: new Dictionary<int, long> { [5] = 100 }).Rows;
            Assert.Equal(4 * (300 - 100), rows.Single(r => r.ItemKey == "5").EstCraftProfit);
            Assert.Null(rows.Single(r => r.ItemKey == "6").EstCraftProfit);
            Assert.Null(Build(records).Rows[0].EstCraftProfit);
        }

        [Fact]
        public void Build_EstCraftProfit_BlankWhenNothingWasSold()
        {
            var row = Assert.Single(Build(new[] { Buy("i:5", 1, 10) }, craft: new Dictionary<int, long> { [5] = 100 }).Rows);
            Assert.Null(row.EstCraftProfit);
        }

        // ---- CheapestCraftCost ----

        private sealed class Names : IItemNameProvider
        {
            public bool TryGetName(string itemKey, out string name) { name = "Item " + itemKey; return true; }
        }

        private static ItemRow Row(string key, long? minBuyout = null, long? marketValue = null)
        {
            var row = new ItemRow(key, new Dictionary<string, long?>
            {
                ["minBuyout"] = minBuyout, ["marketValue"] = marketValue, ["regionSoldPerDay"] = 50000, ["numAuctions"] = 20
            }) { Scope = "Normal-Horde" };
            row.SetItemNameProvider(new Names());
            return row;
        }

        private static Recipe R(int spell, int product, int count, params (int Item, int Count)[] mats) =>
            new(spell, "Craft", 164, "Blacksmithing", product, count, mats.Select(m => new RecipeMaterial(m.Item, m.Count)).ToList());

        [Fact]
        public void CheapestCraftCost_PicksTheCheapestCompleteRecipe()
        {
            var items = new[] { Row("10", minBuyout: 100), Row("11", minBuyout: 30), Row("20", marketValue: 5000), Row("30", marketValue: 5000) };
            var recipes = new[]
            {
                R(1, 20, 1, (10, 2)),         // 200
                R(2, 20, 2, (11, 4)),         // 120 for 2 => 60 each
                R(3, 20, 1, (99, 1)),         // incomplete (no price for 99)
                R(4, 30, 1, (99, 1)),         // product only has an incomplete recipe
            };
            var cost = LedgerReport.CheapestCraftCost(recipes, items);
            Assert.Equal(60, cost[20]);
            Assert.False(cost.ContainsKey(30));
        }
    }
}
