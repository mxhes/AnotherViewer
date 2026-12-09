using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class AlertEvaluatorTests
    {
        private static readonly ScanRule ScanOff = new(false, 20, 5);
        private static readonly IReadOnlySet<string> NoKeys = new HashSet<string>();

        private static ItemRow Item(string key, long? buyout, string scope = "Realm-A", long? market = null, long? sold = null, long? auctions = 10)
        {
            var v = new Dictionary<string, long?> { ["minBuyout"] = buyout, ["marketValue"] = market, ["regionSoldPerDay"] = sold, ["numAuctions"] = auctions };
            return new ItemRow(key, v) { Scope = scope };
        }

        private static WatchRule Below(string key, long below, string scope = "Realm-A", bool enabled = true) => new(scope, key, below, null, enabled);

        private static EvaluationResult Eval(IReadOnlyList<ItemRow> items, IReadOnlyList<WatchRule> watches, IReadOnlySet<string>? active = null, ScanRule? scan = null) =>
            AlertEvaluator.Evaluate(items, watches, scan ?? ScanOff, active ?? NoKeys);

        [Fact]
        public void Below_FiresOnce_ThenQuiet_ThenRearmsAfterClearing()
        {
            var watch = new[] { Below("1", 1000) };

            var first = Eval(new[] { Item("1", 900) }, watch);
            Assert.Single(first.Alerts);
            Assert.Equal(AlertKind.Below, first.Alerts[0].Kind);
            Assert.Equal(900, first.Alerts[0].Value);
            Assert.Equal(AlertEvaluator.RuleKey(AlertKind.Below, "Realm-A", "1"), Assert.Single(first.ActiveKeys));

            var second = Eval(new[] { Item("1", 800) }, watch, first.ActiveKeys);
            Assert.Empty(second.Alerts);
            Assert.Single(second.ActiveKeys);

            var cleared = Eval(new[] { Item("1", 1500) }, watch, second.ActiveKeys);
            Assert.Empty(cleared.Alerts);
            Assert.Empty(cleared.ActiveKeys);

            var again = Eval(new[] { Item("1", 700) }, watch, cleared.ActiveKeys);
            Assert.Single(again.Alerts);
        }

        [Fact]
        public void Above_Fires_AndNotAtTheThreshold()
        {
            var watch = new[] { new WatchRule("Realm-A", "1", null, 5000, true) };
            Assert.Empty(Eval(new[] { Item("1", 5000) }, watch).Alerts);
            var result = Eval(new[] { Item("1", 5001) }, watch);
            Assert.Equal(AlertKind.Above, Assert.Single(result.Alerts).Kind);
        }

        [Fact]
        public void ZeroOrNullMinBuyout_NeverTriggersBelow_AndKeepsState()
        {
            var watch = new[] { Below("1", 1000) };
            Assert.Empty(Eval(new[] { Item("1", 0) }, watch).Alerts);
            Assert.Empty(Eval(new[] { Item("1", null) }, watch).Alerts);

            var active = new HashSet<string> { AlertEvaluator.RuleKey(AlertKind.Below, "Realm-A", "1") };
            var noAuctions = Eval(new[] { Item("1", 0) }, watch, active);
            Assert.Single(noAuctions.ActiveKeys);   // "no auctions" is missing data, not a price: the rule stays armed-off
        }

        [Fact]
        public void ItemMissingFromSnapshot_KeepsStateAndDoesNotRefire()
        {
            var watch = new[] { Below("1", 1000) };
            var fired = Eval(new[] { Item("1", 900) }, watch);
            Assert.Single(fired.Alerts);

            var absent = Eval(new[] { Item("2", 5) }, watch, fired.ActiveKeys);
            Assert.Empty(absent.Alerts);
            Assert.Equal(fired.ActiveKeys, absent.ActiveKeys);

            var back = Eval(new[] { Item("1", 850) }, watch, absent.ActiveKeys);
            Assert.Empty(back.Alerts);
        }

        [Fact]
        public void VariantKey_WatchMatchesExactKeyOnly()
        {
            var watch = new[] { Below("100", 1000) };
            Assert.Empty(Eval(new[] { Item("i:100::i1", 10) }, watch).Alerts);

            var variantWatch = new[] { Below("i:100::i1", 1000) };
            Assert.Single(Eval(new[] { Item("i:100::i1", 10), Item("100", 10) }, variantWatch).Alerts);
        }

        [Fact]
        public void DisabledWatch_NeverFires_AndKeyRemoved()
        {
            var key = AlertEvaluator.RuleKey(AlertKind.Below, "Realm-A", "1");
            var result = Eval(new[] { Item("1", 10) }, new[] { Below("1", 1000, enabled: false) }, new HashSet<string> { key });
            Assert.Empty(result.Alerts);
            Assert.Empty(result.ActiveKeys);
        }

        [Fact]
        public void RemovedWatchOrBound_PrunesItsKeys()
        {
            var below = AlertEvaluator.RuleKey(AlertKind.Below, "Realm-A", "1");
            var above = AlertEvaluator.RuleKey(AlertKind.Above, "Realm-A", "1");
            var stale = new HashSet<string> { below, above, "below|Realm-A|gone" };

            // the watch still exists but only has a "below" bound
            var result = Eval(new[] { Item("1", 500) }, new[] { Below("1", 1000) }, stale);
            Assert.Empty(result.Alerts);
            Assert.Equal(new[] { below }, result.ActiveKeys);
        }

        [Fact]
        public void ScanRule_FiresForGoodDeal_SkipsThinMarket()
        {
            var scan = new ScanRule(true, 20, 5);
            var good = Item("good", 700000, market: 1000000, sold: 10000);                  // 30% deal, 10/day
            var thin = Item("thin", 700000, market: 1000000, sold: 10000, auctions: 1);     // thin market
            var slow = Item("slow", 700000, market: 1000000, sold: 1000);                   // 1/day < 5
            var meh = Item("meh", 950000, market: 1000000, sold: 10000);                    // 5% deal

            var result = Eval(new[] { good, thin, slow, meh }, new List<WatchRule>(), null, scan);

            var alert = Assert.Single(result.Alerts);
            Assert.Equal("good", alert.ItemKey);
            Assert.Equal(AlertKind.Scan, alert.Kind);
            Assert.Equal(700000, alert.Value);
            Assert.Equal(new[] { AlertEvaluator.RuleKey(AlertKind.Scan, "Realm-A", "good") }, result.ActiveKeys);

            // second pass: no repeat
            Assert.Empty(Eval(new[] { good }, new List<WatchRule>(), result.ActiveKeys, scan).Alerts);
        }

        [Fact]
        public void ScanRule_MissingRegionData_KeepsStateAndDoesNotRefire()
        {
            var scan = new ScanRule(true, 20, 5);
            var full = Item("good", 700000, market: 1000000, sold: 10000);
            var first = Eval(new[] { full }, new List<WatchRule>(), null, scan);
            Assert.Single(first.Alerts);

            var partial = Item("good", 700000, market: 1000000, sold: null);      // snapshot without region stats
            var during = Eval(new[] { partial }, new List<WatchRule>(), first.ActiveKeys, scan);
            Assert.Empty(during.Alerts);
            Assert.Equal(first.ActiveKeys, during.ActiveKeys);

            Assert.Empty(Eval(new[] { full }, new List<WatchRule>(), during.ActiveKeys, scan).Alerts);
        }

        [Fact]
        public void ScanRule_Disabled_DoesNothing_AndClearsItsKeys()
        {
            var stale = new HashSet<string> { AlertEvaluator.RuleKey(AlertKind.Scan, "Realm-A", "good") };
            var result = Eval(new[] { Item("good", 700000, market: 1000000, sold: 10000) }, new List<WatchRule>(), stale, ScanOff);
            Assert.Empty(result.Alerts);
            Assert.Empty(result.ActiveKeys);
        }

        [Fact]
        public void ScopeIsolation_SameKeyDifferentScope()
        {
            var watch = new[] { Below("1", 1000, scope: "Realm-A") };
            var result = Eval(new[] { Item("1", 10, scope: "Realm-B") }, watch);
            Assert.Empty(result.Alerts);
        }

        [Fact]
        public void BothNullPrices_NoAlert()
        {
            var result = Eval(new[] { Item("1", 10) }, new[] { new WatchRule("Realm-A", "1", null, null, true) });
            Assert.Empty(result.Alerts);
            Assert.Empty(result.ActiveKeys);
        }

        [Fact]
        public void Message_NamesTheItemAndPrices()
        {
            var row = Item("1", 125000);
            row.SetItemNameProvider(new FixedName("Iron Sword"));
            var alert = Assert.Single(Eval(new[] { row }, new[] { Below("1", 150000) }).Alerts);
            Assert.Contains("Iron Sword", alert.Message);
            Assert.Contains(PriceFormatter.Format(125000), alert.Message);
            Assert.Contains(PriceFormatter.Format(150000), alert.Message);
        }

        private sealed class FixedName : IItemNameProvider
        {
            private readonly string _n; public FixedName(string n) { _n = n; }
            public bool TryGetName(string itemKey, out string name) { name = _n; return true; }
        }
    }
}
