using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class AnalysisCleanupTests
    {
        private readonly MemoryAnalysisViewStore _store = new();
        private readonly FakeDialogs _dialogs = new();

        private AnalysisViewModel Vm(AnalysisViewState? state = null)
        {
            if (state != null) _store.Save(state);
            return new AnalysisViewModel(null, null, null, _store, _dialogs);
        }

        private static AnalysisView Mine(string name, int? cls = null) =>
            new(name, 12, 2.5, false, false, cls, "SoldPerDay", true, Array.Empty<string>());

        private static ItemRow Item(string key, int? cls)
        {
            var row = new ItemRow(key, new Dictionary<string, long?>
            {
                ["minBuyout"] = 8000, ["marketValue"] = 100000, ["regionSoldPerDay"] = 50000, ["numAuctions"] = 20
            }) { Scope = "Realm-A" };
            if (cls != null) row.Meta = new ItemMeta(3, cls.Value, 0, 5);
            return row;
        }

        // ---- 1. non-numeric / out-of-range filter values ----

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(-5)]
        public async Task FilterBoxes_NaNAndNegativeValuesMeanNoMinimum(double typed)
        {
            var vm = Vm();
            await vm.UpdateAsync(new[] { Item("a", null) }, "Realm-A");

            vm.MinSoldPerDay = typed;
            vm.MinMarketGold = typed;

            Assert.Equal(0, vm.MinSoldPerDay);
            Assert.Equal(0, vm.MinMarketGold);
            Assert.Single(vm.Rows);   // the item is not filtered out by a nonsense minimum
        }

        [Fact]
        public async Task FilterBoxes_InfinityIsCappedInsteadOfOverflowing()
        {
            var vm = Vm();
            await vm.UpdateAsync(new[] { Item("a", null) }, "Realm-A");

            vm.MinMarketGold = double.PositiveInfinity;

            Assert.True(double.IsFinite(vm.MinMarketGold));
            Assert.Empty(vm.Rows);   // a huge minimum hides everything, as expected
        }

        [Fact]
        public void SavedViews_NaNValuesAreCleaned()
        {
            var clean = AnalysisViews.Sanitize(Mine("x") with { MinSoldPerDay = double.NaN, MinMarketGold = double.NaN })!;
            Assert.Equal(0, clean.MinSoldPerDay);
            Assert.Equal(0, clean.MinMarketGold);
        }

        // ---- 2. the view's class comes back when a later load has it again ----

        [Fact]
        public async Task ViewClass_IsRestoredWhenADifferentRealmHadNoSuchClass_AndTheUserDidNotPickOne()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Armor", cls: 4) }, "Armor"));
            await vm.UpdateAsync(new[] { Item("a", 4) }, "Realm-A");
            Assert.Equal(4, vm.SelectedClass.Id);

            await vm.UpdateAsync(new[] { Item("b", 2) }, "Realm-B");      // no armor here
            Assert.Null(vm.SelectedClass.Id);

            await vm.UpdateAsync(new[] { Item("a", 4) }, "Realm-A");      // back
            Assert.Equal(4, vm.SelectedClass.Id);
            Assert.False(vm.IsModified);
        }

        [Fact]
        public async Task AClassThePickedByTheUser_IsNotOverriddenByTheView()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Armor", cls: 4) }, "Armor"));
            await vm.UpdateAsync(new[] { Item("a", 4), Item("b", 2) }, "Realm-A");

            vm.SelectedClass = vm.ClassChoices.Single(c => c.Id == 2);
            await vm.UpdateAsync(new[] { Item("a", 4), Item("b", 2) }, "Realm-A");

            Assert.Equal(2, vm.SelectedClass.Id);
        }

        // ---- 3. resetting a modified view ----

        [Fact]
        public void ResetView_PutsTheSelectedViewBack_AndIsOnlyAvailableWhenModified()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Mine") }, "Mine"));
            Assert.False(vm.ResetViewCommand.CanExecute(null));

            vm.MinSoldPerDay = 99;
            vm.ColumnChoices.First().IsVisible = false;
            Assert.True(vm.IsModified);
            Assert.True(vm.ResetViewCommand.CanExecute(null));

            vm.ResetViewCommand.Execute(null);

            Assert.Equal(12, vm.MinSoldPerDay);
            Assert.Empty(vm.HiddenColumns);
            Assert.False(vm.IsModified);
            Assert.False(vm.ResetViewCommand.CanExecute(null));
        }

        // ---- 4. deleting asks first ----

        [Fact]
        public void Delete_AsksFirst_AndDeclining_KeepsTheView()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Mine") }, "Mine"));
            _dialogs.ConfirmAnswer = false;

            vm.DeleteViewCommand.Execute(null);

            Assert.Contains(_dialogs.Confirms, m => m.Contains("Mine"));
            Assert.Equal("Mine", vm.SelectedView.Name);
            Assert.Equal(new[] { "Mine" }, _store.Load().UserViews.Select(v => v.Name));
        }

        [Fact]
        public void Delete_Confirmed_RemovesTheView()
        {
            var vm = Vm(new AnalysisViewState(new[] { Mine("Mine") }, "Mine"));
            _dialogs.ConfirmAnswer = true;

            vm.DeleteViewCommand.Execute(null);

            Assert.Equal("Default", vm.SelectedView.Name);
            Assert.Empty(_store.Load().UserViews);
        }
    }

    public class AtomicSettingsWriteTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "av-atomic-" + Guid.NewGuid().ToString("N"));
        private string FilePath => Path.Combine(_dir, "settings.json");
        public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

        [Fact]
        public void AFailedSave_LeavesTheExistingFileUntouched()
        {
            var m = new SettingsManager(FilePath);
            m.Current.Theme = "Dark";
            m.Save();
            var before = File.ReadAllText(FilePath);

            Directory.CreateDirectory(FilePath + ".tmp");   // the scratch file cannot be created
            m.Current.Theme = "Light";
            m.Save();

            Assert.Equal(before, File.ReadAllText(FilePath));
        }

        [Fact]
        public void ASuccessfulSave_ReplacesTheFile_AndLeavesNoScratchFile()
        {
            var m = new SettingsManager(FilePath);
            m.Current.Theme = "Dark";
            m.Save();
            m.Current.Theme = "Light";
            m.Save();

            var reloaded = new SettingsManager(FilePath);
            reloaded.Load();
            Assert.Equal("Light", reloaded.Current.Theme);
            Assert.False(File.Exists(FilePath + ".tmp"));
        }
    }
}
