using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class ItemsViewTests
    {
        private readonly MemoryItemsViewStore _store = new();
        private readonly FakeDialogs _dialogs = new();

        private static ItemsView Mine(string name, string search = "", int? cls = null, string? sort = null, bool desc = false, params string[] hidden) =>
            new(name, search, cls, sort, desc, hidden);

        private static ItemRow Item(string key, long minBuyout, int? cls)
        {
            var row = new ItemRow(key, new Dictionary<string, long?> { ["minBuyout"] = minBuyout }) { Scope = "Realm-A" };
            if (cls != null) row.Meta = new ItemMeta(2, cls.Value, 0, 10);
            return row;
        }

        private async Task<MainViewModel> LoadedVm(ItemsViewState? state = null)
        {
            if (state != null) _store.Save(state);
            var loader = new FakeLoader
            {
                Handler = _ => Task.FromResult(new LoadResult(
                    new ParseResult(new List<Dataset>(), 0),
                    new List<ItemRow> { Item("111", 500, 2), Item("222", 100, 4), Item("333", 300, 4) }))
            };
            var vm = new MainViewModel(loader, _dialogs, null, null, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5), itemsViewStore: _store);
            var file = System.IO.Path.GetTempFileName();
            await vm.LoadAsync(file, true);
            return vm;
        }

        [Fact]
        public void Settings_FromAnOldFileWithoutItemsViews_HasNone()
        {
            var settings = JsonSerializer.Deserialize<Settings>("{\"TsmAppDataPath\":\"x\"}")!;
            Assert.Empty(settings.ItemsViews);
            var state = new SettingsItemsViewStore(settings, () => { }).Load();
            Assert.Empty(state.UserViews);
            Assert.Null(state.LastView);
        }

        [Fact]
        public void RoundTrip_ThroughSettingsJson_KeepsViewsAndLastView()
        {
            var settings = new Settings();
            int saved = 0;
            new SettingsItemsViewStore(settings, () => saved++)
                .Save(new ItemsViewState(new[] { Mine("Cheap armor", "plate", 4, "MinBuyout", false, "ItemKey", "Historical") }, "Cheap armor"));
            Assert.Equal(1, saved);

            var reloaded = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
            var state = new SettingsItemsViewStore(reloaded, () => { }).Load();

            Assert.Equal("Cheap armor", state.LastView);
            var view = Assert.Single(state.UserViews);
            Assert.True(Mine("Cheap armor", "plate", 4, "MinBuyout", false, "Historical", "ItemKey").SameSetup(view));
        }

        [Fact]
        public void Load_SkipsBadEntriesAndCleansTheRest()
        {
            const string json = """
            {
              "ToastsEnabled": false,
              "ItemsViews": [
                {"Name":"Good","SearchText":"ore","ClassId":7,"SortPath":"Nope","SortDescending":true,"HiddenColumns":["Historical","Bogus","Historical","Name"]},
                null, "text", {"Name":5},
                {"Name":"default","SearchText":"","ClassId":null,"SortPath":null,"SortDescending":false,"HiddenColumns":[]},
                {"Name":"GOOD","SearchText":"dup","ClassId":null,"SortPath":null,"SortDescending":false,"HiddenColumns":[]}
              ]
            }
            """;
            var settings = JsonSerializer.Deserialize<Settings>(json)!;
            Assert.False(settings.ToastsEnabled);

            var state = new SettingsItemsViewStore(settings, () => { }).Load();

            var good = Assert.Single(state.UserViews);
            Assert.Equal("Good", good.Name);
            Assert.Equal("ore", good.SearchText);
            Assert.Null(good.SortPath);               // unknown column: no sort
            Assert.False(good.SortDescending);
            Assert.Equal(new[] { "Historical" }, good.HiddenColumns);
        }

        [Theory]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("Default", false)]
        [InlineData("default ", false)]
        [InlineData("Ore deals", true)]
        public void ValidateName_RejectsEmptyAndTheBuiltInName(string typed, bool ok)
        {
            Assert.Equal(ok, ItemsViews.ValidateName(typed, out var cleaned, out var error));
            Assert.Equal(ok, error == null);
            Assert.Equal(typed.Trim(), cleaned);
        }

        [Fact]
        public void ValidateName_RejectsTooLongNames() =>
            Assert.False(ItemsViews.ValidateName(new string('x', ItemsViews.MaxNameLength + 1), out _, out _));

        [Fact]
        public async Task SaveAs_StoresSearchClassSortAndColumns_AndSelectsTheNewView()
        {
            var vm = await LoadedVm();
            vm.SelectedClass = vm.ClassChoices.Single(c => c.Id == 4);
            vm.SortBy("MinBuyout");
            vm.ItemColumnChoices.Single(c => c.Id == "Historical").IsVisible = false;
            Assert.True(vm.ItemViews.IsModified);

            _dialogs.PromptAnswer = "  Cheap armor ";
            vm.ItemViews.SaveViewAsCommand.Execute(null);

            Assert.Equal("Cheap armor", vm.ItemViews.SelectedView.Name);
            Assert.False(vm.ItemViews.IsModified);
            var saved = Assert.Single(_store.State.UserViews);
            Assert.Equal(4, saved.ClassId);
            Assert.Equal("MinBuyout", saved.SortPath);
            Assert.Equal(new[] { "Historical" }, saved.HiddenColumns);
            Assert.Equal("Cheap armor", _store.State.LastView);
        }

        [Fact]
        public async Task SaveAs_WithABadNameWarnsAndSavesNothing()
        {
            var vm = await LoadedVm();
            _dialogs.PromptAnswer = "Default";
            vm.ItemViews.SaveViewAsCommand.Execute(null);

            Assert.Single(_dialogs.Warnings);
            Assert.Empty(_store.State.UserViews);
        }

        [Fact]
        public async Task SaveAs_OverAnExistingViewAsksFirst()
        {
            var vm = await LoadedVm(new ItemsViewState(new[] { Mine("Mine", "a") }, null));
            _dialogs.PromptAnswer = "mine";

            _dialogs.ConfirmAnswer = false;
            vm.ItemViews.SaveViewAsCommand.Execute(null);
            Assert.Equal("a", vm.ItemViews.Views.Single(v => v.Name == "Mine").SearchText);

            _dialogs.ConfirmAnswer = true;
            vm.ItemViews.SaveViewAsCommand.Execute(null);
            Assert.Equal("", vm.ItemViews.Views.Single(v => v.Name.Equals("Mine", StringComparison.OrdinalIgnoreCase)).SearchText);   // replaced by the (empty) current setup
            Assert.Single(_store.State.UserViews);
        }

        [Fact]
        public async Task ChoosingAView_AppliesSearchClassSortAndColumns()
        {
            var vm = await LoadedVm(new ItemsViewState(new[] { Mine("Armor", "", 4, "MinBuyout", true, "ItemKey") }, null));
            Assert.Equal(3, vm.FilteredItems.Count);

            vm.ItemViews.SelectedView = vm.ItemViews.Views.Single(v => v.Name == "Armor");

            Assert.Equal(4, vm.SelectedClass!.Id);
            Assert.Equal(new[] { "333", "222" }, vm.FilteredItems.Select(i => i.ItemKey));   // class 4, most expensive first
            Assert.Equal("MinBuyout", vm.SortPath);
            Assert.True(vm.SortDescending);
            Assert.Contains("ItemKey", vm.HiddenItemColumns);
            Assert.False(vm.ItemColumnChoices.Single(c => c.Id == "ItemKey").IsVisible);
            Assert.Equal("Armor", _store.State.LastView);
        }

        [Fact]
        public async Task ChoosingAView_AppliesItsSearchText()
        {
            var vm = await LoadedVm(new ItemsViewState(new[] { Mine("Only 22", "22") }, null));
            vm.ItemViews.SelectedView = vm.ItemViews.Views.Single(v => v.Name == "Only 22");

            vm.ShowView(AppView.Items);
            Assert.Equal("22", vm.SearchText);
            Assert.Equal(new[] { "222" }, vm.FilteredItems.Select(i => i.ItemKey));
        }

        [Fact]
        public async Task TheLastViewUsed_IsAppliedAtStartup_EvenBeforeItsClassIsLoaded()
        {
            var vm = await LoadedVm(new ItemsViewState(new[] { Mine("Armor", "", 4, "MinBuyout") }, "Armor"));

            Assert.Equal("Armor", vm.ItemViews.SelectedView.Name);
            Assert.Equal(4, vm.SelectedClass!.Id);
            Assert.Equal(new[] { "222", "333" }, vm.FilteredItems.Select(i => i.ItemKey));
            Assert.False(vm.ItemViews.IsModified);
        }

        [Fact]
        public async Task ModifiedAndReset_FollowTheTabsSetup()
        {
            var vm = await LoadedVm(new ItemsViewState(new[] { Mine("Armor", "", 4, "MinBuyout") }, "Armor"));
            Assert.False(vm.ItemViews.ResetViewCommand.CanExecute(null));

            vm.SortBy("MarketValue");
            vm.ItemColumnChoices.First().IsVisible = false;
            Assert.True(vm.ItemViews.IsModified);
            Assert.True(vm.ItemViews.ResetViewCommand.CanExecute(null));

            vm.ItemViews.ResetViewCommand.Execute(null);

            Assert.Equal("MinBuyout", vm.SortPath);
            Assert.Empty(vm.HiddenItemColumns);
            Assert.False(vm.ItemViews.IsModified);
            Assert.False(vm.ItemViews.ResetViewCommand.CanExecute(null));
        }

        [Fact]
        public async Task Delete_AsksFirst_AndFallsBackToDefault()
        {
            var vm = await LoadedVm(new ItemsViewState(new[] { Mine("Armor", "", 4) }, "Armor"));
            Assert.True(vm.ItemViews.DeleteViewCommand.CanExecute(null));

            _dialogs.ConfirmAnswer = false;
            vm.ItemViews.DeleteViewCommand.Execute(null);
            Assert.Single(_store.State.UserViews);

            _dialogs.ConfirmAnswer = true;
            vm.ItemViews.DeleteViewCommand.Execute(null);
            Assert.Empty(_store.State.UserViews);
            Assert.Equal(ItemsViews.DefaultName, vm.ItemViews.SelectedView.Name);
            Assert.Null(vm.SelectedClass!.Id);
            Assert.False(vm.ItemViews.DeleteViewCommand.CanExecute(null));   // the Default view stays
        }
    }
}
