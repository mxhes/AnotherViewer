using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.Training;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class ModelAlertTests : IDisposable
    {
        private static readonly ScanRule ScanOff = new(false, 20, 5);
        private static readonly IReadOnlySet<string> NoKeys = new HashSet<string>();
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsmv_modelalert_" + Guid.NewGuid().ToString("N"));

        public ModelAlertTests() { Directory.CreateDirectory(_dir); }

        public void Dispose()
        {
            SQLiteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch { }
        }

        private static ItemRow Item(string key, long buyout = 1000, string scope = "Realm-A") =>
            new(key, new Dictionary<string, long?> { ["minBuyout"] = buyout }) { Scope = scope };

        private static IReadOnlyDictionary<(string, string), double> Scores(params (string key, double score)[] s) =>
            s.ToDictionary(x => ("Realm-A", x.key), x => x.score);

        private static EvaluationResult Eval(IReadOnlyList<ItemRow> items, ModelRule rule,
            IReadOnlyDictionary<(string, string), double>? scores, IReadOnlySet<string>? active = null,
            IReadOnlyList<WatchRule>? watches = null) =>
            AlertEvaluator.Evaluate(items, watches ?? Array.Empty<WatchRule>(), ScanOff, active ?? NoKeys, rule, scores, 24);

        [Fact]
        public void Fires_WhenThePredictionReachesTheMinimum_Once()
        {
            var rule = new ModelRule(true, 20, 5);
            var items = new[] { Item("1"), Item("2") };

            var first = Eval(items, rule, Scores(("1", 0.25), ("2", 0.10)));
            var alert = Assert.Single(first.Alerts);
            Assert.Equal(AlertKind.Model, alert.Kind);
            Assert.Equal("1", alert.ItemKey);
            Assert.Equal(1000, alert.Value);
            Assert.Contains("+25%", alert.Message);
            Assert.Contains("after 24h", alert.Message);

            var again = Eval(items, rule, Scores(("1", 0.30), ("2", 0.10)), first.ActiveKeys);
            Assert.Empty(again.Alerts);                                   // still a pick: no repeat

            var dropped = Eval(items, rule, Scores(("1", 0.05), ("2", 0.10)), again.ActiveKeys);
            Assert.Empty(dropped.ActiveKeys);                              // re-armed
            Assert.Single(Eval(items, rule, Scores(("1", 0.25)), dropped.ActiveKeys).Alerts);
        }

        [Fact]
        public void AtMostMaxPerSnapshot_NewAlerts_BestFirst_TheRestWaitTheirTurn()
        {
            var rule = new ModelRule(true, 10, 3);
            var items = Enumerable.Range(1, 8).Select(i => Item(i.ToString())).ToArray();
            var scores = Scores(Enumerable.Range(1, 8).Select(i => (i.ToString(), 0.10 + i / 100.0)).ToArray());

            var first = Eval(items, rule, scores);
            Assert.Equal(new[] { "8", "7", "6" }, first.Alerts.Select(a => a.ItemKey));

            var second = Eval(items, rule, scores, first.ActiveKeys);
            Assert.Equal(new[] { "5", "4", "3" }, second.Alerts.Select(a => a.ItemKey));   // not alerted before, so not suppressed
            Assert.Equal(6, second.ActiveKeys.Count);
        }

        [Fact]
        public void ZeroMax_AlertsNothing()
        {
            var result = Eval(new[] { Item("1") }, new ModelRule(true, 10, 0), Scores(("1", 0.5)));
            Assert.Empty(result.Alerts);
            Assert.Empty(result.ActiveKeys);
        }

        [Fact]
        public void NoModelOrRuleOff_ClearsTheModelState_ButKeepsOtherRules()
        {
            var watch = new WatchRule("Realm-A", "9", 2000, null, true);
            var active = new HashSet<string>
            {
                AlertEvaluator.RuleKey(AlertKind.Model, "Realm-A", "1"),
                AlertEvaluator.RuleKey(AlertKind.Below, "Realm-A", "9"),
            };
            var items = new[] { Item("1"), Item("9", buyout: 1500) };

            var noModel = Eval(items, new ModelRule(true, 10, 5), null, active, new[] { watch });
            Assert.Equal(new[] { AlertEvaluator.RuleKey(AlertKind.Below, "Realm-A", "9") }, noModel.ActiveKeys);

            var ruleOff = Eval(items, new ModelRule(false, 10, 5), Scores(("1", 0.9)), active, new[] { watch });
            Assert.Empty(ruleOff.Alerts);
            Assert.Equal(new[] { AlertEvaluator.RuleKey(AlertKind.Below, "Realm-A", "9") }, ruleOff.ActiveKeys);
        }

        [Fact]
        public void AnItemThatIsNoLongerScored_IsNoLongerAPick()
        {
            var rule = new ModelRule(true, 10, 5);
            var first = Eval(new[] { Item("1") }, rule, Scores(("1", 0.3)));
            Assert.Single(first.ActiveKeys);
            var later = Eval(new[] { Item("1") }, rule, Scores(), first.ActiveKeys);
            Assert.Empty(later.ActiveKeys);
            Assert.Single(Eval(new[] { Item("1") }, rule, Scores(("1", 0.3)), later.ActiveKeys).Alerts);
        }

        [Fact]
        public void IgnoresScoresForItemsWithoutAPriceInTheSnapshot()
        {
            var rule = new ModelRule(true, 10, 5);
            Assert.Empty(Eval(new[] { Item("1", buyout: 0) }, rule, Scores(("1", 0.5))).Alerts);
            Assert.Empty(Eval(Array.Empty<ItemRow>(), rule, Scores(("1", 0.5))).Alerts);
        }

        [Fact]
        public void Toast_HasItsOwnTitle()
        {
            var toast = ToastPlanner.Plan(new[] { new NewAlert("s", "1", AlertKind.Model, "x", 1) }).Single();
            Assert.Contains("model", toast.Title, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Store_ModelRule_DefaultThenSaved_AndSurvivesClearAll()
        {
            using var store = new HistoryStore(Path.Combine(_dir, "a.db"));
            Assert.Equal(ModelRule.Default, store.GetModelRule());
            Assert.False(ModelRule.Default.Enabled);
            store.SaveModelRule(new ModelRule(true, 40, 3));
            Assert.Equal(new ModelRule(true, 40, 3), store.GetModelRule());
            store.ClearAll();
            Assert.Equal(new ModelRule(true, 40, 3), store.GetModelRule());
        }

        [Fact]
        public void WatchlistViewModel_LoadsAndSavesTheModelRule()
        {
            using var store = new HistoryStore(Path.Combine(_dir, "b.db"));
            var vm = new WatchlistViewModel(store);
            Assert.False(vm.ModelEnabled);
            vm.ModelEnabled = true; vm.ModelMinPercent = 35; vm.ModelMaxPerSnapshot = 7;
            Assert.Equal(new ModelRule(true, 35, 7), store.GetModelRule());

            var reopened = new WatchlistViewModel(store);
            Assert.True(reopened.ModelEnabled);
            Assert.Equal(35, reopened.ModelMinPercent);
            Assert.Equal(7, reopened.ModelMaxPerSnapshot);
            reopened.ModelMaxPerSnapshot = -4;
            Assert.Equal(0, reopened.ModelMaxPerSnapshot);
        }

        // ---- end to end through the collector ----

        /// <summary>Deal above 30% predicts +20%, otherwise -5%.</summary>
        private static TreeModel DealModel() => new()
        {
            FeatureNames = TrainingFeatures.Names.ToArray(),
            HorizonHours = 24, TrainedUtc = DateTime.UtcNow, MinAuctions = 3,
            Trees = { new TreeModel.Tree
            {
                Feature = new[] { TrainingFeatures.DealMarket }, Threshold = new[] { 0.3f },
                Left = new[] { ~0 }, Right = new[] { ~1 }, Leaf = new[] { -0.05, 0.20 },
            } }
        };

        private static string Lua(long time, string rows) =>
            "select(2, ...).LoadData(\"APP_INFO\",\"Global\",[[return {version=\"1\",lastSync=5}]]) --<A>\n" +
            $"select(2, ...).LoadData(\"AUCTIONDB_NON_COMMODITY_DATA\",\"Normal-Horde\",[[return {{downloadTime={time},fields={{\"itemString\",\"minBuyout\",\"marketValue\",\"numAuctions\"}},data={{{rows}}}}}]]) --<X>\n";

        [Fact]
        public void Collector_RaisesAModelAlert_ForAPick_AndNotForTheRest()
        {
            var file = Path.Combine(_dir, "AppData.lua");
            using var store = new HistoryStore(Path.Combine(_dir, "c.db"));
            var modelPath = Path.Combine(_dir, "model.json");
            DealModel().Save(modelPath);
            store.SaveModelRule(new ModelRule(true, 10, 5));
            // The file stores numbers in base 36: 15510 is 100 vs market 300 (1296 vs 3888 copper, a 67% deal, predicted +20%);
            // 15511 is 280 vs 300 (2880 vs 3888, a 26% deal, predicted -5%)
            File.WriteAllText(file, Lua(1796746705, "{15510,100,300,26},{15511,280,300,26}"));

            var collector = new SnapshotCollector(file, store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance) { ModelPath = modelPath };
            Assert.True(collector.CollectIfChanged());

            var alert = Assert.Single(store.GetAlerts(10, false));
            Assert.Equal(AlertKind.Model, alert.Kind);
            Assert.Contains("+20%", alert.Message);
            Assert.Equal(1296, alert.Value);

            // A later snapshot with the same pick does not alert again
            File.WriteAllText(file, Lua(1796750305, "{15510,100,300,26},{15511,280,300,26}"));
            Assert.True(collector.CollectIfChanged());
            Assert.Single(store.GetAlerts(10, false));
        }

        [Fact]
        public void Collector_WithTheRuleOnButNoModel_StaysQuietAndKeepsCollecting()
        {
            var file = Path.Combine(_dir, "AppData.lua");
            using var store = new HistoryStore(Path.Combine(_dir, "d.db"));
            store.SaveModelRule(new ModelRule(true, 10, 5));
            File.WriteAllText(file, Lua(1796746705, "{15510,100,300,26}"));

            var collector = new SnapshotCollector(file, store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)
            { ModelPath = Path.Combine(_dir, "missing.json") };
            Assert.True(collector.CollectIfChanged());
            Assert.Empty(store.GetAlerts(10, false));
            Assert.True(store.CountPoints() > 0);
        }
    }
}
