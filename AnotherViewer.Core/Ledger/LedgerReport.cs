using System.Globalization;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.Ledger
{
    public enum LedgerSourceFilter { All, Auction, Vendor, Other }

    /// <param name="From">Only records at or after this time; null = all.</param>
    /// <param name="Character">Only this character's records; null = all.</param>
    public sealed record LedgerFilter(DateTimeOffset? From, LedgerSourceFilter Source, string? Character, string Search);

    /// <summary>One item over the chosen period. Averages, sell-through, last sale and the craft estimate are null when they cannot be computed.</summary>
    public sealed record LedgerItemRow(string ItemKey, string Name, int Sold, long Revenue, int Bought, long Spend, long NetCash,
        long? AvgSell, long? AvgBuy, double? SellThroughPercent, DateTimeOffset? LastSale, string Sources, long? EstCraftProfit);

    /// <summary>Gold income and expenses outside item trades; repair bills are their own total (not in <c>OtherExpense</c>).</summary>
    public sealed record LedgerTotals(long Revenue, long Spend, long NetCash, long OtherIncome, long OtherExpense, long RepairBills);

    public static class LedgerReport
    {
        private const string MoneyTransfer = "Money Transfer";
        private const string RepairBill = "Repair Bill";

        private sealed class Acc
        {
            public int Sold, Bought, AuctionSold, Expired;
            public long Revenue, Spend, LastSale;
            public bool AnySale;
            public SortedSet<string> Sources = new(StringComparer.Ordinal);
        }

        /// <summary>
        /// Builds the per-item rows and the totals. Records whose other party is one of the user's own characters are left out
        /// everywhere; a record counts when its player is a character of the selected realm-faction or not a known character.
        /// Prices are already after the auction house cut. Rows are sorted by net cash, highest first.
        /// </summary>
        public static (IReadOnlyList<LedgerItemRow> Rows, LedgerTotals Totals) Build(
            IReadOnlyList<LedgerRecord> records, IReadOnlySet<string> ownCharacters, IReadOnlySet<string> factionCharacters,
            LedgerFilter filter, Func<string, string> nameOf, IReadOnlyDictionary<int, long>? craftCostPerItem)
        {
            long from = filter.From?.ToUnixTimeSeconds() ?? long.MinValue;
            var items = new Dictionary<string, Acc>(StringComparer.Ordinal);
            long otherIncome = 0, otherExpense = 0, repairs = 0;

            foreach (var r in records)
            {
                if (r.Time < from)
                    continue;
                if (ownCharacters.Contains(r.OtherPlayer))
                    continue;   // between the user's own characters: neither income nor spend
                if (!factionCharacters.Contains(r.Player) && ownCharacters.Contains(r.Player))
                    continue;   // a character of another faction
                if (filter.Character != null && r.Player != filter.Character)
                    continue;

                if (r.Kind == LedgerKind.Income)
                    otherIncome += r.Price;
                else if (r.Kind == LedgerKind.Expense)
                {
                    if (r.Source == RepairBill) repairs += r.Price;
                    else otherExpense += r.Price;
                }
                else
                {
                    if (!ItemKeys.TryGetItemId(r.ItemString, out int id))
                        continue;
                    if (!MatchesSource(r, filter.Source))
                        continue;
                    string key = id.ToString(CultureInfo.InvariantCulture);
                    if (!items.TryGetValue(key, out var a))
                        items[key] = a = new Acc();
                    switch (r.Kind)
                    {
                        case LedgerKind.Sale:
                            a.Sold += r.Quantity;
                            a.Revenue += r.Quantity * r.Price;
                            a.AnySale = true;
                            a.LastSale = Math.Max(a.LastSale, r.Time);
                            a.Sources.Add(r.Source);
                            if (r.Source == "Auction")
                                a.AuctionSold += r.Quantity;
                            break;
                        case LedgerKind.Buy:
                            a.Bought += r.Quantity;
                            a.Spend += r.Quantity * r.Price;
                            break;
                        default:   // expired, cancelled
                            a.Expired += r.Quantity;
                            break;
                    }
                }
            }

            string search = filter.Search.Trim();
            var rows = new List<LedgerItemRow>();
            foreach (var (key, a) in items)
            {
                string name = nameOf(key);
                if (search.Length > 0 && !name.Contains(search, StringComparison.OrdinalIgnoreCase) && !key.Contains(search, StringComparison.Ordinal))
                    continue;

                long? avgSell = a.Sold > 0 ? (long)Math.Round(a.Revenue / (double)a.Sold) : null;
                long? avgBuy = a.Bought > 0 ? (long)Math.Round(a.Spend / (double)a.Bought) : null;
                int attempted = a.AuctionSold + a.Expired;
                double? sellThrough = attempted > 0 ? a.AuctionSold * 100.0 / attempted : null;
                long? estimate = null;
                if (a.Sold > 0 && avgSell.HasValue && craftCostPerItem != null
                    && int.TryParse(key, out int id) && craftCostPerItem.TryGetValue(id, out long cost))
                    estimate = a.Sold * (avgSell.Value - cost);

                rows.Add(new LedgerItemRow(key, name, a.Sold, a.Revenue, a.Bought, a.Spend, a.Revenue - a.Spend, avgSell, avgBuy,
                    sellThrough, a.AnySale ? DateTimeOffset.FromUnixTimeSeconds(a.LastSale) : null,
                    string.Join(", ", a.Sources), estimate));
            }

            rows.Sort((x, y) => y.NetCash != x.NetCash ? y.NetCash.CompareTo(x.NetCash) : string.CompareOrdinal(x.Name, y.Name));
            long revenue = rows.Sum(r => r.Revenue), spend = rows.Sum(r => r.Spend);
            return (rows, new LedgerTotals(revenue, spend, revenue - spend, otherIncome, otherExpense, repairs));
        }

        // expired and cancelled auctions are auction activity; vendor and other sources never have them
        private static bool MatchesSource(LedgerRecord r, LedgerSourceFilter filter)
        {
            if (filter == LedgerSourceFilter.All)
                return true;
            string source = r.Kind is LedgerKind.Expired or LedgerKind.Cancelled ? "Auction" : r.Source;
            return filter switch
            {
                LedgerSourceFilter.Auction => source == "Auction",
                LedgerSourceFilter.Vendor => source == "Vendor",
                _ => source != "Auction" && source != "Vendor",
            };
        }

        /// <summary>
        /// Per product item id, the lowest complete material cost per product item at min buyout (the cheapest recipe wins).
        /// Products without a complete recipe, or without a value on the realm, are absent.
        /// </summary>
        public static IReadOnlyDictionary<int, long> CheapestCraftCost(IReadOnlyList<Recipe> recipes, IReadOnlyList<ItemRow> realmItems)
        {
            var result = new Dictionary<int, long>();
            if (recipes.Count == 0 || realmItems.Count == 0)
                return result;
            var scope = realmItems[0].Scope;
            var run = CraftingEngine.Compute(recipes, realmItems, scope, MaterialPriceBasis.MinBuyout, null, DateTimeOffset.UtcNow);
            foreach (var r in run.Results)
            {
                if (r.Incomplete || r.Cost is not long cost || r.Recipe.ProductCount <= 0)
                    continue;
                long perItem = (long)Math.Round(cost / (double)r.Recipe.ProductCount);
                int id = r.Recipe.ProductItemId;
                if (!result.TryGetValue(id, out long best) || perItem < best)
                    result[id] = perItem;
            }
            return result;
        }
    }
}
