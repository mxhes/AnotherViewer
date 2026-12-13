using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;
using Xunit;

namespace AnotherViewer.Tests
{
    /// <summary>The left panel's view list: selection, shortcuts, per-view search, badges and what is remembered.</summary>
    public class NavigationTests
    {
        private static MainViewModel Vm(SettingsManager? settings = null) =>
            new(new FakeLoader(), new FakeDialogs(), null, settings: settings ?? new SettingsManager(null));

        [Fact]
        public void StartsOnItems_WithTheSevenViewsInOrder()
        {
            var vm = Vm();
            Assert.Equal(AppView.Items, vm.SelectedView);
            Assert.Equal(new[] { "Items", "Analysis", "Crafting", "Farming", "Watchlist", "Ledger", "Alerts", "Details" }, vm.NavItems.Select(n => n.Title));
            Assert.Equal("Ctrl+3", vm.NavItems[2].Shortcut);
        }

        [Fact]
        public void SelectViewCommand_TakesTheShortcutNumber_AndIgnoresOutOfRange()
        {
            var vm = Vm();
            vm.SelectViewCommand.Execute("2");
            Assert.Equal(AppView.Analysis, vm.SelectedView);
            vm.SelectViewCommand.Execute("8");
            Assert.Equal(AppView.Details, vm.SelectedView);
            vm.SelectViewCommand.Execute("9");
            vm.SelectViewCommand.Execute("0");
            vm.SelectViewCommand.Execute("x");
            Assert.Equal(AppView.Details, vm.SelectedView);
            vm.SelectedViewIndex = -1;   // the list clears its selection while it is rebuilt
            Assert.Equal(AppView.Details, vm.SelectedView);
        }

        [Fact]
        public void SearchBox_ReadsAndWritesTheOpenViewsSearch()
        {
            var vm = Vm();
            vm.SearchText = "ore";
            Assert.Equal("ore", vm.SearchText);

            vm.ShowView(AppView.Analysis);
            Assert.Equal(string.Empty, vm.SearchText);   // each view keeps its own text
            vm.SearchText = "bar";
            Assert.Equal("bar", vm.Analysis.SearchText);

            vm.ShowView(AppView.Crafting);
            vm.SearchText = "potion";
            Assert.Equal("potion", vm.Crafting.SearchText);

            vm.ShowView(AppView.Ledger);
            vm.SearchText = "herb";
            Assert.Equal("herb", vm.Ledger.SearchText);

            vm.ShowView(AppView.Items);
            Assert.Equal("ore", vm.SearchText);
            Assert.Equal("bar", vm.Analysis.SearchText);
        }

        [Theory]
        [InlineData(AppView.Watchlist)]
        [InlineData(AppView.Alerts)]
        [InlineData(AppView.Details)]
        public void ViewsWithoutSearch_DisableTheBox_AndIgnoreTyping(AppView view)
        {
            var vm = Vm();
            vm.SearchText = "ore";
            vm.ShowView(view);
            Assert.False(vm.SearchEnabled);
            Assert.Equal(string.Empty, vm.SearchText);
            vm.SearchText = "ignored";
            vm.ShowView(AppView.Items);
            Assert.Equal("ore", vm.SearchText);
            Assert.True(vm.SearchEnabled);
        }

        [Fact]
        public void ChangingView_RaisesTheSearchProperties()
        {
            var vm = Vm();
            var raised = new List<string?>();
            vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
            vm.ShowView(AppView.Crafting);
            Assert.Contains(nameof(MainViewModel.SelectedView), raised);
            Assert.Contains(nameof(MainViewModel.SearchText), raised);
            Assert.Contains(nameof(MainViewModel.SearchHint), raised);
            Assert.Contains("Recipe", vm.SearchHint);
        }

        [Fact]
        public void LastView_IsRemembered_ButDetailsOpensOnItems()
        {
            var settings = new SettingsManager(null);
            var first = Vm(settings);
            first.ShowView(AppView.Ledger);
            Assert.Equal("Ledger", settings.Current.LastView);
            Assert.Equal(AppView.Ledger, Vm(settings).SelectedView);

            first.ShowView(AppView.Details);
            Assert.Equal(AppView.Items, Vm(settings).SelectedView);   // nothing is chosen yet in a new session

            settings.Current.LastView = "garbage";
            Assert.Equal(AppView.Items, Vm(settings).SelectedView);
        }

        [Fact]
        public void SidebarCollapsed_IsToggledAndRemembered()
        {
            var settings = new SettingsManager(null);
            var vm = Vm(settings);
            Assert.False(vm.IsSidebarCollapsed);
            vm.ToggleSidebarCommand.Execute(null);
            Assert.True(vm.IsSidebarCollapsed);
            Assert.True(settings.Current.SidebarCollapsed);
            Assert.True(Vm(settings).IsSidebarCollapsed);
        }

        [Fact]
        public void Badge_OnDetails_ShowsTheSelectedItemsName()
        {
            var vm = Vm();
            Assert.All(vm.NavItems, n => Assert.False(n.HasBadge));

            var item = new ItemRow("42", new Dictionary<string, long?>()) { Scope = "Realm-A" };
            vm.ShowItem(item);
            Assert.Equal(item.Name, vm.NavItems[(int)AppView.Details].Badge);
        }
    }
}
