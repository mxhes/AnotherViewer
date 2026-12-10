using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.Training;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    /// <summary>Regression tests for the fixes from the 2026-12-10 project review.</summary>
    public class ReviewFixesTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsmv_review_" + Guid.NewGuid().ToString("N"));

        public ReviewFixesTests() { Directory.CreateDirectory(_dir); }

        public void Dispose()
        {
            SQLiteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch { }
        }

        private static readonly IReadOnlySet<string> NoKeys = new HashSet<string>();

        private static ItemRow Item(string key, long? buyout, long? market = null, long? sold = 10_000, long? auctions = 10, string scope = "Realm-A")
        {
            var v = new Dictionary<string, long?> { ["minBuyout"] = buyout, ["marketValue"] = market, ["regionSoldPerDay"] = sold, ["numAuctions"] = auctions };
            return new ItemRow(key, v) { Scope = scope };
        }

        // ---------- logs ----------

        [Fact]
        public void PurgeOldLogs_DeletesOnlyLogsOlderThanTheLimit()
        {
            var now = DateTime.UtcNow;
            var old = Path.Combine(_dir, "collector-20260101.log");
            var update = Path.Combine(_dir, "update-20260101.log");
            var fresh = Path.Combine(_dir, "anotherviewer-20261209.log");
            var other = Path.Combine(_dir, "notes.txt");
            foreach (var f in new[] { old, update, fresh, other }) File.WriteAllText(f, "x");
            File.SetLastWriteTimeUtc(old, now.AddDays(-40));
            File.SetLastWriteTimeUtc(update, now.AddDays(-31));
            File.SetLastWriteTimeUtc(fresh, now.AddDays(-2));
            File.SetLastWriteTimeUtc(other, now.AddDays(-400));

            int deleted = FileLoggerProvider.PurgeOldLogs(_dir, TimeSpan.FromDays(30), now);

            Assert.Equal(2, deleted);
            Assert.False(File.Exists(old));
            Assert.False(File.Exists(update));
            Assert.True(File.Exists(fresh));
            Assert.True(File.Exists(other));     // only *.log files are ours to delete
        }

        [Fact]
        public void PurgeOldLogs_MissingFolder_DoesNotThrow() =>
            Assert.Equal(0, FileLoggerProvider.PurgeOldLogs(Path.Combine(_dir, "nope"), TimeSpan.FromDays(30), DateTime.UtcNow));

        // ---------- settings ----------

        [Fact]
        public void Settings_DamagedFile_IsBackedUpBeforeTheDefaultsReplaceIt()
        {
            var path = Path.Combine(_dir, "settings.json");
            File.WriteAllText(path, "{ \"TsmAppDataPath\": \"C:\\\\x\", this is not json");
            var settings = new SettingsManager(path);

            settings.Load();

            Assert.Equal(string.Empty, settings.Current.TsmAppDataPath);
            Assert.True(File.Exists(settings.BackupPath));
            Assert.Contains("this is not json", File.ReadAllText(settings.BackupPath));
        }

        [Fact]
        public void Settings_LockedFile_KeepsTheSettingsAlreadyLoaded()
        {
            var path = Path.Combine(_dir, "settings.json");
            var settings = new SettingsManager(path);
            settings.Current.TsmAppDataPath = @"C:\wow\AppData.lua";
            settings.Save();
            settings.Load();

            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                settings.Load();

            Assert.Equal(@"C:\wow\AppData.lua", settings.Current.TsmAppDataPath);
            Assert.False(File.Exists(settings.BackupPath));
        }

        // ---------- scan rule ----------

        /// <summary>A week of steady 1000-copper minimum buyouts.</summary>
        private static PriceStats SteadyWeek() => PriceStats.Compute(
            Enumerable.Range(0, 8).Select(i => (1_800_000_000L + i * 86_400L / 2, 1000L)).ToList())!;

        [Fact]
        public void ScanRule_SkipsAnInflatedMarketValue_WhenStatisticsAreGiven()
        {
            var scan = new ScanRule(true, 20, 5);
            // Buyout 1000 against a market value of 3000: a "67% deal", but the market value is 3x the week's median buyout
            var items = new[] { Item("inflated", 1000, market: 3000) };

            var without = AlertEvaluator.Evaluate(items, Array.Empty<WatchRule>(), scan, NoKeys);
            Assert.Single(without.Alerts);   // without history the inflation cannot be seen

            var stats = new Dictionary<(string, string), PriceStats> { [("Realm-A", "inflated")] = SteadyWeek() };
            var with = AlertEvaluator.Evaluate(items, Array.Empty<WatchRule>(), scan, NoKeys, priceStats: stats);
            Assert.Empty(with.Alerts);
            Assert.Empty(with.ActiveKeys);
        }

        [Fact]
        public void ScanRule_StillFiresForAGenuineDeal_WithStatistics()
        {
            var scan = new ScanRule(true, 20, 5);
            var items = new[] { Item("deal", 700, market: 1200) };
            var stats = new Dictionary<(string, string), PriceStats> { [("Realm-A", "deal")] = SteadyWeek() };

            var result = AlertEvaluator.Evaluate(items, Array.Empty<WatchRule>(), scan, NoKeys, priceStats: stats);

            Assert.Equal(AlertKind.Scan, Assert.Single(result.Alerts).Kind);
        }

        // ---------- model rule ----------

        [Fact]
        public void ModelRule_ItemMissingFromTheSnapshot_KeepsItsState()
        {
            var rule = new ModelRule(true, 10, 5);
            var active = new HashSet<string>
            {
                AlertEvaluator.RuleKey(AlertKind.Model, "Realm-A", "gone"),
                AlertEvaluator.RuleKey(AlertKind.Model, "Realm-A", "listed"),
            };
            // "gone" is not in this snapshot; "listed" is, but no longer predicted high enough
            var items = new[] { Item("listed", 1000) };
            var scores = new Dictionary<(string, string), double> { [("Realm-A", "listed")] = 0.01 };

            var result = AlertEvaluator.Evaluate(items, Array.Empty<WatchRule>(), new ScanRule(false, 20, 5), active, rule, scores, 24);

            Assert.Empty(result.Alerts);
            Assert.Equal(new[] { AlertEvaluator.RuleKey(AlertKind.Model, "Realm-A", "gone") }, result.ActiveKeys);

            // when it comes back still predicted high, it does not alert a second time
            var back = AlertEvaluator.Evaluate(new[] { Item("gone", 1000) }, Array.Empty<WatchRule>(), new ScanRule(false, 20, 5),
                result.ActiveKeys, rule, new Dictionary<(string, string), double> { [("Realm-A", "gone")] = 0.5 }, 24);
            Assert.Empty(back.Alerts);
        }

        // ---------- series cache ----------

        private static Dataset Snapshot(long time, params (string key, long buyout)[] rows) =>
            new("AUCTIONDB_NON_COMMODITY_DATA", "Realm-A", time, new[] { "minBuyout" },
                rows.Select(r => new DatasetRow(r.key, new[] { r.buyout })).ToList());

        [Fact]
        public void SeriesCache_GivesTheStoresResult_AndPicksUpNewSnapshots()
        {
            using var store = new HistoryStore(Path.Combine(_dir, "cache.db"));
            const long t0 = 1_800_000_000;
            for (int i = 0; i < 5; i++)
                store.InsertDatasetValues(new List<Dataset> { Snapshot(t0 + i * 3600, ("1", 100 + i), ("2", 200 + i)) });
            var cache = new SeriesCache(store);

            var first = cache.Query("Realm-A", "minBuyout", t0);
            Assert.Equal(store.QueryFieldForScope("Realm-A", "minBuyout", t0), first);

            store.InsertDatasetValues(new List<Dataset> { Snapshot(t0 + 5 * 3600, ("1", 150), ("3", 300)) });
            var second = cache.Query("Realm-A", "minBuyout", t0 + 3600);

            Assert.Equal(store.QueryFieldForScope("Realm-A", "minBuyout", t0 + 3600), second);
            Assert.Equal(2, cache.StoreReads);
        }

        [Fact]
        public void SeriesCache_QueryReachingFurtherBack_ReadsTheStoreAgain_AndPruneForgets()
        {
            using var store = new HistoryStore(Path.Combine(_dir, "cache2.db"));
            const long t0 = 1_800_000_000;
            for (int i = 0; i < 4; i++)
                store.InsertDatasetValues(new List<Dataset> { Snapshot(t0 + i * 86_400, ("1", 100 + i)) });
            var cache = new SeriesCache(store);

            Assert.Equal(2, cache.Query("Realm-A", "minBuyout", t0 + 2 * 86_400)["1"].Count);
            Assert.Equal(4, cache.Query("Realm-A", "minBuyout", t0)["1"].Count);   // earlier than cached: full read

            cache.Prune(t0 + 3 * 86_400);
            Assert.Equal(store.QueryFieldForScope("Realm-A", "minBuyout", t0 + 3 * 86_400), cache.Query("Realm-A", "minBuyout", t0 + 3 * 86_400));
        }

        // ---------- collector ----------

        private static string Lua(long time, long minBuyout) =>
            "select(2, ...).LoadData(\"APP_INFO\",\"Global\",[[return {version=\"1\",lastSync=5}]]) --<A>\n" +
            $"select(2, ...).LoadData(\"AUCTIONDB_NON_COMMODITY_DATA\",\"Normal-Horde\",[[return {{downloadTime={time},fields={{\"itemString\",\"minBuyout\",\"numAuctions\"}},data={{{{15510,{Base36Of(minBuyout)},26}}}}}}]]) --<X>\n";

        private static string Base36Of(long value)
        {
            const string digits = "0123456789abcdefghijklmnopqrstuvwxyz";
            var s = string.Empty;
            do { s = digits[(int)(value % 36)] + s; value /= 36; } while (value > 0);
            return s;
        }

        [Fact]
        public void Collector_Reconfigure_SwitchesToTheNewFile()
        {
            var a = Path.Combine(_dir, "a.lua");
            var b = Path.Combine(_dir, "b.lua");
            File.WriteAllText(a, Lua(1_796_746_705, 100));
            File.WriteAllText(b, Lua(1_796_746_705, 100));   // same timestamps: only a reset signature collects it again
            using var store = new HistoryStore(Path.Combine(_dir, "col.db"));
            var collector = new SnapshotCollector(a, store, NullLogger.Instance);

            Assert.True(collector.CollectIfChanged());
            Assert.False(collector.CollectIfChanged());

            File.WriteAllText(b, Lua(1_796_750_305, 200));
            collector.Reconfigure(b);
            Assert.Equal(b, collector.File);
            Assert.True(collector.CollectIfChanged());
            Assert.Contains(store.QueryHistory("Normal-Horde", "15510", "minBuyout", 0), p => p.value == 200);
        }

        /// <summary>Collects one snapshot (buyout 1000, market value 3000 = a "67% deal", 20 region sales/day) with the scan rule on.</summary>
        private IReadOnlyList<AlertRecord> CollectInflatedSnapshot(string name, bool withHistory)
        {
            var file = Path.Combine(_dir, name + ".lua");
            using var store = new HistoryStore(Path.Combine(_dir, name + ".db"));
            store.SaveScanRule(new ScanRule(true, 20, 5));
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (withHistory)   // a week of steady 1000-copper buyouts: the 3000 market value is 3x the median, i.e. inflated
                for (int i = 0; i < 8; i++)
                    store.InsertDatasetValues(new List<Dataset> { new("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", now - 7 * 86_400 + i * 72_000,
                        new[] { "minBuyout" }, new List<DatasetRow> { new("15510", new[] { 1000L }) }) });
            File.WriteAllText(file,
                "select(2, ...).LoadData(\"AUCTIONDB_NON_COMMODITY_DATA\",\"Normal-Horde\",[[return {" +
                $"downloadTime={now},fields={{\"itemString\",\"minBuyout\",\"marketValue\",\"numAuctions\"}},data={{{{15510,{Base36Of(1000)},{Base36Of(3000)},{Base36Of(30)}}}}}" +
                "}]]) --<X>\n" +
                "select(2, ...).LoadData(\"AUCTIONDB_REGION_STAT\",\"Forever-EU\",[[return {" +
                $"downloadTime={now},fields={{\"itemString\",\"regionSoldPerDay\"}},data={{{{15510,{Base36Of(20_000)}}}}}" +
                "}]]) --<R>\n");

            var collector = new SnapshotCollector(file, store, NullLogger.Instance);
            Assert.True(collector.CollectIfChanged());
            return store.GetAlerts(10, false);
        }

        [Fact]
        public void Collector_ScanRule_UsesHistory_AndSkipsAnInflatedItem()
        {
            // control: without history the inflation cannot be seen and the "deal" alerts
            Assert.Equal(AlertKind.Scan, Assert.Single(CollectInflatedSnapshot("nohistory", withHistory: false)).Kind);
            // with a week of history it is recognised and skipped, as the Analysis tab's "Hide flagged" does
            Assert.Empty(CollectInflatedSnapshot("history", withHistory: true));
        }

        // ---------- viewer ----------

        private sealed class Probe : ICollectorProbe
        {
            public bool Running;
            public bool IsRunning() => Running;
        }

        private sealed class Names : IItemNameProvider
        {
            private readonly Dictionary<string, string> _names;
            public Names(Dictionary<string, string> names) { _names = names; }
            public bool TryGetName(string itemKey, out string name) => _names.TryGetValue(itemKey, out name!);
        }

        private static List<ItemRow> NamedRows()
        {
            var names = new Names(new Dictionary<string, string>
            {
                ["1"] = "Iron Sword", ["2"] = "Iron Ore", ["3"] = "Copper Ore", ["4"] = "Irony", ["5"] = "Silk Cloth",
            });
            return new[] { ("1", 500L), ("2", 40L), ("3", 30L), ("4", 999L), ("5", 70L) }
                .Select(x =>
                {
                    var row = new ItemRow(x.Item1, new Dictionary<string, long?> { ["minBuyout"] = x.Item2 }) { Scope = "Realm-A" };
                    row.SetItemNameProvider(names);
                    return row;
                }).ToList();
        }

        private static LoadResult Result(List<ItemRow> rows, long time = 1_796_746_705) =>
            new(new ParseResult(new List<Dataset>
            {
                new("AUCTIONDB_NON_COMMODITY_DATA", "Realm-A", time, new[] { "minBuyout" }, new List<DatasetRow>()),
            }, 0), rows);

        private string DataFile()
        {
            var f = Path.Combine(_dir, "AppData.lua");
            File.WriteAllText(f, "x");
            return f;
        }

        [Fact]
        public async Task Search_TypingMore_GivesTheSameRowsAsAFreshSearch()
        {
            var loader = new FakeLoader { Handler = _ => Task.FromResult(Result(NamedRows())) };
            var vm = new MainViewModel(loader, new FakeDialogs(), null, collectorProbe: new Probe());
            await vm.LoadAsync(DataFile(), true);
            vm.SortBy("MinBuyout");

            foreach (var text in new[] { "i", "ir", "iro", "iron" })
            {
                vm.SearchText = text;
                vm.ApplyFilter();
            }

            var fresh = new MainViewModel(loader, new FakeDialogs(), null, collectorProbe: new Probe());
            await fresh.LoadAsync(DataFile(), true);
            fresh.SortBy("MinBuyout");
            fresh.SearchText = "iron";
            fresh.ApplyFilter();

            Assert.Equal(fresh.FilteredItems.Select(i => i.ItemKey), vm.FilteredItems.Select(i => i.ItemKey));
            Assert.Equal(new[] { "2", "1", "4" }, vm.FilteredItems.Select(i => i.ItemKey));

            vm.SearchText = "ore";       // not a continuation: everything is searched again
            vm.ApplyFilter();
            Assert.Equal(new[] { "3", "2" }, vm.FilteredItems.Select(i => i.ItemKey));
        }

        [Fact]
        public async Task CheckForMissedChanges_ReloadsWhenTheFileChangedWithoutAnEvent()
        {
            var loader = new FakeLoader { Handler = _ => Task.FromResult(Result(NamedRows())) };
            var vm = new MainViewModel(loader, new FakeDialogs(), null, collectorProbe: new Probe());
            var file = DataFile();
            await vm.LoadAsync(file, true);
            Assert.Equal(1, loader.Calls);

            vm.CheckForMissedChanges();
            Assert.Equal(1, loader.Calls);               // unchanged: no reload

            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(5));
            vm.CheckForMissedChanges();
            Assert.Equal(2, loader.Calls);
        }

        [Fact]
        public async Task Viewer_RaisesAlerts_OnlyWhenNoCollectorIsRunning()
        {
            using var store = new HistoryStore(Path.Combine(_dir, "viewer.db"));
            store.UpsertWatch(new WatchRule("Realm-A", "1", 1000, null, true));   // Iron Sword at 500 is below 1000
            var probe = new Probe { Running = true };
            var loader = new FakeLoader { Handler = _ => Task.FromResult(Result(NamedRows())) };
            var vm = new MainViewModel(loader, new FakeDialogs(), store, collectorProbe: probe);

            await vm.LoadAsync(DataFile(), true);
            Assert.Empty(store.GetAlerts(10, false));    // the collector's job

            probe.Running = false;
            loader.Handler = _ => Task.FromResult(Result(NamedRows(), time: 1_796_750_305));
            await vm.LoadAsync(DataFile(), true);
            var alert = Assert.Single(store.GetAlerts(10, false));
            Assert.Equal(AlertKind.Below, alert.Kind);
            Assert.Contains("Iron Sword", alert.Message);
            Assert.Equal(1, vm.Alerts.UnreadCount);

            await vm.LoadAsync(DataFile(), true);        // the same snapshot again: not re-checked, no new alert
            Assert.Single(store.GetAlerts(10, false));
        }

        [Fact]
        public async Task Analysis_PicksUpANewModelFile_WithoutNewData()
        {
            using var store = new HistoryStore(Path.Combine(_dir, "model.db"));
            var modelPath = Path.Combine(_dir, "model.json");
            var vm = new AnalysisViewModel(store, modelPath: modelPath);
            await vm.UpdateAsync(NamedRows(), "Realm-A");
            Assert.False(vm.HasModel);

            await vm.RefreshIfModelChanged();            // nothing changed
            Assert.False(vm.HasModel);

            new TreeModel { FeatureNames = TrainingFeatures.Names.ToArray(), HorizonHours = 24, TrainedUtc = DateTime.UtcNow }.Save(modelPath);
            await vm.RefreshIfModelChanged();
            Assert.True(vm.HasModel);
            Assert.Contains("24h", vm.ModelInfo);
        }
    }
}

namespace AnotherViewer.Tests
{
    public class TrainingDiagnosticsTests
    {
        [Fact]
        public void SparseShare_HourlyHistory_IsZero() =>
            Assert.Equal(0, AnotherViewer.Core.Training.TrainingDiagnostics.SparseShare(Enumerable.Range(0, 100).Select(i => 1_800_000_000L + i * 3600L)));

        [Fact]
        public void SparseShare_ThinnedFirstHalf_IsAboutHalf()
        {
            const long t0 = 1_800_000_000;
            var daily = Enumerable.Range(0, 7).Select(i => t0 + i * 86_400L);                      // 6 daily gaps
            var hourly = Enumerable.Range(1, 144).Select(i => t0 + 6 * 86_400L + i * 3600L);        // then 6 days hourly
            double share = AnotherViewer.Core.Training.TrainingDiagnostics.SparseShare(daily.Concat(hourly));
            Assert.InRange(share, 0.45, 0.55);
        }

        [Fact]
        public void SparseShare_TooFewPoints_IsZero() =>
            Assert.Equal(0, AnotherViewer.Core.Training.TrainingDiagnostics.SparseShare(new[] { 5L }));
    }
}
