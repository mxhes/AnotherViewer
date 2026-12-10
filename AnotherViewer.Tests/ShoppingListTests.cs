using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Ledger;
using AnotherViewer.Core.Models;
using Xunit;

namespace AnotherViewer.Tests
{
    public class ShoppingListTests
    {
        private const int Cloth = 11, Bolt = 10, Product = 20, Leaf = 13;

        private static ItemRow Row(int id, long? buy)
        {
            var row = new ItemRow(id.ToString(), new Dictionary<string, long?> { ["minBuyout"] = buy, ["marketValue"] = buy }) { Scope = "Realm-A" };
            return row;
        }

        private static Recipe Rec(int spell, int product, int count, params (int Item, int Count)[] mats) =>
            new(spell, "R" + spell, 197, "Tailoring", product, count, mats.Select(m => new RecipeMaterial(m.Item, m.Count)).ToList());

        // product (spell 100) = 2 Bolt; Bolt (spell 1) = 2 Cloth, Bolt buys for 165 but crafts for 100
        private static (List<Recipe> Recipes, CraftPlanner Planner) Setup(params ItemRow[] extra)
        {
            var recipes = new List<Recipe> { Rec(100, Product, 1, (Bolt, 2)), Rec(1, Bolt, 1, (Cloth, 2)) };
            var rows = new List<ItemRow> { Row(Bolt, 165), Row(Cloth, 50), Row(Product, 10000) };
            rows.AddRange(extra);
            return (recipes, new CraftPlanner(recipes, CraftingEngine.RowsById(rows), MaterialPriceBasis.MinBuyout, true, null));
        }

        private static ShoppingPlan Build(IEnumerable<ShoppingEntry> entries, List<Recipe> recipes, CraftPlanner planner, Dictionary<int, int>? owned = null) =>
            ShoppingList.Build(entries, recipes, planner, owned ?? new Dictionary<int, int>(), id => "Item " + id);

        [Fact]
        public void Build_CraftsIntermediatesFirst_AndBuysTheRest()
        {
            var (recipes, planner) = Setup();
            var plan = Build(new[] { new ShoppingEntry(100, 10) }, recipes, planner);

            var step = Assert.Single(plan.CraftFirst);
            Assert.Equal(1, step.Recipe.SpellId);
            Assert.Equal(20, step.Crafts);
            var buy = Assert.Single(plan.Buy);
            Assert.Equal(Cloth, buy.ItemId);
            Assert.Equal(40, buy.Needed);
            Assert.Equal(40, buy.ToBuy);
            Assert.Equal(50, buy.UnitPrice);
            Assert.Equal(2000, buy.LineCost);
            Assert.Equal(2000, plan.Total);
            Assert.False(plan.Incomplete);
        }

        [Fact]
        public void Build_UsesOwnedIntermediatesBeforeCrafting()
        {
            var (recipes, planner) = Setup();
            var plan = Build(new[] { new ShoppingEntry(100, 10) }, recipes, planner, new() { [Bolt] = 5 });

            Assert.Equal(15, plan.CraftFirst.Single().Crafts);
            Assert.Equal(30, plan.Buy.Single().ToBuy);
        }

        [Fact]
        public void Build_OwnedMoreThanNeeded_BuysZero()
        {
            var (recipes, planner) = Setup();
            var plan = Build(new[] { new ShoppingEntry(100, 1) }, recipes, planner, new() { [Cloth] = 99 });

            var line = plan.Buy.Single();   // 2 bolts = 4 cloth, 99 owned
            Assert.Equal(4, line.Needed);
            Assert.Equal(99, line.Owned);
            Assert.Equal(0, line.ToBuy);
            Assert.Equal(0, line.LineCost);
            Assert.Equal(0, plan.Total);
        }

        [Fact]
        public void Build_EnoughIntermediatesOwned_CraftsNothing()
        {
            var (recipes, planner) = Setup();
            var plan = Build(new[] { new ShoppingEntry(100, 1) }, recipes, planner, new() { [Bolt] = 50 });
            Assert.Empty(plan.CraftFirst);
            Assert.Empty(plan.Buy);
        }

        [Fact]
        public void Build_RoundsCraftsUpForMultiProductRecipes()
        {
            var recipes = new List<Recipe> { Rec(100, Product, 1, (Bolt, 3)), Rec(1, Bolt, 4, (Cloth, 2)) };
            var rows = new[] { Row(Bolt, 500), Row(Cloth, 10), Row(Product, 10000) };
            var planner = new CraftPlanner(recipes, CraftingEngine.RowsById(rows), MaterialPriceBasis.MinBuyout, true, null);

            var plan = Build(new[] { new ShoppingEntry(100, 3) }, recipes, planner);   // 9 bolts -> 3 crafts of 4

            Assert.Equal(3, plan.CraftFirst.Single().Crafts);
            Assert.Equal(6, plan.Buy.Single().Needed);
        }

        [Fact]
        public void Build_UnpricedMaterial_MarksIncomplete_TotalNull()
        {
            var recipes = new List<Recipe> { Rec(100, Product, 1, (Cloth, 2), (Leaf, 1)) };
            var rows = new[] { Row(Cloth, 50), Row(Product, 10000) };
            var planner = new CraftPlanner(recipes, CraftingEngine.RowsById(rows), MaterialPriceBasis.MinBuyout, true, null);

            var plan = Build(new[] { new ShoppingEntry(100, 2) }, recipes, planner);

            Assert.True(plan.Incomplete);
            Assert.Null(plan.Total);
            Assert.Null(plan.Buy.Single(b => b.ItemId == Leaf).LineCost);
            Assert.Equal(200, plan.Buy.Single(b => b.ItemId == Cloth).LineCost);
        }

        [Fact]
        public void Build_UnknownSpell_IsSkipped()
        {
            var (recipes, planner) = Setup();
            var plan = Build(new[] { new ShoppingEntry(999, 3) }, recipes, planner);
            Assert.Empty(plan.Buy);
            Assert.Equal(0, plan.Total);
        }

        private static TsmSavedData Data() => TsmSavedVariables.Parse(
            "TradeSkillMasterDB = {\n"
            + "[\"s@Main - Horde - Normal@internalData@bagQuantity\"] = {\n[\"i:11\"] = 3,\n},\n"
            + "[\"s@Main - Horde - Normal@internalData@bankQuantity\"] = {\n[\"i:11\"] = 4,\n[\"i:10\"] = 1,\n},\n"
            + "[\"s@Main - Horde - Normal@internalData@mailQuantity\"] = {\n[\"i:11\"] = 5,\n},\n"
            + "[\"s@Main - Horde - Normal@internalData@auctionQuantity\"] = {\n[\"i:11\"] = 100,\n},\n"
            + "[\"s@Elf - Alliance - Normal@internalData@bagQuantity\"] = {\n[\"i:11\"] = 1000,\n},\n"
            + "[\"f@Horde - Normal@internalData@crafts\"] = {\n[\"c:1\"] = {\n[\"players\"] = {\n[\"Main\"] = true,\n},\n},\n},\n"
            + "}\n");

        [Fact]
        public void Owned_SumsBagsBankMail_OfTheScopeOnly()
        {
            var owned = ShoppingList.Owned(Data(), "Normal-Horde");
            Assert.Equal(12, owned[11]);
            Assert.Equal(1, owned[10]);
            Assert.Empty(ShoppingList.Owned(null, "Normal-Horde"));
        }

        [Fact]
        public void KnownSpellIds_ComesFromTheScopesFactionAndRealm()
        {
            Assert.Equal(new[] { 1 }, ShoppingList.KnownSpellIds(Data(), "Normal-Horde").ToArray());
            Assert.Empty(ShoppingList.KnownSpellIds(Data(), "Normal-Alliance"));
            Assert.Empty(ShoppingList.KnownSpellIds(null, "Normal-Horde"));
        }
    }
}
