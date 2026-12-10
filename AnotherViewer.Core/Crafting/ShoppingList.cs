using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Ledger;

namespace AnotherViewer.Core.Crafting
{
    /// <summary>One craft planned by the shopping list: the recipe and how many times to craft it.</summary>
    public sealed record CraftStep(Recipe Recipe, int Crafts);

    /// <summary>
    /// A material to buy: how many are needed, how many are owned, how many to buy, the unit buy price and the line cost.
    /// A price or cost of null means the item has no usable price (the line costs nothing when nothing is to be bought).
    /// </summary>
    public sealed record BuyLine(int ItemId, string Name, int Needed, int Owned, int ToBuy, long? UnitPrice, long? LineCost);

    /// <summary>What to craft first (ingredients before the things made from them) and what to buy; <see cref="Total"/> is null when <see cref="Incomplete"/>.</summary>
    public sealed record ShoppingPlan(IReadOnlyList<CraftStep> CraftFirst, IReadOnlyList<BuyLine> Buy, long? Total, bool Incomplete);

    /// <summary>Expands a list of crafts into intermediates to craft and materials to buy, minus what the user owns.</summary>
    public static class ShoppingList
    {
        private static readonly string[] OwnedLocations = { "Bags", "Bank", "Mail" };

        public static ShoppingPlan Build(IEnumerable<ShoppingEntry> entries, IReadOnlyList<Recipe> recipes, CraftPlanner planner,
            IReadOnlyDictionary<int, int> owned, Func<int, string> nameOf)
        {
            var bySpell = new Dictionary<int, Recipe>();
            foreach (var r in recipes)
                bySpell.TryAdd(r.SpellId, r);

            var need = new Dictionary<int, long>();
            void Add(int item, long n) => need[item] = (need.TryGetValue(item, out var have) ? have : 0) + n;

            foreach (var e in entries)
            {
                if (e.Crafts <= 0 || !bySpell.TryGetValue(e.SpellId, out var recipe))
                    continue;
                foreach (var m in recipe.Materials)
                    Add(m.ItemId, (long)m.Count * e.Crafts);
            }

            // Crafted intermediates in an order where every consumer comes before what it is made from, so an item's
            // total need is known when it is reached
            var order = new List<int>();
            var seen = new HashSet<int>();
            void Visit(int item)
            {
                if (!seen.Add(item))
                    return;
                var via = planner.CostOf(item) is { Crafted: true, Via: { } v } ? v : null;
                if (via != null)
                    foreach (var m in via.Materials)
                        Visit(m.ItemId);
                order.Add(item);   // post-order: ingredients first
            }
            foreach (var item in need.Keys.ToList())
                Visit(item);
            order.Reverse();

            var steps = new List<CraftStep>();
            foreach (var item in order)
            {
                if (!need.TryGetValue(item, out long needed) || planner.CostOf(item) is not { Crafted: true, Via: { } via })
                    continue;
                long stillNeeded = Math.Max(0, needed - OwnedOf(owned, item));
                long crafts = (stillNeeded + via.ProductCount - 1) / via.ProductCount;
                if (crafts <= 0)
                    continue;
                steps.Add(new CraftStep(via, (int)Math.Min(crafts, int.MaxValue)));
                foreach (var m in via.Materials)
                    Add(m.ItemId, (long)m.Count * crafts);
            }
            steps.Reverse();   // ingredients first

            var buy = new List<BuyLine>();
            long total = 0;
            bool incomplete = false;
            foreach (var (item, needed) in need.OrderBy(kv => nameOf(kv.Key), StringComparer.CurrentCultureIgnoreCase))
            {
                if (planner.CostOf(item).Crafted)
                    continue;
                int have = OwnedOf(owned, item);
                long toBuy = Math.Max(0, needed - have);
                long? unit = planner.CostOf(item).Buy;
                long? line = toBuy == 0 ? 0 : unit.HasValue ? unit.Value * toBuy : null;
                if (line == null) incomplete = true; else total += line.Value;
                buy.Add(new BuyLine(item, nameOf(item), (int)Math.Min(needed, int.MaxValue), have, (int)Math.Min(toBuy, int.MaxValue), unit, line));
            }
            return new ShoppingPlan(steps, buy, incomplete ? null : total, incomplete);
        }

        private static int OwnedOf(IReadOnlyDictionary<int, int> owned, int item) => owned.TryGetValue(item, out var n) ? n : 0;

        private static void SplitScope(string scope, out string realm, out string faction)
        {
            int dash = scope.LastIndexOf('-');
            realm = dash > 0 ? scope.Substring(0, dash) : scope;
            faction = dash > 0 ? scope.Substring(dash + 1) : string.Empty;
        }

        /// <summary>Items in bags, bank and mail of the scope's characters (same realm and faction); auction listings do not count.</summary>
        public static IReadOnlyDictionary<int, int> Owned(TsmSavedData? data, string scope)
        {
            var result = new Dictionary<int, int>();
            if (data == null)
                return result;
            SplitScope(scope, out var realm, out var faction);
            foreach (var c in data.Characters.Where(c => c.Realm == realm && c.Faction == faction))
                foreach (var location in OwnedLocations)
                {
                    if (!c.Inventory.TryGetValue(location, out var items))
                        continue;
                    foreach (var (key, count) in items)
                        if (ItemKeys.TryGetItemId(key, out int id) && id > 0)
                            result[id] = (int)Math.Min((long)(result.TryGetValue(id, out var have) ? have : 0) + count, int.MaxValue);
                }
            return result;
        }

        /// <summary>Spell ids a character of the scope's realm and faction knows (TSM's crafts table).</summary>
        public static IReadOnlySet<int> KnownSpellIds(TsmSavedData? data, string scope)
        {
            SplitScope(scope, out var realm, out var faction);
            return data != null && data.KnownRecipes.TryGetValue($"{faction} - {realm}", out var known)
                ? known.Keys.ToHashSet() : new HashSet<int>();
        }
    }
}
