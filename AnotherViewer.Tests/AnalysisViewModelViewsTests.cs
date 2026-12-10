using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class AnalysisViewModelViewsTests
    {
        private readonly MemoryAnalysisViewStore _store = new();
        private readonly FakeDialogs _dialogs = new();

        private AnalysisViewModel Vm(AnalysisViewState? state = null)
        {
            if (state != null) _store.Save(state);
            int baseline = _store.SaveCalls;
            var vm = new AnalysisViewModel(null, null, null, _store, _dialogs);
            Assert.Equal(baseline, _store.SaveCalls);   // construction never writes
            return vm;
        }

        private static AnalysisView Mine(string name, int? cls = null, string sort = "SoldPerDay", params string[] hidden) =>
            new(name, 12, 2.5, false, false, cls, sort, true, hidden);

        private static ItemRow Item(string key, int? cls)
        {
            var row = new ItemRow(key, new Dictionary<string, long?>
            {
                ["minBuyout"] = 8000, ["marketValue"] = 100000, ["regionSoldPerDay"] = 50000, ["numAuctions"] = 20
            }) { Scope = "Realm-A" };
            if (cls != null) row.Meta = new ItemMeta(3, cls.Value, 0, 5);
            return row;
        }

        // ---- startup ----

        [Fact]
        public void StartsOnDefault_WhenNothingStored()
        {
            var vm = Vm();
            Assert.Equal("Default", vm.SelectedView.Name);
            Assert.False(vm.IsModified);
            Assert.False(vm.CanDeleteView);
            Assert.Equal(AnalysisViews.BuiltIn.Select(v => v.Name), vm.Views.Take(AnalysisViews.BuiltIn.Count).Select(v => v.Name));
        }

        [Fact]
        public void StartsOnTheStoredLastView_WhenItExists()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Mine") }, "Mine"));
            Assert.Equal("Mine", vm.SelectedView.Name);
            Assert.Equal(12, vm.MinSoldPerDay);
            Assert.Equal("SoldPerDay", vm.SortPath);
            Assert.False(vm.IsModified);
            Assert.True(vm.CanDeleteView);
        }

        [Fact]
        public void StartsOnDefault_WhenTheLastViewIsGone()
        {
            var vm = Vm(new AnalysisViewState(Array.Empty<AnalysisView>(), "Deleted long ago"));
            Assert.Equal("Default", vm.SelectedView.Name);
        }

        [Fact]
        public void StartsOnABuiltInStoredAsLastView()
        {
            var vm = Vm(new AnalysisViewState(Array.Empty<AnalysisView>(), "quick flips"));
            Assert.Equal("Quick flips", vm.SelectedView.Name);
        }

        // ---- applying ----

        [Fact]
        public void SelectingAView_AppliesFiltersSortAndHiddenColumns()
        {
            var vm = Vm();
            int columnEvents = 0;
            vm.ColumnsChanged += (_, _) => columnEvents++;

            vm.SelectedView = vm.Views.Single(v => v.Name == "Quick flips");

            Assert.Equal(30, vm.MinSoldPerDay);
            Assert.Equal("ProfitPerDay", vm.SortPath);
            Assert.True(vm.SortDescending);
            Assert.Contains("ZScore", vm.HiddenColumns);
            Assert.False(vm.ColumnChoices.Single(c => c.Id == "ZScore").IsVisible);
            Assert.True(vm.ColumnChoices.Single(c => c.Id == "FlipProfit").IsVisible);
            Assert.True(columnEvents > 0);
            Assert.False(vm.IsModified);
        }

        [Fact]
        public async Task SelectingAView_FiltersTheRowsOnce()
        {
            var vm = Vm();
            await vm.UpdateAsync(new[] { Item("a", null) }, "Realm-A");
            int rowsChanges = 0;
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AnalysisViewModel.Rows)) rowsChanges++; };

            vm.SelectedView = vm.Views.Single(v => v.Name == "High volume");

            Assert.Equal(1, rowsChanges);
        }

        [Fact]
        public void SelectingAView_StoresItAsLastUsed()
        {
            var vm = Vm();
            vm.SelectedView = vm.Views.Single(v => v.Name == "Dips");
            Assert.Equal("Dips", _store.Load().LastView);
            Assert.Equal(1, _store.SaveCalls);
        }

        // ---- modified ----

        [Fact]
        public void ChangingAFilter_Sort_OrAColumn_MarksModified_AndChangingItBackClears()
        {
            var vm = Vm();
            vm.MinSoldPerDay = 99;
            Assert.True(vm.IsModified);
            vm.MinSoldPerDay = 10;
            Assert.False(vm.IsModified);

            vm.SortBy("SoldPerDay");
            Assert.True(vm.IsModified);
            vm.SortBy("FlipProfit");
            Assert.False(vm.IsModified);

            vm.ColumnChoices.Single(c => c.Id == "Flags").IsVisible = false;
            Assert.True(vm.IsModified);
            vm.ColumnChoices.Single(c => c.Id == "Flags").IsVisible = true;
            Assert.False(vm.IsModified);

            vm.HideFlagged = false;
            Assert.True(vm.IsModified);
        }

        [Fact]
        public void Modified_RaisesPropertyChanged()
        {
            var vm = Vm();
            var raised = new List<string>();
            vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName!);
            vm.OnlyProfitable = false;
            Assert.Contains(nameof(AnalysisViewModel.IsModified), raised);
        }

        // ---- columns ----

        [Fact]
        public void HidingAColumn_UpdatesHiddenColumnsAndRaisesColumnsChanged()
        {
            var vm = Vm();
            int events = 0;
            vm.ColumnsChanged += (_, _) => events++;
            vm.ColumnChoices.Single(c => c.Id == "Trend").IsVisible = false;
            Assert.Contains("Trend", vm.HiddenColumns);
            Assert.Equal(1, events);
        }

        [Fact]
        public async Task HidingTheSortedColumn_StillSorts()
        {
            var vm = Vm();
            await vm.UpdateAsync(new[] { Item("a", null), Item("b", null) }, "Realm-A");
            vm.ColumnChoices.Single(c => c.Id == vm.SortPath).IsVisible = false;
            Assert.Equal("FlipProfit", vm.SortPath);
            Assert.Equal(2, vm.Rows.Count);
        }

        [Fact]
        public void NameIsNotAColumnChoice_AndEveryHideableColumnCanBeHidden()
        {
            var vm = Vm();
            Assert.DoesNotContain(vm.ColumnChoices, c => c.Id == "Name");
            foreach (var c in vm.ColumnChoices) c.IsVisible = false;
            Assert.Equal(AnalysisColumns.All.Count, vm.HiddenColumns.Count);
        }

        // ---- class ----

        [Fact]
        public async Task ViewClass_ResolvedAfterTheDataLoads_WithoutShowingModified()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Armor", cls: 4) }, "Armor"));
            Assert.Equal(4, vm.SelectedClass.Id);            // kept while no data is loaded
            Assert.False(vm.IsModified);

            await vm.UpdateAsync(new[] { Item("a", 4), Item("b", 2) }, "Realm-A");

            Assert.Equal(4, vm.SelectedClass.Id);
            Assert.Contains(vm.ClassChoices, c => c.Id == 4);
            Assert.False(vm.IsModified);
        }

        [Fact]
        public async Task ViewClassAbsentFromTheData_FallsBackToAll_AndIsNotModified()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Gone", cls: 99) }, "Gone"));
            await vm.UpdateAsync(new[] { Item("a", 4) }, "Realm-A");

            Assert.Null(vm.SelectedClass.Id);
            Assert.False(vm.IsModified);
        }

        [Fact]
        public async Task ViewClassAbsentFromTheData_ThenTheUserPicksAClass_IsModified()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Gone", cls: 99) }, "Gone"));
            await vm.UpdateAsync(new[] { Item("a", 4) }, "Realm-A");
            Assert.False(vm.IsModified);

            vm.SelectedClass = vm.ClassChoices.Single(c => c.Id == 4);

            Assert.True(vm.IsModified);                       // a real change must not be hidden by the dropped class
        }

        [Fact]
        public async Task SelectingAViewWithAMissingClass_WhenDataIsLoaded_UsesAll()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Gone", cls: 99) }, null));
            await vm.UpdateAsync(new[] { Item("a", 4) }, "Realm-A");
            vm.SelectedView = vm.Views.Single(v => v.Name == "Gone");
            Assert.Null(vm.SelectedClass.Id);
        }

        // ---- save as ----

        [Fact]
        public void SaveAs_StoresTheCurrentSetupUnderTheTypedName_AndSelectsIt()
        {
            var vm = Vm();
            vm.MinSoldPerDay = 77;
            vm.ColumnChoices.Single(c => c.Id == "Trend").IsVisible = false;
            _dialogs.PromptAnswer = "  Mine ";

            vm.SaveViewAsCommand.Execute(null);

            Assert.Equal("Mine", vm.SelectedView.Name);
            Assert.Equal(77, vm.SelectedView.MinSoldPerDay);
            Assert.Contains("Trend", vm.SelectedView.HiddenColumns);
            Assert.Equal("Mine", vm.Views.Last().Name);
            Assert.False(vm.IsModified);
            Assert.True(vm.CanDeleteView);
            Assert.Equal(new[] { "Mine" }, _store.Load().UserViews.Select(v => v.Name));
            Assert.Equal("Mine", _store.Load().LastView);
            Assert.Same(vm.SelectedView, vm.Views.Last());
        }

        [Fact]
        public void SaveAs_PromptDefaultsToTheSelectedUserViewsName_ElseEmpty()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Mine") }, "Default"));
            _dialogs.PromptAnswer = null;
            vm.SaveViewAsCommand.Execute(null);
            vm.SelectedView = vm.Views.Single(v => v.Name == "Mine");
            vm.SaveViewAsCommand.Execute(null);
            Assert.Equal(new[] { "", "Mine" }, _dialogs.Prompts);
        }

        [Fact]
        public void SaveAs_Cancelled_ChangesNothing()
        {
            var vm = Vm();
            vm.MinSoldPerDay = 5;
            int saves = _store.SaveCalls;
            _dialogs.PromptAnswer = null;
            vm.SaveViewAsCommand.Execute(null);
            Assert.Equal("Default", vm.SelectedView.Name);
            Assert.Equal(saves, _store.SaveCalls);
            Assert.Empty(_dialogs.Warnings);
        }

        [Theory]
        [InlineData("quick flips")]
        [InlineData("   ")]
        [InlineData("012345678901234567890123456789012345678901")]
        public void SaveAs_BadName_ShowsAWarning_AndSavesNothing(string name)
        {
            var vm = Vm();
            int saves = _store.SaveCalls;
            _dialogs.PromptAnswer = name;
            vm.SaveViewAsCommand.Execute(null);
            Assert.Single(_dialogs.Warnings);
            Assert.Equal(saves, _store.SaveCalls);
            Assert.Equal(6, vm.Views.Count);
        }

        [Fact]
        public void SaveAs_ExistingUserName_AsksBeforeOverwriting()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Mine") }, "Default"));
            vm.MinSoldPerDay = 3;
            _dialogs.PromptAnswer = "MINE";

            _dialogs.ConfirmAnswer = false;
            vm.SaveViewAsCommand.Execute(null);
            Assert.Single(_dialogs.Confirms);
            Assert.Equal(12, _store.Load().UserViews.Single().MinSoldPerDay);     // unchanged
            Assert.Equal("Default", vm.SelectedView.Name);

            _dialogs.ConfirmAnswer = true;
            vm.SaveViewAsCommand.Execute(null);
            var stored = _store.Load().UserViews.Single();
            Assert.Equal(3, stored.MinSoldPerDay);
            Assert.Equal("MINE", stored.Name);
            Assert.Equal(7, vm.Views.Count);
        }

        // ---- delete ----

        [Fact]
        public void Delete_IsDisabledForBuiltIns_AndDoesNothing()
        {
            var vm = Vm();
            Assert.False(vm.CanDeleteView);
            Assert.False(vm.DeleteViewCommand.CanExecute(null));
            vm.DeleteViewCommand.Execute(null);
            Assert.Equal(6, vm.Views.Count);
        }

        [Fact]
        public void Delete_RemovesTheView_AppliesDefault_AndStoresDefaultAsLastUsed()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Mine"), Mine("Other") }, "Mine"));
            Assert.True(vm.DeleteViewCommand.CanExecute(null));

            vm.DeleteViewCommand.Execute(null);

            Assert.Equal("Default", vm.SelectedView.Name);
            Assert.Equal(10, vm.MinSoldPerDay);
            Assert.Equal(new[] { "Other" }, _store.Load().UserViews.Select(v => v.Name));
            Assert.Equal("Default", _store.Load().LastView);
        }

        [Fact]
        public void DeleteCommand_RaisesCanExecuteChanged_WhenTheSelectionChanges()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Mine") }, null));
            int raised = 0;
            vm.DeleteViewCommand.CanExecuteChanged += (_, _) => raised++;
            vm.SelectedView = vm.Views.Single(v => v.Name == "Mine");
            Assert.True(raised > 0);
            Assert.True(vm.DeleteViewCommand.CanExecute(null));
        }
    }
}
