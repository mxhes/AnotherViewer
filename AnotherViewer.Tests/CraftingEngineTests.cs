using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class CraftingEngineTests
    {
        private sealed class Names : IItemNameProvider
        {
            public bool TryGetName(string itemKey, out string name) { name = "Item " + itemKey; return true; }
        }

        private static ItemRow Row(string key, long? minBuyout = null, long? marketValue = null, long? regionValue = null,
            long? sold = 50000, long? auctions = 20)
        {
            var row = new ItemRow(key, new Dictionary<string, long?>
            {
                ["minBuyout"] = minBuyout, ["marketValue"] = marketValue, ["regionMarketValue"] = regionValue,
                ["regionSoldPerDay"] = sold, ["numAuctions"] = auctions
            }) { Scope = "Realm-A" };
            row.SetItemNameProvider(new Names());
            return row;
        }

        // spell 100: 1 x item 2840 from 2 x 2770 and 1 x 2771
        private static Recipe R(int product = 2840, int count = 1, params (int Item, int Count)[] mats) =>
            new(100, "Smelt", 164, "Blacksmithing", product, count,
                (mats.Length == 0 ? new (int Item, int Count)[] { (2770, 2), (2771, 1) } : mats).Select(m => new RecipeMaterial(m.Item, m.Count)).ToList());

        private static CraftingRun Run(Recipe recipe, IEnumerable<ItemRow> rows, MaterialPriceBasis basis = MaterialPriceBasis.MinBuyout) =>
            CraftingEngine.Compute(new[] { recipe }, rows.ToList(), "Realm-A", basis, null, DateTimeOffset.UnixEpoch);

        private static ItemRow[] Standard() => new[]
        {
            Row("2770", minBuyout: 1000, marketValue: 1200),
            Row("2771", minBuyout: 500, marketValue: 700),
            Row("2840", marketValue: 10000, minBuyout: 9000)
        };

        [Fact]
        public void Compute_CostValueProfitAndMargin()
        {
            var r = Run(R(), Standard()).Results.Single();

            Assert.Equal(2500, r.Cost);                 // 2 x 1000 + 1 x 500
            Assert.Equal(10000, r.ProductValue);
            Assert.Equal(9500, r.Revenue);              // 10000 less the 5% cut
            Assert.Equal(7000, r.Profit);
            Assert.Equal(280.0, r.MarginPercent!.Value, 6);
            Assert.False(r.Incomplete);
            Assert.Equal("Item 2840", r.ProductName);
        }

        [Fact]
        public void Compute_ProductCountMultipliesRevenue()
        {
            var rows = new[] { Row("2770", minBuyout: 100), Row("2771", minBuyout: 100), Row("2840", marketValue: 1000) };
            var r = Run(R(count: 5), rows).Results.Single();

            Assert.Equal(4750, r.Revenue);              // 5 x 1000 x 0.95
            Assert.Equal(4750 - 300, r.Profit);
        }

        [Fact]
        public void Compute_AppliesTheFivePercentCut_RoundedToWholeCopper()
        {
            var rows = new[] { Row("2770", minBuyout: 1), Row("2771", minBuyout: 1), Row("2840", marketValue: 1001) };
            var r = Run(R(count: 3), rows).Results.Single();

            Assert.Equal((long)Math.Round(3 * 1001 * (1 - AnalysisEngine.AuctionHouseCut)), r.Revenue);   // 2852.85 -> 2853
            Assert.Equal(2853, r.Revenue);
        }

        [Fact]
        public void Compute_MaterialWithoutPrice_IsIncomplete_AndHasNoProfit()
        {
            var rows = new[] { Row("2770", minBuyout: 1000), Row("2771", minBuyout: null, marketValue: 700), Row("2840", marketValue: 10000) };
            var r = Run(R(), rows).Results.Single();

            Assert.True(r.Incomplete);
            Assert.Null(r.Cost);
            Assert.Null(r.Profit);
            Assert.Null(r.MarginPercent);
            Assert.Null(r.ProfitPerDay);
            Assert.Null(r.Materials.Single(m => m.ItemId == 2771).UnitPrice);
            Assert.Equal(1000, r.Materials.Single(m => m.ItemId == 2770).UnitPrice);
        }

        [Fact]
        public void Compute_MaterialWithZeroPrice_IsIncomplete()
        {
            var rows = new[] { Row("2770", minBuyout: 0), Row("2771", minBuyout: 500), Row("2840", marketValue: 10000) };
            Assert.True(Run(R(), rows).Results.Single().Incomplete);
        }

        [Fact]
        public void Compute_MaterialRowMissing_IsIncomplete_AndNamedByItemId()
        {
            var rows = new[] { Row("2771", minBuyout: 500), Row("2840", marketValue: 10000) };
            var r = Run(R(), rows).Results.Single();

            Assert.True(r.Incomplete);
            Assert.Equal("Item 2770", r.Materials[0].Name);
        }

        [Fact]
        public void Compute_UsesMarketValueBasisWhenAsked()
        {
            var r = Run(R(), Standard(), MaterialPriceBasis.MarketValue).Results.Single();
            Assert.Equal(2 * 1200 + 700, r.Cost);
        }

        [Fact]
        public void Compute_ProductFallsBackToRegionValue()
        {
            var rows = new[] { Row("2770", minBuyout: 1000), Row("2771", minBuyout: 500), Row("2840", marketValue: null, regionValue: 8000) };
            var r = Run(R(), rows).Results.Single();
            Assert.Equal(8000, r.ProductValue);
        }

        [Fact]
        public void Compute_ProductWithoutValue_IsLeftOutAndCounted()
        {
            var rows = new[] { Row("2770", minBuyout: 1000), Row("2771", minBuyout: 500), Row("2840", marketValue: 0, regionValue: 0) };
            var run = Run(R(), rows);

            Assert.Empty(run.Results);
            Assert.Equal(1, run.WithoutProductValue);
        }

        [Fact]
        public void Compute_ProductRowMissing_IsLeftOutAndCounted()
        {
            var run = Run(R(), Standard().Where(x => x.ItemKey != "2840"));
            Assert.Empty(run.Results);
            Assert.Equal(1, run.WithoutProductValue);
        }

        [Fact]
        public void Compute_VariantKeyRows_AreNotMatched()
        {
            var rows = new[] { Row("2770", minBuyout: 1000), Row("2771", minBuyout: 500), Row("i:2840::i1", marketValue: 10000) };
            Assert.Empty(Run(R(), rows).Results);
        }

        [Fact]
        public void Compute_ProfitPerDayUsesRegionSalesPerDay()
        {
            var r = Run(R(), Standard()).Results.Single();
            Assert.Equal(50, r.SoldPerDay!.Value, 6);
            Assert.Equal(7000 * 50.0, r.ProfitPerDay!.Value, 6);
            Assert.Equal(350000, r.ProfitPerDayCopper);
        }

        [Fact]
        public void Compute_Cooldown_CapsProfitPerDayAtOneCraftPerCooldown()
        {
            var recipe = R() with { CooldownSeconds = 4 * 86400 };   // one craft every 4 days, market takes 50/day
            var r = Run(recipe, Standard()).Results.Single();

            Assert.Equal(50, r.SoldPerDay!.Value, 6);                // the market figure is left alone
            Assert.Equal(7000 / 4.0, r.ProfitPerDay!.Value, 6);
            Assert.Equal("Cooldown 4d", r.CooldownText);
            Assert.Contains("Cooldown 4d", r.NoteText);
        }

        [Fact]
        public void Compute_Cooldown_ScalesWithProductCount()
        {
            var rows = new[] { Row("2770", minBuyout: 100), Row("2771", minBuyout: 100), Row("2840", marketValue: 1000) };
            var recipe = R(count: 5) with { CooldownSeconds = 86400 };   // 5 items a day at most
            var r = Run(recipe, rows).Results.Single();

            Assert.Equal(r.Profit!.Value / 5.0 * 5, r.ProfitPerDay!.Value, 6);
        }

        [Fact]
        public void Compute_Cooldown_DoesNotRaiseProfitPerDayWhenTheMarketIsSlower()
        {
            var rows = new[] { Row("2770", minBuyout: 1000), Row("2771", minBuyout: 500), Row("2840", marketValue: 10000, sold: 0) };
            var plain = Run(R(), rows).Results.Single();
            var cooled = Run(R() with { CooldownSeconds = 3600 * 12 }, rows).Results.Single();

            Assert.Equal(plain.ProfitPerDay, cooled.ProfitPerDay);
        }

        [Fact]
        public void Compute_ThinProductMarket_IsFlagged_AndIsHidden()
        {
            var rows = new[] { Row("2770", minBuyout: 1000), Row("2771", minBuyout: 500), Row("2840", marketValue: 10000, auctions: 1) };
            var r = Run(R(), rows).Results.Single();

            Assert.True((r.Flags & AnalysisFlags.ThinMarket) != 0);
            Assert.True(r.IsHidden);
            Assert.Contains("ThinMarket", r.FlagsText);
        }

        [Fact]
        public void Compute_HealthyProduct_HasNoFlags()
        {
            var r = Run(R(), Standard()).Results.Single();
            Assert.False(r.IsHidden);
            Assert.Equal(string.Empty, r.FlagsText);
        }

        [Fact]
        public void Compute_MaterialLinesCarryNamesCountsAndTotals()
        {
            var r = Run(R(), Standard()).Results.Single();

            Assert.Equal(2, r.Materials.Count);
            Assert.Equal(new MaterialCost(2770, "Item 2770", 2, 1000, 2000), r.Materials[0]);
            Assert.Equal(new MaterialCost(2771, "Item 2771", 1, 500, 500), r.Materials[1]);
        }

        [Fact]
        public void Compute_SeveralRecipes_KeepTheirOrder()
        {
            var recipes = new[] { R() with { SpellId = 1 }, R() with { SpellId = 2 }, R() with { SpellId = 3 } };
            var run = CraftingEngine.Compute(recipes, Standard(), "Realm-A", MaterialPriceBasis.MinBuyout, null, DateTimeOffset.UnixEpoch);
            Assert.Equal(new[] { 1, 2, 3 }, run.Results.Select(x => x.Recipe.SpellId));
        }

        [Fact]
        public void Compute_BreakdownNumbers_GrossValueAndTheFivePercentCut()
        {
            var rows = new[] { Row("2770", minBuyout: 100), Row("2771", minBuyout: 100), Row("2840", marketValue: 1000) };
            var r = Run(R(count: 5), rows).Results.Single();

            Assert.Equal(5000, r.GrossValue);                 // 5 x 1000
            Assert.Equal(250, r.AuctionCut);                  // 5% of that
            Assert.Equal(r.GrossValue - r.AuctionCut, r.Revenue);
        }

        [Fact]
        public void Compute_NoteText_MentionsUnpricedMaterials_AndFlags()
        {
            var ok = Run(R(), Standard()).Results.Single();
            Assert.Equal(string.Empty, ok.NoteText);

            var rows = new[] { Row("2770", minBuyout: 1000), Row("2840", marketValue: 10000, auctions: 1) };
            var r = Run(R(), rows).Results.Single();
            Assert.StartsWith("Unpriced materials", r.NoteText);
            Assert.Contains("ThinMarket", r.NoteText);
        }

        [Fact]
        public void Compute_CarriesTheQualityOfTheProductAndEachMaterial()
        {
            var rows = Standard();
            rows.Single(r => r.ItemKey == "2840").Meta = new ItemMeta(4, 2, 0, 5);   // epic product
            rows.Single(r => r.ItemKey == "2770").Meta = new ItemMeta(2, 7, 0, 5);   // uncommon material
            var r = Run(R(), rows).Results.Single();

            Assert.Equal(4, r.Quality);
            Assert.Equal(2, r.Materials.Single(m => m.ItemId == 2770).Quality);
            Assert.Null(r.Materials.Single(m => m.ItemId == 2771).Quality);   // no item data: no colour
        }

        [Fact]
        public void Compute_ProfitPerDay_CountsItemsSoldNotCrafts()
        {
            // a craft makes 5 items; the region sells 50 items a day, i.e. 10 crafts' worth
            var rows = Standard();
            var r = Run(R(count: 5), rows).Results.Single();
            Assert.Equal(r.Profit!.Value / 5.0 * 50, r.ProfitPerDay!.Value, 6);
        }

        private sealed class ThreadNames : IItemNameProvider
        {
            public bool TryGetName(string itemKey, out string name) { name = itemKey == "9999" ? "Rune Thread" : "Item " + itemKey; return true; }
        }

        [Fact]
        public void Compute_NamesAMaterialThatHasNoAuctionRow_FromTheNameProvider()
        {
            var rows = Standard();
            rows[0].SetItemNameProvider(new ThreadNames());
            var r = Run(R(mats: new[] { (2770, 2), (9999, 1) }), rows).Results.Single();

            Assert.True(r.Incomplete);
            Assert.Equal("Rune Thread", r.Materials.Single(m => m.ItemId == 9999).Name);
            Assert.Equal("Unpriced", r.Materials.Single(m => m.ItemId == 9999).Note);
            Assert.Equal("", r.Materials.Single(m => m.ItemId == 2770).Note);
        }

        [Fact]
        public void Compute_ProductValuedFromTheRegion_IsNotedAsSuch()
        {
            var rows = new[] { Row("2770", minBuyout: 1000), Row("2771", minBuyout: 500), Row("2840", regionValue: 10000) };
            var r = Run(R(), rows).Results.Single();

            Assert.True(r.ValueFromRegion);
            Assert.Contains("Region price", r.NoteText);
            Assert.False(Run(R(), Standard()).Results.Single().ValueFromRegion);
        }

        [Fact]
        public void Compute_ReusedAnalysis_IsUsedInsteadOfAnalysingAgain()
        {
            var rows = Standard();
            var first = CraftingEngine.Compute(new[] { R() }, rows, "Realm-A", MaterialPriceBasis.MinBuyout, null, DateTimeOffset.UnixEpoch);
            var changed = first.Analysis.ToDictionary(kv => kv.Key, kv => kv.Value with { SoldPerDay = 7 });
            var again = CraftingEngine.Compute(new[] { R() }, rows, "Realm-A", MaterialPriceBasis.MarketValue, null, DateTimeOffset.UnixEpoch, changed);

            Assert.Equal(7, again.Results.Single().SoldPerDay);
        }
    }
}
