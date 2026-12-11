using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    internal sealed class FakeDialogs : IUserDialogs
    {
        public List<string> Warnings { get; } = new();
        public List<string> Infos { get; } = new();
        public List<string> Errors { get; } = new();
        public bool ConfirmAnswer { get; set; } = true;
        public string? SavePath { get; set; }
        public bool SettingsAccepted { get; set; }
        public int SettingsShown { get; private set; }

        public void Info(string message, string title) => Infos.Add(message);
        public void Warning(string message, string title) => Warnings.Add(message);
        public void Error(string message, string title) => Errors.Add(message);
        public bool Confirm(string message, string title) { Confirms.Add(message); return ConfirmAnswer; }
        public string? PickOpenFile(string filter) => null;
        public string? PickSaveFile(string filter, string defaultFileName) => SavePath;
        public string? ChooseFile(IReadOnlyList<string> candidates) => candidates.FirstOrDefault();
        public string? PromptAnswer { get; set; }
        public List<string> Prompts { get; } = new();
        public List<string> Confirms { get; } = new();
        public string? PromptText(string prompt, string title, string initial) { Prompts.Add(initial); return PromptAnswer; }
        public bool ShowSettings() { SettingsShown++; return SettingsAccepted; }
    }

    internal sealed class FakeLoader : IItemDataLoader
    {
        public Func<string, Task<LoadResult>> Handler { get; set; } = _ => throw new InvalidOperationException("not set");
        public int Calls { get; private set; }
        public Task<LoadResult> LoadAsync(string filePath) { Calls++; return Handler(filePath); }
    }

    public class MainViewModelTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsmv_vm_" + Guid.NewGuid().ToString("N"));
        private readonly FakeDialogs _dialogs = new();
        private readonly FakeLoader _loader = new();

        public MainViewModelTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { SQLiteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

        private static ItemRow Row(string key, string scope, long? minBuyout, string name)
        {
            var values = new Dictionary<string, long?>();
            if (minBuyout.HasValue) values["minBuyout"] = minBuyout;
            var row = new ItemRow(key, values) { Scope = scope };
            row.SetItemNameProvider(new Names(name));
            return row;
        }

        private sealed class Names : IItemNameProvider
        {
            private readonly string _n; public Names(string n) { _n = n; }
            public bool TryGetName(string itemKey, out string name) { name = _n; return true; }
        }

        private static LoadResult Result(IEnumerable<ItemRow> items, params Dataset[] datasets) =>
            new(new ParseResult(datasets.ToList(), 0), items.ToList());

        private static Dataset Data(string tag, string scope, long time) =>
            new(tag, scope, time, new[] { "minBuyout" }, new List<DatasetRow>());

        private string FakeFile()
        {
            var f = Path.Combine(_dir, "AppData.lua");
            File.WriteAllText(f, "x");
            return f;
        }

        private MainViewModel Vm(HistoryStore? store = null) =>
            new(_loader, _dialogs, store, null, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5));

        private static IEnumerable<ItemRow> Sample() => new[]
        {
            Row("1", "Realm-A", 500, "Iron Sword"), Row("2", "Realm-A", null, "Copper Bar"),
            Row("3", "Realm-A", 100, "Silver Sword"), Row("4", "Realm-B", 999, "Other Realm Item"),
        };

        [Fact]
        public async Task Load_ShowsFirstRealm_AndFiltersBySearch()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);

            Assert.Equal(new[] { "Realm-A", "Realm-B" }, vm.Realms);
            Assert.Equal("Realm-A", vm.SelectedRealm);
            Assert.Equal(3, vm.FilteredItems.Count);

            vm.SearchText = "sword";
            vm.ApplyFilter();
            Assert.Equal(new[] { "1", "3" }, vm.FilteredItems.Select(i => i.ItemKey).OrderBy(x => x));

            vm.SearchText = "2";                    // matches item key too
            vm.ApplyFilter();
            Assert.Equal(new[] { "2" }, vm.FilteredItems.Select(i => i.ItemKey));

            vm.SelectedRealm = "Realm-B";
            Assert.Empty(vm.FilteredItems);                  // the search "2" still applies in the other realm

            vm.SearchText = string.Empty; vm.ApplyFilter();
            Assert.Equal(new[] { "4" }, vm.FilteredItems.Select(i => i.ItemKey));
        }

        [Fact]
        public async Task Sort_SurvivesSearchRealmSwitchAndReload()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            var file = FakeFile();
            await vm.LoadAsync(file, true);

            Assert.True(vm.SortBy("MinBuyout"));
            Assert.Equal(new[] { "3", "1", "2" }, vm.FilteredItems.Select(i => i.ItemKey));   // nulls last

            Assert.True(vm.SortBy("MinBuyout"));                                              // same column: descending
            Assert.Equal(new[] { "1", "3", "2" }, vm.FilteredItems.Select(i => i.ItemKey));

            await vm.LoadAsync(file, true);                                                   // reload keeps the sort
            Assert.Equal(new[] { "1", "3", "2" }, vm.FilteredItems.Select(i => i.ItemKey));

            vm.SearchText = "sword"; vm.ApplyFilter();
            Assert.Equal(new[] { "1", "3" }, vm.FilteredItems.Select(i => i.ItemKey));

            Assert.False(vm.SortBy("NotAColumn"));
        }

        private static ItemRow MetaRow(string key, string scope, string name, int cls)
        {
            var r = Row(key, scope, 100, name);
            r.Meta = new ItemMeta(2, cls, 0, 10);
            return r;
        }

        [Fact]
        public void Detail_ShowsVendorPriceWhenKnown()
        {
            var detail = new ItemDetailViewModel(null, _dialogs, null);
            detail.Show(MetaRow("1", "Realm-A", "Iron Sword", 2));
            var line = detail.Overview.Single(o => o.Field == "Vendor price");
            Assert.Equal("10", line.CopperValue);
            Assert.Equal("10c", line.FormattedValue);

            detail.Show(Row("2", "Realm-A", 5, "No Meta"));
            Assert.DoesNotContain(detail.Overview, o => o.Field == "Vendor price");
        }

        [Fact]
        public async Task AddToWatchlist_UsesSelectedItem_AndSurvivesReload()
        {
            using var store = new HistoryStore(Path.Combine(_dir, "w.db"));
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm(store);
            var file = FakeFile();
            await vm.LoadAsync(file, true);

            Assert.False(vm.AddToWatchlistCommand.CanExecute(null));          // nothing selected yet
            vm.SelectedItem = vm.FilteredItems.First(i => i.ItemKey == "1");
            Assert.True(vm.AddToWatchlistCommand.CanExecute(null));
            vm.AddToWatchlistCommand.Execute(null);

            Assert.Equal("1", Assert.Single(store.GetWatches()).ItemKey);
            await vm.LoadAsync(file, true);
            Assert.Equal("Iron Sword", Assert.Single(vm.Watchlist.Rows).Name);   // reload re-reads rules and looks up names
        }

        [Fact]
        public async Task AddToWatchlistCommand_RaisesCanExecuteChanged_WhenSelectionChanges()
        {
            using var store = new HistoryStore(Path.Combine(_dir, "c.db"));
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm(store);
            await vm.LoadAsync(FakeFile(), true);

            int raised = 0;
            vm.AddToWatchlistCommand.CanExecuteChanged += (_, _) => raised++;
            Assert.False(vm.AddToWatchlistCommand.CanExecute(null));
            vm.SelectedItem = vm.FilteredItems[0];

            Assert.True(raised > 0);
            Assert.True(vm.AddToWatchlistCommand.CanExecute(null));
        }

        [Fact]
        public async Task SelectedClass_FiltersItemTable()
        {
            _loader.Handler = _ => Task.FromResult(Result(new[]
            {
                MetaRow("1", "Realm-A", "Iron Sword", 2), MetaRow("2", "Realm-A", "Copper Bar", 7), MetaRow("3", "Realm-A", "Plate Helm", 4),
            }));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);

            Assert.True(vm.HasMeta);
            Assert.Equal(3, vm.FilteredItems.Count);
            vm.SelectedClass = vm.ClassChoices.First(c => c.Id == 7);
            Assert.Equal(new[] { "2" }, vm.FilteredItems.Select(i => i.ItemKey));
            vm.SelectedClass = vm.ClassChoices[0];
            Assert.Equal(3, vm.FilteredItems.Count);
        }

        [Fact]
        public async Task ClassChoices_OnlyContainsPresentClasses_AndAll()
        {
            _loader.Handler = _ => Task.FromResult(Result(new[] { MetaRow("1", "Realm-A", "A", 7), MetaRow("2", "Realm-A", "B", 2), MetaRow("3", "Realm-A", "C", 7) }));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);

            Assert.Equal(new int?[] { null, 2, 7 }, vm.ClassChoices.Select(c => c.Id));
            Assert.Equal("All classes", vm.ClassChoices[0].Name);
            Assert.Equal("Weapon", vm.ClassChoices[1].Name);
        }

        [Fact]
        public async Task NoMeta_HasMetaFalse_NoFilterEffect()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);

            Assert.False(vm.HasMeta);
            Assert.Single(vm.ClassChoices);
            Assert.Equal(3, vm.FilteredItems.Count);
        }

        [Fact]
        public async Task SelectedClass_SurvivesReload_AndResetsWhenTheClassVanishes()
        {
            var withWeapon = new[] { MetaRow("1", "Realm-A", "Iron Sword", 2), MetaRow("2", "Realm-A", "Copper Bar", 7) };
            var withoutWeapon = new[] { MetaRow("2", "Realm-A", "Copper Bar", 7) };
            var data = withWeapon;
            _loader.Handler = _ => Task.FromResult(Result(data));
            var vm = Vm();
            var file = FakeFile();
            await vm.LoadAsync(file, true);

            vm.SelectedClass = vm.ClassChoices.First(c => c.Id == 2);
            await vm.LoadAsync(file, true);
            Assert.Equal(2, vm.SelectedClass!.Id);
            Assert.Equal(new[] { "1" }, vm.FilteredItems.Select(i => i.ItemKey));

            data = withoutWeapon;
            await vm.LoadAsync(file, true);
            Assert.Null(vm.SelectedClass!.Id);
            Assert.Single(vm.FilteredItems);
        }

        [Fact]
        public async Task RequestDuringLoad_IsQueuedNotDropped()
        {
            var gate = new TaskCompletionSource<LoadResult>();
            int call = 0;
            _loader.Handler = _ => ++call == 1 ? gate.Task : Task.FromResult(Result(Sample()));
            var vm = Vm();
            var file = FakeFile();

            var first = vm.LoadAsync(file, true);
            Assert.True(vm.IsLoading);
            await vm.LoadAsync(file, true);                  // arrives mid-load
            Assert.Equal(1, _loader.Calls);

            gate.SetResult(Result(Sample()));
            await first;
            await Task.Delay(200);                           // queued reload runs after the first one
            Assert.Equal(2, _loader.Calls);
            Assert.False(vm.IsLoading);
        }

        [Fact]
        public async Task Errors_OnlyInterruptWhenUserTriggered()
        {
            _loader.Handler = _ => throw new InvalidDataException("No TSM datasets were found in this file.");
            var vm = Vm();
            var file = FakeFile();

            await vm.LoadAsync(file, interactive: false);
            Assert.Empty(_dialogs.Warnings);
            Assert.Contains("incomplete", vm.BottomStatusText);

            await vm.LoadAsync(file, interactive: true);
            Assert.Single(_dialogs.Warnings);
            Assert.False(vm.IsLoading);                      // a failure must not leave the loader locked
        }

        [Fact]
        public async Task StaleNotice_UsesOnlyTheSelectedRealmsOwnData()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long old = now - 3 * 86400;
            _loader.Handler = _ => Task.FromResult(Result(Sample(),
                Data("AUCTIONDB_NON_COMMODITY_DATA", "Realm-A", old),
                Data("AUCTIONDB_NON_COMMODITY_DATA", "Realm-B", now),
                Data("AUCTIONDB_REGION_STAT", "Forever-EU", now),
                Data("APP_INFO", "Global", now)));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);

            Assert.True(vm.IsStale);                         // Realm-A is old, fresh region/APP_INFO/other realm don't hide it
            vm.SelectedRealm = "Realm-B";
            Assert.False(vm.IsStale);
        }

        private sealed class FakeProbe : ICollectorProbe
        {
            public bool Running;
            public bool IsRunning() => Running;
        }

        [Fact]
        public async Task DataAge_ShowsTheRealmsAge_AndRefreshesWithoutReloading()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _loader.Handler = _ => Task.FromResult(Result(Sample(),
                Data("AUCTIONDB_NON_COMMODITY_DATA", "Realm-A", now - 5 * 3600),
                Data("AUCTIONDB_REGION_STAT", "Forever-EU", now)));
            var vm = Vm();
            Assert.Equal(string.Empty, vm.DataAgeText);

            await vm.LoadAsync(FakeFile(), true);
            Assert.Equal("Data is 5 h old", vm.DataAgeText);
            Assert.False(vm.IsStale);
        }

        [Fact]
        public async Task CollectorIndicator_FollowsTheProbe_OnLoadAndOnRefresh()
        {
            var probe = new FakeProbe { Running = false };
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = new MainViewModel(_loader, _dialogs, null, null, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5), probe);
            await vm.LoadAsync(FakeFile(), true);
            Assert.False(vm.CollectorRunning);
            Assert.Equal("Collector not running", vm.CollectorText);

            probe.Running = true;
            vm.RefreshStatusIndicators();
            Assert.True(vm.CollectorRunning);
            Assert.Equal("Collector running", vm.CollectorText);
        }

        [Fact]
        public async Task Selection_IsRestoredAfterReload_WithTheNewRowObject()
        {
            int call = 0;
            _loader.Handler = _ => Task.FromResult(Result(new[] { Row("1", "Realm-A", ++call * 100, "Iron Sword") }));
            var vm = Vm();
            var file = FakeFile();
            await vm.LoadAsync(file, true);
            vm.SelectedItem = vm.FilteredItems[0];
            Assert.Equal(100, vm.Detail.Item!.MinBuyout);

            await vm.LoadAsync(file, true);
            Assert.Equal(200, vm.Detail.Item!.MinBuyout);    // details show the refreshed values

            vm.SelectedItem = null;                          // the grid clears it on re-bind: ignored
            Assert.NotNull(vm.SelectedItem);
        }

        [Fact]
        public async Task ExportItems_WritesTheFilteredList()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);
            vm.SearchText = "iron"; vm.ApplyFilter();

            _dialogs.SavePath = Path.Combine(_dir, "items.csv");
            vm.ExportItemsCommand.Execute(null);

            var lines = File.ReadAllLines(_dialogs.SavePath);
            Assert.Equal(2, lines.Length);                   // header + Iron Sword
            Assert.Contains("Iron Sword", lines[1]);
            Assert.Single(_dialogs.Infos);
        }

        [Fact]
        public async Task ExportItems_WithSeveralSelected_WritesOnlyThose()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);
            vm.SetSelectedRows(new[] { vm.FilteredItems[0], vm.FilteredItems[2] });

            _dialogs.SavePath = Path.Combine(_dir, "selected.csv");
            vm.ExportItemsCommand.Execute(null);

            var lines = File.ReadAllLines(_dialogs.SavePath);
            Assert.Equal(3, lines.Length);                   // header + the two selected
            Assert.Contains("2 selected", _dialogs.Infos.Single());
        }

        [Fact]
        public async Task ExportItems_WithOneOrNoneSelected_WritesTheWholeFilteredList()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);
            _dialogs.SavePath = Path.Combine(_dir, "all.csv");

            vm.SetSelectedRows(Array.Empty<ItemRow>());
            vm.ExportItemsCommand.Execute(null);
            Assert.Equal(vm.FilteredItems.Count + 1, File.ReadAllLines(_dialogs.SavePath).Length);

            vm.SetSelectedRows(new[] { vm.FilteredItems[0] });   // a single click is not a selection to export
            vm.ExportItemsCommand.Execute(null);
            Assert.Equal(vm.FilteredItems.Count + 1, File.ReadAllLines(_dialogs.SavePath).Length);
        }

        [Fact]
        public async Task ExportAnalysis_WithSeveralSelected_WritesOnlyThose()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);
            vm.Analysis.MinSoldPerDay = 0; vm.Analysis.MinMarketGold = 0; vm.Analysis.OnlyProfitable = false; vm.Analysis.HideFlagged = false;
            await vm.Analysis.UpdateAsync(vm.FilteredItems.ToList(), "Realm-A");
            Assert.True(vm.Analysis.Rows.Count >= 3);
            vm.Analysis.SetSelectedRows(new[] { vm.Analysis.Rows[0], vm.Analysis.Rows[1] });

            _dialogs.SavePath = Path.Combine(_dir, "analysis_selected.csv");
            vm.ExportAnalysisCommand.Execute(null);

            Assert.Equal(3, File.ReadAllLines(_dialogs.SavePath).Length);
            Assert.Contains("2 selected", _dialogs.Infos.Single());
        }

        [Fact]
        public async Task ExportAnalysis_WritesTheShownRows()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);
            vm.Analysis.MinSoldPerDay = 0; vm.Analysis.MinMarketGold = 0; vm.Analysis.OnlyProfitable = false; vm.Analysis.HideFlagged = false;
            await vm.Analysis.UpdateAsync(vm.FilteredItems.ToList(), "Realm-A");
            Assert.NotEmpty(vm.Analysis.Rows);

            _dialogs.SavePath = Path.Combine(_dir, "analysis.csv");
            vm.ExportAnalysisCommand.Execute(null);

            var lines = File.ReadAllLines(_dialogs.SavePath);
            Assert.StartsWith("Realm,Item Key,Name,", lines[0]);
            Assert.Equal(vm.Analysis.Rows.Count + 1, lines.Length);
            Assert.Single(_dialogs.Infos);
        }

        [Fact]
        public async Task ExportAnalysis_CancelledDialog_WritesNothing()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);

            _dialogs.SavePath = null;
            vm.ExportAnalysisCommand.Execute(null);

            Assert.Empty(_dialogs.Infos);
            Assert.Empty(_dialogs.Errors);
        }

        [Fact]
        public async Task Settings_ReloadOnlyWhenAccepted()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);
            int before = _loader.Calls;

            _dialogs.SettingsAccepted = false;
            await vm.SettingsCommand.ExecuteAsync(null);
            Assert.Equal(before, _loader.Calls);

            _dialogs.SettingsAccepted = true;
            await vm.SettingsCommand.ExecuteAsync(null);
            Assert.Equal(before + 1, _loader.Calls);
        }

        // ---------- item detail ----------

        private HistoryStore TempStore(out string path)
        {
            path = Path.Combine(_dir, "h_" + Guid.NewGuid().ToString("N") + ".db");
            return new HistoryStore(path);
        }

        [Fact]
        public void Detail_BuildsOverview_FieldChoices_AndChartMessages()
        {
            using var store = TempStore(out _);
            var detail = new ItemDetailViewModel(store, _dialogs);
            Assert.Equal("Select an item to view its history.", detail.ChartMessage);

            var item = new ItemRow("12207", new Dictionary<string, long?>
                { ["minBuyout"] = 208, ["numAuctions"] = 211, ["regionSalePercent"] = 653 }) { Scope = "Realm-A" };
            detail.Show(item);

            Assert.Equal(3, detail.Overview.Count);
            Assert.Equal("2s 8c", detail.Overview.Single(r => r.Field == "minBuyout").FormattedValue);
            Assert.Equal(string.Empty, detail.Overview.Single(r => r.Field == "numAuctions").FormattedValue);
            Assert.Equal((653 / 1000.0).ToString("0.###"), detail.Overview.Single(r => r.Field == "regionSalePercent").FormattedValue);
            Assert.Contains("Item Key: 12207", detail.RawText);
            Assert.Contains("No stored history", detail.ChartMessage);

            foreach (var o in detail.FieldOptions) o.IsChecked = false;
            Assert.Equal("Tick at least one field to draw.", detail.ChartMessage);
        }

        [Fact]
        public void Detail_TogglingFieldsAndOptions_RedrawsTheChart()
        {
            using var store = TempStore(out _);
            store.InsertDatasetValues(new List<Dataset>
            {
                new("T", "Realm-A", 1_800_000_000, new[] { "minBuyout", "numAuctions" }, new List<DatasetRow> { new("1", new long[] { 100, 5 }) }),
                new("T", "Realm-A", 1_800_003_600, new[] { "minBuyout", "numAuctions" }, new List<DatasetRow> { new("1", new long[] { 120, 6 }) }),
            });
            var detail = new ItemDetailViewModel(store, _dialogs);
            int redraws = 0;
            detail.ChartChanged += (_, _) => redraws++;

            detail.Show(new ItemRow("1", new Dictionary<string, long?> { ["minBuyout"] = 1, ["numAuctions"] = 1 }) { Scope = "Realm-A" });
            Assert.Equal(new[] { "minBuyout" }, detail.ChartSeries.Select(s => s.Field));   // defaults only
            Assert.Equal(string.Empty, detail.ChartMessage);

            int before = redraws;
            detail.FieldOptions.Single(o => o.Field == "numAuctions").IsChecked = true;
            Assert.Equal(2, detail.ChartSeries.Count);
            Assert.True(redraws > before);

            detail.Normalize = true;
            Assert.All(detail.ChartSeries, s => Assert.Equal(ChartAxis.Index, s.Axis));

            // ticked fields stay ticked for the next item
            detail.Show(new ItemRow("2", new Dictionary<string, long?> { ["numAuctions"] = 1 }) { Scope = "Realm-A" });
            Assert.True(detail.FieldOptions.Single().IsChecked);
        }

        private ItemDetailViewModel DetailWithRecentMinBuyout(out ItemRow item)
        {
            var store = TempStore(out _);
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            store.InsertDatasetValues(new List<Dataset>
            {
                new("T", "Realm-A", now - 7200, new[] { "minBuyout" }, new List<DatasetRow> { new("1", new long[] { 90000 }) }),
                new("T", "Realm-A", now - 3600, new[] { "minBuyout" }, new List<DatasetRow> { new("1", new long[] { 100000 }) }),
            });
            var detail = new ItemDetailViewModel(store, _dialogs);
            item = new ItemRow("1", new Dictionary<string, long?> { ["minBuyout"] = 100000 }) { Scope = "Realm-A" };
            detail.Show(item);
            return detail;
        }

        [Fact]
        public void ShowTypicalRange_RaisesChartChanged()
        {
            var detail = new ItemDetailViewModel(null, _dialogs);
            int redraws = 0;
            detail.ChartChanged += (_, _) => redraws++;
            Assert.False(detail.ShowTypicalRange);
            detail.ShowTypicalRange = true;
            Assert.Equal(1, redraws);
        }

        [Fact]
        public void Forecast_NullWithoutScore()
        {
            var detail = DetailWithRecentMinBuyout(out _);
            Assert.Null(detail.Forecast);
            detail.SetModelForecast(null, 24);
            Assert.Null(detail.Forecast);
        }

        [Fact]
        public void Forecast_NullWhenNormalized()
        {
            var detail = DetailWithRecentMinBuyout(out _);
            detail.SetModelForecast(0.14, 24);
            Assert.NotNull(detail.Forecast);
            detail.Normalize = true;
            Assert.Null(detail.Forecast);
        }

        [Fact]
        public void Forecast_ComputedFromTheMinBuyoutSeries()
        {
            var detail = DetailWithRecentMinBuyout(out var item);
            int redraws = 0;
            detail.ChartChanged += (_, _) => redraws++;
            detail.SetModelForecast(0.14, 24);
            Assert.Equal(1, redraws);
            Assert.Equal(12.0, detail.Forecast!.FromValue * 1.2, 6);   // 10 gold now, 12 gold predicted
            Assert.Equal(12.0, detail.Forecast.ToValue, 6);
            Assert.Equal("Model: 12g 0s 0c in 24h (+14%, a guess)", detail.Forecast.Label);

            // another item must not inherit the score
            detail.Show(item);
            Assert.Null(detail.Forecast);
        }

        [Fact]
        public void Detail_ClearHistory_AsksFirst_AndExportWritesFile()
        {
            using var store = TempStore(out _);
            store.InsertDatasetValues(new List<Dataset>
            {
                new("T", "Realm-A", 1_800_000_000, new[] { "minBuyout" }, new List<DatasetRow> { new("1", new long[] { 100 }) }),
            });
            var detail = new ItemDetailViewModel(store, _dialogs);
            detail.Show(new ItemRow("1", new Dictionary<string, long?> { ["minBuyout"] = 1 }) { Scope = "Realm-A" });

            _dialogs.SavePath = Path.Combine(_dir, "hist.csv");
            detail.ExportHistoryCommand.Execute(null);
            Assert.Equal(2, File.ReadAllLines(_dialogs.SavePath).Length);

            _dialogs.ConfirmAnswer = false;
            detail.ClearHistoryCommand.Execute(null);
            Assert.Equal(1, store.CountPoints());

            _dialogs.ConfirmAnswer = true;
            detail.ClearHistoryCommand.Execute(null);
            Assert.Equal(0, store.CountPoints());
            Assert.Contains("No stored history", detail.ChartMessage);
        }

        [Fact]
        public async Task Palette_FindsViewsActionsAndItemsOfTheSelectedRealm()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);

            vm.Palette.Open();
            Assert.True(vm.Palette.IsOpen);
            Assert.Equal(7 + 5, vm.Palette.Results.Count);                       // empty query: every view and action, no items

            vm.Palette.Query = "sword";
            Assert.Equal(new[] { "Iron Sword", "Silver Sword" }, vm.Palette.Results.Select(r => r.Title));   // Realm-B items are not offered

            vm.Palette.Query = "led";
            Assert.Equal("Ledger", vm.Palette.Results[0].Title);
            Assert.Equal(0, vm.Palette.SelectedIndex);
        }

        [Fact]
        public async Task Palette_Execute_OpensTheViewOrTheItemAndCloses()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);

            vm.OpenPaletteCommand.Execute(null);
            vm.Palette.Query = "alerts";
            vm.Palette.Execute();
            Assert.Equal(AppView.Alerts, vm.SelectedView);
            Assert.False(vm.Palette.IsOpen);

            vm.Palette.Open();
            vm.Palette.Query = "silver";
            vm.Palette.Execute();
            Assert.Equal("3", vm.SelectedItem!.ItemKey);
            Assert.Equal(AppView.Details, vm.SelectedView);
        }

        [Fact]
        public async Task Palette_Move_WrapsAndNoMatchLeavesNothingSelected()
        {
            _loader.Handler = _ => Task.FromResult(Result(Sample()));
            var vm = Vm();
            await vm.LoadAsync(FakeFile(), true);

            vm.Palette.Open();
            vm.Palette.Move(-1);
            Assert.Equal(vm.Palette.Results.Count - 1, vm.Palette.SelectedIndex);
            vm.Palette.Move(1);
            Assert.Equal(0, vm.Palette.SelectedIndex);

            vm.Palette.Query = "zzzz";
            Assert.Empty(vm.Palette.Results);
            Assert.Equal(-1, vm.Palette.SelectedIndex);
            vm.Palette.Execute();                                                  // nothing to run: no exception
        }
    }
}
