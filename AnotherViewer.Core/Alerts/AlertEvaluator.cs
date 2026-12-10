using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.Alerts
{
    /// <summary>New alerts plus the full set of rule keys that are now "active" (condition currently true).</summary>
    public sealed record EvaluationResult(IReadOnlyList<NewAlert> Alerts, IReadOnlySet<string> ActiveKeys);

    /// <summary>
    /// Decides which alerts a new snapshot produces. Edge-triggered: a rule alerts when its condition turns true and
    /// stays quiet until the condition has been false again. Pure: no I/O, no clock.
    /// </summary>
    public static class AlertEvaluator
    {
        /// <summary>"below|scope|itemKey", "above|…" or "scan|…".</summary>
        public static string RuleKey(AlertKind kind, string scope, string itemKey) =>
            $"{kind.ToString().ToLowerInvariant()}|{scope}|{itemKey}";

        /// <param name="modelScores">
        /// Predicted returns (0.1 = +10%) per (scope, item) from the saved model; null when there is no usable model, which
        /// switches the model rule off. Items without a score are not picks.
        /// </param>
        /// <param name="priceStats">
        /// 7-day minimum-buyout statistics per (scope, item), as the Analysis tab uses them. With them the scan rule skips
        /// every item the Analysis tab's "Hide flagged" hides (spikes and inflated market values, not just thin markets);
        /// without them only thin markets can be recognised.
        /// </param>
        public static EvaluationResult Evaluate(IReadOnlyList<ItemRow> items, IReadOnlyList<WatchRule> watches,
            ScanRule scan, IReadOnlySet<string> activeKeys, ModelRule? model = null,
            IReadOnlyDictionary<(string scope, string itemKey), double>? modelScores = null, int modelHorizonHours = 0,
            IReadOnlyDictionary<(string scope, string itemKey), PriceStats>? priceStats = null,
            VendorRule? vendor = null)
        {
            var active = new HashSet<string>(activeKeys, StringComparer.Ordinal);
            var alerts = new List<NewAlert>();

            // Drop state of rules that no longer exist (removed/disabled watch, cleared bound, scan switched off)
            var valid = new HashSet<string>(StringComparer.Ordinal);
            foreach (var w in watches)
            {
                if (!w.Enabled) continue;
                if (w.BelowCopper.HasValue) valid.Add(RuleKey(AlertKind.Below, w.Scope, w.ItemKey));
                if (w.AboveCopper.HasValue) valid.Add(RuleKey(AlertKind.Above, w.Scope, w.ItemKey));
            }
            bool modelOn = model is { Enabled: true } && modelScores != null;
            bool vendorOn = vendor is { Enabled: true };
            active.RemoveWhere(k =>
                k.StartsWith("vendor|", StringComparison.Ordinal) ? !vendorOn
                : k.StartsWith("scan|", StringComparison.Ordinal) ? !scan.Enabled
                : k.StartsWith("model|", StringComparison.Ordinal) ? !modelOn
                : !valid.Contains(k));

            void Apply(string key, bool condition, Func<NewAlert> create)
            {
                if (condition) { if (active.Add(key)) alerts.Add(create()); }
                else active.Remove(key);
            }

            if (watches.Count > 0)
            {
                var index = new Dictionary<(string, string), ItemRow>();
                foreach (var row in items)
                    index.TryAdd((row.Scope, row.ItemKey), row);

                foreach (var w in watches)
                {
                    if (!w.Enabled || !index.TryGetValue((w.Scope, w.ItemKey), out var row))
                        continue;                                  // missing from this snapshot: keep the state
                    if (row.MinBuyout is not long price || price <= 0)
                        continue;                                  // no auctions is missing data, never a price

                    if (w.BelowCopper is long below)
                        Apply(RuleKey(AlertKind.Below, w.Scope, w.ItemKey), price < below, () => new NewAlert(
                            w.Scope, w.ItemKey, AlertKind.Below,
                            $"{row.Name}: min buyout {PriceFormatter.Format(price)} is below {PriceFormatter.Format(below)}", price));
                    if (w.AboveCopper is long above)
                        Apply(RuleKey(AlertKind.Above, w.Scope, w.ItemKey), price > above, () => new NewAlert(
                            w.Scope, w.ItemKey, AlertKind.Above,
                            $"{row.Name}: min buyout {PriceFormatter.Format(price)} is above {PriceFormatter.Format(above)}", price));
                }
            }

            if (scan.Enabled)
            {
                foreach (var row in items)
                {
                    if (row.MinBuyout is not long price || price <= 0)
                        continue;
                    var stats = priceStats != null && priceStats.TryGetValue((row.Scope, row.ItemKey), out var s) ? s : null;
                    var a = AnalysisEngine.Analyze(row, stats);
                    if (a.DealPercent is null || a.SoldPerDay is null)
                        continue;                                  // incomplete snapshot data: keep the state, like a missing row
                    // Untrusted = thin market, spike or inflated market value: the same items "Hide flagged" hides
                    bool match = a.DealPercent >= scan.MinDealPercent
                                 && a.SoldPerDay >= scan.MinSoldPerDay
                                 && !a.IsHidden;
                    Apply(RuleKey(AlertKind.Scan, row.Scope, row.ItemKey), match, () => new NewAlert(
                        row.Scope, row.ItemKey, AlertKind.Scan,
                        $"{row.Name}: {a.DealPercent:0}% below market at {PriceFormatter.Format(price)}, about {a.SoldPerDay:0.#} sold/day", price));
                }
            }

            if (vendorOn)
            {
                foreach (var row in items)
                {
                    if (row.MinBuyout is not long price || price <= 0 || row.VendorSellPrice is not long sell || sell <= 0)
                        continue;                                  // no auctions or no vendor price is missing data: keep the state
                    long profit = sell - price;
                    Apply(RuleKey(AlertKind.Vendor, row.Scope, row.ItemKey), profit > 0 && profit >= vendor!.MinProfitCopper, () => new NewAlert(
                        row.Scope, row.ItemKey, AlertKind.Vendor,
                        $"{row.Name}: min buyout {PriceFormatter.Format(price)} is {PriceFormatter.Format(profit)} below the vendor price ({PriceFormatter.Format(sell)})", price));
                }
            }

            if (modelOn)
            {
                var index = new Dictionary<(string, string), ItemRow>();
                foreach (var row in items)
                    index.TryAdd((row.Scope, row.ItemKey), row);

                // Best predictions first; the cap only limits how many NEW alerts one snapshot may add
                var picks = modelScores!
                    .Where(kv => kv.Value * 100 >= model!.MinPredictedPercent && index.TryGetValue(kv.Key, out var r) && r.MinBuyout is > 0)
                    .OrderByDescending(kv => kv.Value);
                var keep = new HashSet<string>(StringComparer.Ordinal);
                int budget = Math.Max(0, model!.MaxPerSnapshot);
                foreach (var (key, score) in picks)
                {
                    var ruleKey = RuleKey(AlertKind.Model, key.scope, key.itemKey);
                    if (active.Contains(ruleKey))
                    {
                        keep.Add(ruleKey);
                    }
                    else if (budget > 0)
                    {
                        budget--;
                        active.Add(ruleKey);
                        keep.Add(ruleKey);
                        var row = index[key];
                        long price = row.MinBuyout!.Value;
                        string horizon = modelHorizonHours > 0 ? $" after {modelHorizonHours}h" : string.Empty;
                        alerts.Add(new NewAlert(key.scope, key.itemKey, AlertKind.Model,
                            $"{row.Name}: model predicts {score * 100:+0;-0;0}%{horizon} at {PriceFormatter.Format(price)} (a guess)", price));
                    }
                }
                // An item missing from this snapshot (or without auctions) is missing data, not a "no": keep its state,
                // as the watch and scan rules do, so it does not alert again just for coming back
                var listed = new HashSet<string>(StringComparer.Ordinal);
                foreach (var row in index.Values)
                    if (row.MinBuyout is > 0)
                        listed.Add(RuleKey(AlertKind.Model, row.Scope, row.ItemKey));
                active.RemoveWhere(k => k.StartsWith("model|", StringComparison.Ordinal) && !keep.Contains(k) && listed.Contains(k));
            }

            return new EvaluationResult(alerts, active);
        }
    }
}
