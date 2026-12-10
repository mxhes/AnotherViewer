using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class CraftingViewModelTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "av-craftvm-" + Guid.NewGuid().ToString("N"));
        private readonly SettingsManager _settings = new(null);
        public CraftingViewModelTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        private sealed class Names : IItemNameProvider
        {
            public bool TryGetName(string itemKey, out string name) { name = "Item " + itemKey; return true; }
        }

        private static ItemRow Row(string key, string scope = "Realm-A", long? minBuyout = null, long? marketValue = null,
            long? sold = 50000, long? auctions = 20)
        {
            var row = new ItemRow(key, new Dictionary<string, long?>
            {
                ["minBuyout"] = minBuyout, ["marketValue"] = marketValue, ["regionSoldPerDay"] = sold, ["numAuctions"] = auctions
            }) { Scope = scope };
            row.SetItemNameProvider(new Names());
            return row;
        }

        // recipe 1: product 2840 from 2 x 2770 (Blacksmithing) - profitable; recipe 2: product 2841 from 1 x 2771 (Alchemy) - loss
        // recipe 3: product 2842 from 1 x 9999 (no such row) - incomplete
        private static List<Recipe> Recipes() => new()
        {
            new(1, "Smelt Copper", 164, "Blacksmithing", 2840, 1, new[] { new RecipeMaterial(2770, 2) }),
            new(2, "Mix Potion", 171, "Alchemy", 2841, 1, new[] { new RecipeMaterial(2771, 1) }),
            new(3, "Mystery", 164, "Blacksmithing", 2842, 1, new[] { new RecipeMaterial(9999, 1) }),
        };

        private static List<ItemRow> Items(string scope = "Realm-A", long copperBuyout = 1000) => new()
        {
            Row("2770", scope, minBuyout: copperBuyout),
            Row("2771", scope, minBuyout: 5000),
            Row("2840", scope, marketValue: 10000),
            Row("2841", scope, marketValue: 1000),
            Row("2842", scope, marketValue: 10000),
        };

        private string WriteRecipes(IEnumerable<Recipe> recipes)
        {
            var path = Path.Combine(_dir, "recipes.csv");
            using (var w = new StreamWriter(path)) RecipeCsv.Write(w, recipes);
            _settings.Current.RecipesCsvPath = path;
            return path;
        }

        private CraftingViewModel Vm() => new(_settings, null);

        private async Task<CraftingViewModel> Loaded(IReadOnlyList<ItemRow>? items = null)
        {
            WriteRecipes(Recipes());
            var vm = Vm();
            await vm.UpdateAsync(items ?? Items(), "Realm-A");
            return vm;
        }

        // ---- the recipe file ----

        [Fact]
        public async Task NoRecipeFile_ShowsTheDownloadHint_AndNoRows()
        {
            var vm = Vm();
            await vm.UpdateAsync(Items(), "Realm-A");

            Assert.False(vm.HasRecipes);
            Assert.Empty(vm.Rows);
            Assert.Contains("Download", vm.Status);
        }

        [Fact]
        public async Task AFileThatDoesNotExist_IsTreatedAsNoRecipes()
        {
            _settings.Current.RecipesCsvPath = Path.Combine(_dir, "nope.csv");
            var vm = Vm();
            await vm.UpdateAsync(Items(), "Realm-A");
            Assert.False(vm.HasRecipes);
        }

        [Fact]
        public async Task DamagedRecipeFile_KeepsTheGoodLines()
        {
            var path = WriteRecipes(Recipes());
            File.AppendAllText(path, "garbage line\nx,y,z\n");
            var vm = Vm();
            await vm.UpdateAsync(Items(), "Realm-A");

            Assert.True(vm.HasRecipes);
            Assert.NotEmpty(vm.Rows);
        }

        [Fact]
        public async Task UnreadablePath_IsHandled_NotThrown()
        {
            _settings.Current.RecipesCsvPath = _dir;   // a directory, not a file
            var vm = Vm();
            await vm.UpdateAsync(Items(), "Realm-A");
            Assert.False(vm.HasRecipes);
        }

        // ---- rows and filters ----

        [Fact]
        public async Task Update_ComputesRowsForTheRealm_ProfitableOnesFirst()
        {
            var vm = await Loaded();

            // only profitable + hide incomplete are on by default: the loss and the incomplete recipe are not shown
            Assert.Equal(new[] { 1 }, vm.Rows.Select(r => r.Recipe.SpellId));
            Assert.Equal(7500, vm.Rows[0].Profit);   // 10000 less the 5% cut, minus 2 x 1000
        }

        [Fact]
        public async Task Filter_OnlyProfitable_Off_ShowsTheLoss_SortedByProfitDescending()
        {
            var vm = await Loaded();
            vm.OnlyProfitable = false;

            Assert.Equal(new[] { 1, 2 }, vm.Rows.Select(r => r.Recipe.SpellId));
            Assert.True(vm.Rows[1].Profit < 0);
        }

        [Fact]
        public async Task Filter_HideIncomplete_Off_ShowsIncompleteRecipes_EvenWhenOnlyProfitable()
        {
            var vm = await Loaded();
            vm.HideIncomplete = false;

            Assert.Contains(vm.Rows, r => r.Recipe.SpellId == 3 && r.Incomplete);
            Assert.DoesNotContain(vm.Rows, r => r.Recipe.SpellId == 2);   // the loss is still hidden by Only profitable
        }

        [Fact]
        public async Task Filter_MinSoldPerDay()
        {
            var items = Items();
            items.Single(r => r.ItemKey == "2840").SetValue("regionSoldPerDay", 5000);   // 5 a day
            var vm = await Loaded(items);
            Assert.Empty(vm.Rows);              // the default minimum is 10 a day

            vm.MinSoldPerDay = 5;
            Assert.Single(vm.Rows);
            vm.MinSoldPerDay = 6;
            Assert.Empty(vm.Rows);
        }

        [Fact]
        public async Task Filter_HideFlagged()
        {
            var items = Items();
            items.Single(r => r.ItemKey == "2840").SetValue("numAuctions", 1);   // thin market
            var vm = await Loaded(items);
            Assert.Empty(vm.Rows);

            vm.HideFlagged = false;
            Assert.Single(vm.Rows);
        }

        [Fact]
        public async Task Filter_Profession()
        {
            var vm = await Loaded();
            vm.OnlyProfitable = false;
            vm.HideIncomplete = false;
            Assert.Equal(3, vm.Rows.Count);

            vm.SelectedProfession = vm.ProfessionChoices.Single(c => c.Id == 171);
            Assert.Equal(new[] { 2 }, vm.Rows.Select(r => r.Recipe.SpellId));
            Assert.Contains(vm.ProfessionChoices, c => c.Id == null);   // "all"
        }

        [Fact]
        public async Task Search_MatchesRecipeProductAndMaterialNames_AndItemIds()
        {
            var vm = await Loaded();
            vm.OnlyProfitable = false;
            vm.HideIncomplete = false;

            void Check(string text, params int[] spells)
            {
                vm.SearchText = text;
                vm.ApplyFilter();
                Assert.Equal(spells.OrderBy(x => x), vm.Rows.Select(r => r.Recipe.SpellId).OrderBy(x => x));
            }

            Check("smelt", 1);              // recipe name
            Check("ITEM 2841", 2);          // product name, any case
            Check("item 2771", 2);          // material name
            Check("2770", 1);               // an item id: material
            Check("2842", 3);               // an item id: product
            Check("", 1, 2, 3);
            Check("nothing like this");
        }

        [Fact]
        public async Task PriceBasis_ChangeRecomputes()
        {
            var items = Items();
            foreach (var r in items.Where(r => r.ItemKey == "2770")) r.SetValue("marketValue", 4000);
            var vm = await Loaded(items);
            long before = vm.Rows.Single().Cost!.Value;

            vm.PriceBasis = MaterialPriceBasis.MarketValue;
            await vm.Idle;

            Assert.Equal(2000, before);
            Assert.Equal(8000, vm.Rows.Single().Cost);
        }

        // ---- sorting ----

        [Fact]
        public async Task SortBy_ProfitDescendingFirst_MissingLast_AndToggles()
        {
            var vm = await Loaded();
            vm.OnlyProfitable = false;
            vm.HideIncomplete = false;
            Assert.Equal("Profit", vm.SortPath);
            Assert.True(vm.SortDescending);
            Assert.Equal(new[] { 1, 2, 3 }, vm.Rows.Select(r => r.Recipe.SpellId));   // incomplete (no profit) last

            Assert.True(vm.SortBy("Profit"));
            Assert.False(vm.SortDescending);
            Assert.Equal(new[] { 2, 1, 3 }, vm.Rows.Select(r => r.Recipe.SpellId));   // still last

            Assert.True(vm.SortBy("Name"));
            Assert.Equal("Name", vm.SortPath);
            Assert.False(vm.SortDescending);   // names start ascending
        }

        [Fact]
        public async Task SortBy_UnknownPath_ReturnsFalse()
        {
            var vm = await Loaded();
            Assert.False(vm.SortBy("Nope"));
            Assert.Equal("Profit", vm.SortPath);
        }

        // ---- status, selection, races ----

        [Fact]
        public async Task Status_CountsRecipesPricedIncompleteAndLeftOut()
        {
            var items = Items().Where(r => r.ItemKey != "2841").ToList();   // recipe 2's product has no row
            var vm = await Loaded(items);

            Assert.Contains("3 recipes", vm.Status);
            Assert.Contains("1 fully priced", vm.Status);
            Assert.Contains("1 with unpriced materials", vm.Status);
            Assert.Contains("1 left out", vm.Status);
        }

        [Fact]
        public async Task SelectedRecipe_IsClearedWhenItIsFilteredOut()
        {
            var vm = await Loaded();
            vm.SelectedRecipe = vm.Rows.Single();
            vm.MinSoldPerDay = 100000;   // nothing sells that much

            Assert.Null(vm.SelectedRecipe);
        }

        [Fact]
        public async Task SelectedRecipe_FollowsTheSameRecipeAcrossARecompute()
        {
            var vm = await Loaded();
            vm.SelectedRecipe = vm.Rows.Single();

            await vm.UpdateAsync(Items(copperBuyout: 1500), "Realm-A");

            Assert.Equal(1, vm.SelectedRecipe!.Recipe.SpellId);
            Assert.Equal(3000, vm.SelectedRecipe.Cost);   // the new instance, not the old one
        }

        [Fact]
        public async Task NewerUpdate_SupersedesAnOlderOne()
        {
            WriteRecipes(Recipes());
            var vm = Vm();
            var first = vm.UpdateAsync(Items("Realm-A", 1000), "Realm-A");
            var second = vm.UpdateAsync(Items("Realm-B", 2000), "Realm-B");
            await Task.WhenAll(first, second);

            Assert.Equal(4000, vm.Rows.Single().Cost);   // the Realm-B numbers, never the older ones
        }

        [Fact]
        public async Task Selection_SurvivesARecalculation_EvenWhenTheGridClearsItOnReplace()
        {
            var vm = await Loaded();
            // a bound grid writes null back to SelectedRecipe as soon as its item list is replaced
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CraftingViewModel.Rows)) vm.SelectedRecipe = null; };
            vm.SelectedRecipe = vm.Rows.Single(r => r.Recipe.SpellId == 1);

            await vm.UpdateAsync(Items(copperBuyout: 900), "Realm-A");

            Assert.Equal(1, vm.SelectedRecipe?.Recipe.SpellId);
        }

        [Fact]
        public async Task ChangingThePriceBasis_RightAfterAnUpdate_StillLoadsTheRecipes()
        {
            WriteRecipes(Recipes());
            var vm = Vm();
            var first = vm.UpdateAsync(Items(), "Realm-A");
            vm.PriceBasis = MaterialPriceBasis.MarketValue;   // supersedes the first run before it finished
            await vm.Idle;
            await first;

            Assert.True(vm.HasRecipes);
        }

        [Fact]
        public async Task AFailedRecalculation_DoesNotLeaveTheOldRealmsRowsOnScreen()
        {
            var vm = await Loaded();
            Assert.NotEmpty(vm.Rows);
            _settings.Current.RecipesCsvPath = _dir;   // a directory: reading it throws nothing we handle...
            await vm.UpdateAsync(new List<ItemRow> { null! }, "Realm-B");   // ...and a null item makes the calculation throw

            Assert.Empty(vm.Rows);
            Assert.Null(vm.SelectedRecipe);
            Assert.StartsWith("Crafting failed", vm.Status);
        }
        private sealed class GatedNames : IItemNameProvider
        {
            public readonly System.Threading.ManualResetEventSlim Gate = new(false);
            public bool TryGetName(string itemKey, out string name) { Gate.Wait(); name = "Item " + itemKey; return true; }
        }

        [Fact]
        public async Task AnOlderRunThatFinishesLast_NeverOverwritesTheNewerOne()
        {
            WriteRecipes(Recipes());
            var vm = Vm();
            var gated = new GatedNames();
            var older = Items("Realm-A", 1000);
            foreach (var row in older) row.SetItemNameProvider(gated);

            var first = vm.UpdateAsync(older, "Realm-A");          // blocks inside the calculation
            await vm.UpdateAsync(Items("Realm-B", 2000), "Realm-B");
            gated.Gate.Set();                                       // now the older run finishes, after the newer one
            await first;

            Assert.Equal(4000, vm.Rows.Single().Cost);
        }

        [Fact]
        public async Task Status_FormatsLargeCountsWithSeparators()
        {
            var many = Enumerable.Range(1, 1234).Select(i => new Recipe(i, "R" + i, 164, "Blacksmithing", 5000 + i, 1, new[] { new RecipeMaterial(2770, 1) })).ToList();
            WriteRecipes(many);
            var vm = Vm();
            await vm.UpdateAsync(Items(), "Realm-A");

            Assert.Contains($"{1234:N0} recipes", vm.Status);
        }


        // ---- crafting depth: toggles, known recipes, shopping list ----

        private sealed class FakeShell : IShellActions
        {
            public List<string> Copied { get; } = new();
            public void CopyText(string text) => Copied.Add(text);
            public void OpenUrl(string url) { }
        }

        private string WriteTsm(string content)
        {
            var path = Path.Combine(_dir, "TradeSkillMaster.lua");
            File.WriteAllText(path, content);
            _settings.Current.TsmSavedVariablesPath = path;
            return path;
        }

        private static string TsmWithKnown(params int[] spells) =>
            "TradeSkillMasterDB = {\n[\"f@Horde - Realm\"] = 1,\n[\"f@Horde - Realm@internalData@crafts\"] = {\n"
            + string.Concat(spells.Select(sp => $"[\"c:{sp}\"] = {{\n[\"players\"] = {{\n[\"Main\"] = true,\n}},\n}},\n"))
            + "},\n[\"s@Main - Horde - Realm@internalData@bagQuantity\"] = {\n[\"i:2770\"] = 2,\n},\n}\n";

        [Fact]
        public async Task Toggles_AreSavedToSettings()
        {
            var vm = Vm();
            Assert.True(vm.CraftIntermediates);
            Assert.False(vm.OnlyKnownRecipes);

            vm.CraftIntermediates = false;
            vm.OnlyKnownRecipes = true;
            await vm.Idle;

            Assert.False(_settings.Current.CraftIntermediates);
            Assert.True(_settings.Current.OnlyKnownRecipes);
            var again = Vm();
            Assert.False(again.CraftIntermediates);
            Assert.True(again.OnlyKnownRecipes);
        }

        [Fact]
        public async Task OnlyKnown_WithoutTsmFile_SaysWhy()
        {
            WriteRecipes(Recipes());
            _settings.Current.OnlyKnownRecipes = true;
            _settings.Current.TsmSavedVariablesPath = Path.Combine(_dir, "missing.lua");
            _settings.Current.TsmAppDataPath = string.Empty;
            var vm = Vm();
            await vm.UpdateAsync(Items(), "Realm-A");

            Assert.Empty(vm.Rows);
            Assert.Equal("Only recipes you know: TradeSkillMaster.lua not found.", vm.Status);
        }

        [Fact]
        public async Task OnlyKnown_ShowsOnlyTheKnownRecipes()
        {
            WriteRecipes(Recipes());
            WriteTsm(TsmWithKnown(1));
            _settings.Current.OnlyKnownRecipes = true;
            var vm = Vm();
            vm.OnlyProfitable = false; vm.HideIncomplete = false;
            await vm.UpdateAsync(Items(), "Realm-Horde");

            Assert.Equal(new[] { 1 }, vm.Rows.Select(r => r.Recipe.SpellId).ToArray());
        }

        [Fact]
        public async Task ShoppingList_IsSavedAndReloaded_DroppingUnknownSpells()
        {
            WriteRecipes(Recipes());
            var vm = Vm();
            await vm.UpdateAsync(Items(), "Realm-A");
            vm.AddToShoppingList(vm.Rows.Single(r => r.Recipe.SpellId == 1), 3);
            vm.AddToShoppingList(vm.Rows.Single(r => r.Recipe.SpellId == 1), 2);
            Assert.Equal(new[] { new ShoppingEntry(1, 5) }, _settings.Current.ShoppingList);

            _settings.Current.ShoppingList.Add(new ShoppingEntry(999, 4));   // a spell that vanished in a re-download
            var reloaded = Vm();
            await reloaded.UpdateAsync(Items(), "Realm-A");

            Assert.Equal(new[] { new ShoppingEntry(1, 5) }, reloaded.ShoppingEntries);
            Assert.Equal(new[] { new ShoppingEntry(1, 5) }, _settings.Current.ShoppingList);
            Assert.Equal(10, reloaded.ShoppingPlan.Buy.Single().ToBuy);   // 2 x 2770 per craft
        }

        [Fact]
        public async Task ShoppingList_SubtractsOwned_AndClears()
        {
            WriteRecipes(Recipes());
            WriteTsm(TsmWithKnown(1));
            var vm = Vm();
            await vm.UpdateAsync(Items("Realm-Horde"), "Realm-Horde");
            vm.AddToShoppingList(vm.Rows.Single(r => r.Recipe.SpellId == 1), 3);

            var line = vm.ShoppingPlan.Buy.Single();
            Assert.Equal(6, line.Needed);
            Assert.Equal(2, line.Owned);
            Assert.Equal(4, line.ToBuy);

            vm.ClearShoppingList();
            Assert.Empty(vm.ShoppingEntries);
            Assert.Empty(_settings.Current.ShoppingList);
        }

        [Fact]
        public async Task CopyShoppingSearch_WritesTheTsmString()
        {
            WriteRecipes(Recipes());
            var shell = new FakeShell();
            var vm = new CraftingViewModel(_settings, null, shell: shell);
            await vm.UpdateAsync(Items(), "Realm-A");
            vm.CopyShoppingSearch();
            Assert.Empty(shell.Copied);   // nothing on the list yet

            vm.AddToShoppingList(vm.Rows.Single(r => r.Recipe.SpellId == 1), 3);
            vm.CopyShoppingSearch();

            Assert.Equal(new[] { "i:2770/10s" }, shell.Copied);
        }

        [Fact]
        public void Settings_ShoppingList_RoundTrips_AndSkipsDamagedEntries()
        {
            var file = Path.Combine(_dir, "settings.json");
            File.WriteAllText(file, "{\"ShoppingList\":[{\"SpellId\":5,\"Crafts\":2},{\"SpellId\":\"x\"},7,{\"SpellId\":6,\"Crafts\":0}],\"CraftIntermediates\":false}");
            var m = new SettingsManager(file);
            m.Load();
            Assert.Equal(new[] { new ShoppingEntry(5, 2) }, m.Current.ShoppingList);
            Assert.False(m.Current.CraftIntermediates);

            m.Save();
            var m2 = new SettingsManager(file);
            m2.Load();
            Assert.Equal(new[] { new ShoppingEntry(5, 2) }, m2.Current.ShoppingList);
        }
    }

    public class MainViewModelCraftingTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "av-craftmain-" + Guid.NewGuid().ToString("N"));
        public MainViewModelCraftingTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        private static ItemRow Row(string key, string scope, long? minBuyout = null, long? marketValue = null) =>
            new(key, new Dictionary<string, long?>
            {
                ["minBuyout"] = minBuyout, ["marketValue"] = marketValue, ["regionSoldPerDay"] = 50000, ["numAuctions"] = 20
            }) { Scope = scope };

        [Fact]
        public async Task MainViewModel_RefreshesCraftingWhenTheRealmChanges()
        {
            var path = Path.Combine(_dir, "recipes.csv");
            using (var w = new StreamWriter(path))
                RecipeCsv.Write(w, new[] { new Recipe(1, "Smelt", 164, "Blacksmithing", 2840, 1, new[] { new RecipeMaterial(2770, 2) }) });
            var settings = new SettingsManager(null);
            settings.Current.RecipesCsvPath = path;

            var items = new List<ItemRow>
            {
                Row("2770", "Realm-A", minBuyout: 1000), Row("2840", "Realm-A", marketValue: 10000),
                Row("2770", "Realm-B", minBuyout: 3000), Row("2840", "Realm-B", marketValue: 10000),
            };
            var loader = new FakeLoader { Handler = _ => Task.FromResult(new LoadResult(new ParseResult(new List<Dataset>(), 0), items)) };
            var file = Path.Combine(_dir, "AppData.lua");
            File.WriteAllText(file, "x");
            var vm = new MainViewModel(loader, new FakeDialogs(), null, null, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5), settings: settings);

            await vm.LoadAsync(file, true);
            vm.SelectedRealm = "Realm-A";
            await vm.Crafting.Idle;
            Assert.Equal(2000, vm.Crafting.Rows.Single().Cost);

            vm.SelectedRealm = "Realm-B";
            await vm.Crafting.Idle;
            Assert.Equal(6000, vm.Crafting.Rows.Single().Cost);
        }
    }
}
