using System;
using System.Collections.Generic;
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

        public static EvaluationResult Evaluate(IReadOnlyList<ItemRow> items, IReadOnlyList<WatchRule> watches,
            ScanRule scan, IReadOnlySet<string> activeKeys)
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
            active.RemoveWhere(k => k.StartsWith("scan|", StringComparison.Ordinal) ? !scan.Enabled : !valid.Contains(k));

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
                    var a = AnalysisEngine.Analyze(row, null);
                    if (a.DealPercent is null || a.SoldPerDay is null)
                        continue;                                  // incomplete snapshot data: keep the state, like a missing row
                    bool match = a.DealPercent >= scan.MinDealPercent
                                 && a.SoldPerDay >= scan.MinSoldPerDay
                                 && !a.Flags.HasFlag(AnalysisFlags.ThinMarket);
                    Apply(RuleKey(AlertKind.Scan, row.Scope, row.ItemKey), match, () => new NewAlert(
                        row.Scope, row.ItemKey, AlertKind.Scan,
                        $"{row.Name}: {a.DealPercent:0}% below market at {PriceFormatter.Format(price)}, about {a.SoldPerDay:0.#} sold/day", price));
                }
            }

            return new EvaluationResult(alerts, active);
        }
    }
}
