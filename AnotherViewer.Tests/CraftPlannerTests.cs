using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class CraftPlannerTests
    {
        private const int Cloth = 11, Bolt = 10, Bandage = 20, Thread = 12;

        private static ItemRow Row(int id, long? buy = null, long? value = null)
        {
            var row = new ItemRow(id.ToString(), new Dictionary<string, long?>
            {
                ["minBuyout"] = buy, ["marketValue"] = value ?? buy, ["regionSoldPerDay"] = 50000, ["numAuctions"] = 20
            }) { Scope = "Realm-A" };
            return row;
        }

        private static Recipe Rec(int spell, int product, int count, int cooldown, params (int Item, int Count)[] mats) =>
            new(spell, "R" + spell, 197, "Tailoring", product, count, mats.Select(m => new RecipeMaterial(m.Item, m.Count)).ToList(), cooldown);

        private static CraftPlanner Planner(IEnumerable<Recipe> recipes, IEnumerable<ItemRow> rows, bool craft = true,
            IReadOnlySet<int>? known = null, MaterialPriceBasis basis = MaterialPriceBasis.MinBuyout) =>
            new(recipes.ToList(), CraftingEngine.RowsById(rows.ToList()), basis, craft, known);

        [Fact]
        public void CostOf_PrefersCraftingWhenCheaper()
        {
            var c = Planner(new[] { Rec(1, Bolt, 1, 0, (Cloth, 2)) }, new[] { Row(Bolt, 165), Row(Cloth, 50) }).CostOf(Bolt);
            Assert.Equal(100, c.Best);
            Assert.True(c.Crafted);
            Assert.Equal(165, c.Buy);
            Assert.Equal(100, c.Craft);
        }

        [Fact]
        public void CostOf_BuysOnATie()
        {
            var c = Planner(new[] { Rec(1, Bolt, 1, 0, (Cloth, 2)) }, new[] { Row(Bolt, 100), Row(Cloth, 50) }).CostOf(Bolt);
            Assert.Equal(100, c.Best);
            Assert.False(c.Crafted);
        }

        [Fact]
        public void CostOf_DividesByProductCount()
        {
            var c = Planner(new[] { Rec(1, Bandage, 4, 0, (Cloth, 2)) }, new[] { Row(Bandage, 500), Row(Cloth, 50) }).CostOf(Bandage);
            Assert.Equal(25, c.Craft);
            Assert.Equal(25, c.Best);
        }

        [Fact]
        public void CostOf_PicksTheCheapestRecipe()
        {
            var recipes = new[] { Rec(1, Bolt, 1, 0, (Cloth, 3)), Rec(2, Bolt, 1, 0, (Cloth, 2)) };
            var c = Planner(recipes, new[] { Row(Bolt, 500), Row(Cloth, 50) }).CostOf(Bolt);
            Assert.Equal(100, c.Best);
            Assert.Equal(2, c.Via!.SpellId);
        }

        [Fact]
        public void CostOf_ResolvesTwoLevelsDeep()
        {
            // Bandage <- Bolt <- 2 Thread <- 1 Cloth each: 1 bolt = 2 thread * (2 cloth * 10)
            var recipes = new[] { Rec(1, Bandage, 1, 0, (Bolt, 1)), Rec(2, Bolt, 1, 0, (Thread, 2)), Rec(3, Thread, 1, 0, (Cloth, 2)) };
            var rows = new[] { Row(Bandage, 1000), Row(Bolt, 1000), Row(Thread, 1000), Row(Cloth, 10) };
            var p = Planner(recipes, rows);
            Assert.Equal(20, p.CostOf(Thread).Best);
            Assert.Equal(40, p.CostOf(Bolt).Best);
            Assert.Equal(40, p.CostOf(Bandage).Best);
        }

        [Fact]
        public void CostOf_LoopIsBought_NoStackOverflow()
        {
            // A is made from B and B from A; buying is cheaper than the (pointless) loop
            var recipes = new[] { Rec(1, Bolt, 1, 0, (Thread, 1)), Rec(2, Thread, 1, 0, (Bolt, 1)) };
            var p = Planner(recipes, new[] { Row(Bolt, 100), Row(Thread, 100) });
            Assert.Equal(100, p.CostOf(Bolt).Best);
            Assert.Equal(100, p.CostOf(Thread).Best);
            Assert.False(p.CostOf(Bolt).Crafted);
            Assert.False(p.CostOf(Thread).Crafted);
        }

        [Fact]
        public void CostOf_NeverCraftsThroughACooldownRecipe()
        {
            var c = Planner(new[] { Rec(1, Bolt, 1, 86400, (Cloth, 1)) }, new[] { Row(Bolt, 500), Row(Cloth, 1) }).CostOf(Bolt);
            Assert.Equal(500, c.Best);
            Assert.Null(c.Craft);
        }

        [Fact]
        public void CostOf_OnlyKnown_IgnoresUnknownRecipes()
        {
            var recipes = new[] { Rec(1, Bolt, 1, 0, (Cloth, 2)) };
            var rows = new[] { Row(Bolt, 165), Row(Cloth, 50) };
            Assert.Equal(165, Planner(recipes, rows, known: new HashSet<int> { 99 }).CostOf(Bolt).Best);
            Assert.Equal(100, Planner(recipes, rows, known: new HashSet<int> { 1 }).CostOf(Bolt).Best);
        }

        [Fact]
        public void CostOf_UnpricedAndUncraftable_IsNull()
        {
            var p = Planner(new[] { Rec(1, Bolt, 1, 0, (Cloth, 2)) }, new[] { Row(Bolt), Row(Cloth) });
            Assert.Null(p.CostOf(Bolt).Best);
            Assert.Null(p.CostOf(12345).Best);
        }

        [Fact]
        public void CostOf_CraftingOff_OnlyBuys()
        {
            var p = Planner(new[] { Rec(1, Bolt, 1, 0, (Cloth, 2)) }, new[] { Row(Bolt, 165), Row(Cloth, 50) }, craft: false);
            Assert.Equal(165, p.CostOf(Bolt).Best);
            Assert.Null(p.CostOf(Bolt).Craft);
        }

        // product 20 from 1 Bolt and 1 Cloth(11)? keep simple: product 20 from 1 Bolt
        private static IEnumerable<Recipe> Top() => new[] { Rec(100, Bandage, 1, 0, (Bolt, 1)), Rec(1, Bolt, 1, 0, (Cloth, 2)) };
        private static ItemRow[] TopRows() => new[] { Row(Bandage, value: 10000), Row(Bolt, 165), Row(Cloth, 50) };

        [Fact]
        public void Compute_WithoutPlanner_IsUnchanged()
        {
            var run = CraftingEngine.Compute(Top().Take(1).ToList(), TopRows(), "Realm-A", MaterialPriceBasis.MinBuyout, null, DateTimeOffset.UnixEpoch);
            var r = run.Results.Single();
            Assert.Equal(165, r.Cost);
            Assert.Equal(new MaterialCost(Bolt, "Item 10", 1, 165, 165), r.Materials[0] with { Name = "Item 10" });
            Assert.Equal(string.Empty, r.Materials[0].SourceText);
        }

        [Fact]
        public void Compute_WithPlanner_UsesTheCheaperCost()
        {
            var recipes = Top().ToList();
            var rows = TopRows();
            var planner = Planner(recipes, rows);
            var run = CraftingEngine.Compute(recipes.Take(1).ToList(), rows, "Realm-A", MaterialPriceBasis.MinBuyout, null, DateTimeOffset.UnixEpoch, null, planner);
            var r = run.Results.Single();
            Assert.Equal(100, r.Cost);
            Assert.Equal(9500 - 100, r.Profit);
            Assert.Equal("craft 1s 0c (buy 1s 65c)", r.Materials[0].SourceText);
            Assert.True(r.Materials[0].Crafted);
        }
    }
}
