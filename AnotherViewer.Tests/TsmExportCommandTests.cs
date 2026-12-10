using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class TsmExportCommandTests : IDisposable
    {
        private sealed class FakeShell : IShellActions
        {
            public List<string> Copied = new();
            public void CopyText(string text) => Copied.Add(text);
            public void OpenUrl(string url) { }
        }

        private sealed class Names : IItemNameProvider
        {
            public bool TryGetName(string itemKey, out string name) { name = "Item " + itemKey; return true; }
        }

        private readonly string _db = Path.Combine(Path.GetTempPath(), $"TsmExport_{Guid.NewGuid():N}.db");
        private readonly List<HistoryStore> _stores = new();
        private readonly FakeShell _shell = new();

        public void Dispose()
        {
            foreach (var s in _stores) s.Dispose();
            SQLiteConnection.ClearAllPools();
            foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" }) try { File.Delete(f); } catch { }
        }

        private MainViewModel Vm(bool withStore = false)
        {
            HistoryStore? store = null;
            if (withStore) { store = new HistoryStore(_db); _stores.Add(store); }
            return new MainViewModel(new FakeLoader(), new FakeDialogs(), store, null, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5), null, _shell);
        }

        private static ItemRow Row(string key, long? market = null, long? region = null)
        {
            var row = new ItemRow(key, new Dictionary<string, long?> { ["minBuyout"] = 100, ["marketValue"] = market, ["regionMarketValue"] = region }) { Scope = "Realm-A" };
            row.SetItemNameProvider(new Names());
            return row;
        }

        private static CraftResult Craft(string name, params (int Item, long? Price)[] mats) =>
            new(new Recipe(1, name, 164, "Blacksmithing", 2840, 1, mats.Select(m => new RecipeMaterial(m.Item, 1)).ToList()),
                "Product", mats.Select(m => new MaterialCost(m.Item, "M" + m.Item, 1, m.Price, m.Price)).ToList(),
                null, null, null, null, null, null, null, AnalysisFlags.None, false);

        [Fact]
        public void Shopping_FromAnalysis_UsesMarketValueTimes095()
        {
            var vm = Vm();
            var rows = new[] { Row("1", market: 10000), Row("2", region: 20000), Row("3") }.Select(r => AnalysisEngine.Analyze(r, null)).ToList();
            vm.Analysis.SetSelectedRows(rows);

            vm.CopyTsmShoppingCommand.Execute(rows[0]);

            Assert.Equal(new[] { "i:1/95s;i:2/1g90s;i:3" }, _shell.Copied);
            Assert.Equal("Copied 3 items as a TSM shopping search", vm.BottomStatusText);
        }

        [Fact]
        public void Group_FromCrafting_ExportsMaterialsOnce()
        {
            var vm = Vm();
            var copper = Craft("Copper Bar", (2770, 100));
            var bronze = Craft("Bronze Bar", (2770, 999), (3576, 50));
            vm.Crafting.SetSelectedRows(new[] { copper, bronze });

            vm.CopyTsmGroupCommand.Execute(copper);
            vm.CopyTsmShoppingCommand.Execute(copper);

            Assert.Equal("group:AnotherViewer`Crafting - Copper Bar and 1 more,i:2770,i:3576", _shell.Copied[0]);
            Assert.Equal("i:2770/1s;i:3576/50c", _shell.Copied[1]);
        }

        [Fact]
        public void Shopping_FromWatchlist_UsesTheBelowPrice()
        {
            var vm = Vm(withStore: true);
            vm.Watchlist.Add(Row("10"));
            vm.Watchlist.Add(Row("11"));
            vm.Watchlist.Rows[0].BelowGold = 1.5;
            vm.Watchlist.SetSelectedRows(vm.Watchlist.Rows.ToList());

            vm.CopyTsmShoppingCommand.Execute(vm.Watchlist.Rows[0]);

            Assert.Equal(new[] { "i:10/1g50s;i:11" }, _shell.Copied);
        }

        [Fact]
        public void RightClickOutsideTheSelection_ExportsOnlyThatRow()
        {
            var vm = Vm();
            var a = Row("1"); var b = Row("2"); var c = Row("3");
            vm.SetSelectedRows(new[] { a, b });

            vm.CopyTsmGroupCommand.Execute(c);

            Assert.Equal(new[] { "group:AnotherViewer`Items,i:3" }, _shell.Copied);
        }

        [Fact]
        public void OnlyPets_CopiesNothing_AndSaysSo()
        {
            var vm = Vm();
            var pet = Row("p:1:2:3");
            vm.SetSelectedRows(new[] { pet });

            vm.CopyTsmShoppingCommand.Execute(pet);

            Assert.Empty(_shell.Copied);
            Assert.StartsWith("Nothing to export", vm.BottomStatusText);
        }

        [Fact]
        public void Group_FromItems_UsesTheItemsGroupName()
        {
            var vm = Vm();
            var a = Row("5"); var pet = Row("p:1:2:3"); var b = Row("i:6::i1");
            vm.SetSelectedRows(new[] { a, pet, b });

            vm.CopyTsmGroupCommand.Execute(a);

            Assert.Equal(new[] { "group:AnotherViewer`Items,i:5,i:6" }, _shell.Copied);
            Assert.Equal("Copied 2 items as a TSM group", vm.BottomStatusText);
        }
    }
}
