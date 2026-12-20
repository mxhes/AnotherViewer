using System;
using System.Collections.Generic;

namespace AnotherViewer.Core
{
    /// <summary>
    /// The tooltip text for every grid column header: what the value is and how it is worked out. Keyed by the grid and the
    /// header text; a header with no entry for its own grid falls back to the grid-independent entry (grid "").
    /// </summary>
    public static class ColumnHelp
    {
        public const string Items = "Items", Analysis = "Analysis", Crafting = "Crafting", Materials = "Materials",
            SubMaterials = "SubMaterials", Shopping = "Shopping", Farming = "Farming", Watchlist = "Watchlist",
            Ledger = "Ledger", Locations = "Locations", Alerts = "Alerts", Overview = "Overview";

        private const string Cut = "the 5% auction house cut";
        private const string Spark = "The minimum buyout over the last 7 days of collected snapshots, as a small line chart. Hover for the range.";
        private const string Flags = "Warnings that the numbers may mislead. ThinMarket: fewer than 3 auctions or under 1 region sale a day. " +
            "Spike / Dip: the price is 2 or more standard deviations above / below its 7-day average. InflatedValue: market value is over 1.5 times the 7-day median buyout. " +
            "RegionFallback: market value was missing, so the region value was used. \"Hide flagged\" hides ThinMarket, Spike and InflatedValue.";

        private static readonly Dictionary<string, string> Tips = new(StringComparer.Ordinal)
        {
            // names and prices shared by several grids
            ["|Name"] = "The item's name from the item names download (Settings). Without that download it shows as \"Item <id>\". Coloured by item quality.",
            ["|Min Buyout"] = "The lowest buyout price per item among the auctions listed in the last scan on this realm.",
            ["|Market Value"] = "TSM's market value on this realm: the typical price the item actually sells at, which ignores a few extreme listings. TSM works it out; the viewer only shows it.",
            ["|Region Market Value"] = "TSM's market value across the whole region.",
            ["|Auctions"] = "How many auctions of the item are listed right now on this realm.",
            ["|Sold/Day"] = "Average number of the item the whole region sells per day (TSM's regional sales figure).",
            ["|Sale Rate"] = "TSM's regional sale rate from 0 to 1: how often a listing of the item sells. 0.5 means about half of the listings sell.",
            ["|Vendor Price"] = "What a vendor pays for one of the item (from the game's item tables).",
            ["|Profit/day"] = "Flip profit times region sales per day: what the item could earn per day if you sold the whole regional volume. An upper bound, since you only get a share of it.",
            ["|Price 7d"] = Spark,
            ["|Flags"] = Flags,

            // Items (raw TSM data)
            [Items + "|Item Key"] = "TSM's identifier for the item. A plain number is the item id; keys with more parts are variants of an item.",
            [Items + "|Num Auctions"] = "How many auctions of the item are listed right now on this realm.",
            [Items + "|Market Value (recent)"] = "TSM's market value over a short recent window. It reacts faster to price changes than Market Value.",
            [Items + "|Historical"] = "TSM's own long-term price for the item on this realm. A slow-moving reference, not computed by the viewer.",
            [Items + "|Region Sold/Day"] = "Average number of the item the whole region sells per day, as TSM shows it in game (the stored value divided by 1000).",
            [Items + "|Region Sale Rate"] = "TSM's regional sale rate from 0 to 1, as TSM shows it in game (the stored value divided by 1000).",

            // Analysis
            [Analysis + "|Market Value"] = "TSM's market value on this realm. When it is missing the region market value stands in (flag RegionFallback).",
            [Analysis + "|Deal %"] = "How far the minimum buyout is below market value: (market value - min buyout) / market value x 100. Higher is cheaper than usual. Uses the region value when the realm has no market value.",
            [Analysis + "|Model %"] = "The saved model's predicted return in percent, after " + Cut + ", over the model's horizon. Empty without a trained model (model.json, see the README). A forecast, not a guarantee.",
            [Analysis + "|Flip Profit"] = "Buy at the minimum buyout and sell at market value: market value minus " + Cut + ", minus the min buyout. Can be negative.",
            [Analysis + "|Margin %"] = "Flip profit as a percentage of what you pay: flip profit / min buyout x 100.",
            [Analysis + "|Deposit"] = "The listing deposit for one unit: an assumed 20% of the vendor price (fan-measured rate, not published by Blizzard). It comes back when the item sells. Empty without a vendor price.",
            [Analysis + "|Profit After Deposit"] = "Flip profit minus the deposit you would expect to lose on unsold stock: deposit x (1 - region sale rate). The whole deposit counts when the sale rate is unknown.",
            [Analysis + "|Vendor Profit"] = "Vendor price minus min buyout, shown only when a vendor pays more than the auction house asks.",
            [Analysis + "|DE Value"] = "Expected value of disenchanting the item: each material's price times its expected amount, from TSM's disenchant tables. Empty when the item cannot be disenchanted or any material has no price.",
            [Analysis + "|DE Profit"] = "Disenchant value after " + Cut + " minus the min buyout. Shown only when positive.",
            [Analysis + "|Vs Region %"] = "How far the minimum buyout is below the region market value: (region value - min buyout) / region value x 100. Positive means this realm is cheaper than the region.",
            [Analysis + "|24h %"] = "Change of the minimum buyout over the last 24 hours, from the collector's snapshots. Empty until the history reaches back 24 hours.",
            [Analysis + "|7d %"] = "Change of the minimum buyout over the last 7 days, from the collector's snapshots. Empty until the history reaches back 7 days.",
            [Analysis + "|Volatility"] = "How much the minimum buyout swings: standard deviation divided by the mean of the last 7 days, in percent. Needs at least 6 snapshots.",
            [Analysis + "|z-score"] = "How far today's minimum buyout is from its 7-day mean, in standard deviations. +2 or more is flagged Spike, -2 or less Dip. Needs at least 6 snapshots.",
            [Analysis + "|Trend/day"] = "Slope of a straight line fitted through the last 7 days of minimum buyouts, as a percentage of the mean per day. Needs 6 snapshots spanning at least 12 hours.",

            // Crafting
            [Crafting + "|Product"] = "What the recipe makes. Coloured by the product's quality.",
            [Crafting + "|Profession"] = "The profession the recipe belongs to.",
            [Crafting + "|Cost"] = "What all materials cost at the chosen price basis (Min buyout or Market value). Empty when a material has no price, so a missing price never looks cheap.",
            [Crafting + "|Value"] = "What the products sell for before " + Cut + ": the product's market value (region value when missing) times the number made.",
            [Crafting + "|Profit"] = "Value minus " + Cut + ", minus the materials' cost.",
            [Crafting + "|Margin %"] = "Profit as a percentage of the materials' cost: profit / cost x 100.",
            [Crafting + "|Sold/Day"] = "Average number of the product the region sells per day.",
            [Crafting + "|Profit/day"] = "Profit per product times the region's sales per day. For recipes with a cooldown the number is capped by what the cooldown allows you to make.",
            [Crafting + "|Notes"] = "Unpriced materials, a region price standing in for a missing market value, a recipe cooldown, and the market flags (ThinMarket, Spike, InflatedValue and so on).",
            [Materials + "|Material"] = "A material of the selected recipe. Select a crafted one to see what it is made from.",
            [Materials + "|Count"] = "How many of the material one craft uses.",
            [Materials + "|Unit price"] = "Price of one unit at the chosen price basis. If crafting a material yourself is cheaper than buying it (and that option is on), the crafting cost is used.",
            [Materials + "|Line total"] = "Count times unit price.",
            [Materials + "|Source"] = "Where the unit price comes from: buying it, or crafting it (with both prices when both are known).",
            [Materials + "|Note"] = "\"Unpriced\" when the item has no usable auction house price.",
            [SubMaterials + "|Material"] = "A material of the crafted material selected above.",
            [SubMaterials + "|Count"] = "How many of the material one craft of the intermediate uses.",
            [SubMaterials + "|Unit price"] = "Price of one unit at the chosen price basis.",
            [SubMaterials + "|Source"] = "Where the unit price comes from: buying it, or crafting it.",
            [Shopping + "|Item"] = "A material you need to buy for the planned crafts.",
            [Shopping + "|Needed"] = "How many the planned crafts need in total.",
            [Shopping + "|Owned"] = "How many you already hold in bags, bank and mail, read from TSM's saved data for the realm.",
            [Shopping + "|To buy"] = "Needed minus owned (never below 0).",
            [Shopping + "|Unit"] = "Price of one unit at the chosen price basis.",
            [Shopping + "|Cost"] = "To buy times unit price.",

            // Farming
            [Farming + "|Category"] = "The kind of item (herb, ore, leather, cloth, meat, elemental material, fish).",
            [Farming + "|Usual source"] = "Where items of this category usually come from. It is the usual source for the category, not loot data for this item: there are no drop chances.",
            [Farming + "|Market Value"] = "TSM's market value on this realm. When it is missing the region market value stands in.",
            [Farming + "|Value/day"] = "What the region sells of the item per day, at market value after " + Cut + ": market value x 0.95 x region sales per day. A measure of how much money is in the item.",
            [Farming + "|Vs Region %"] = "How far the minimum buyout is below the region market value, in percent. Positive means this realm is cheaper than the region.",
            [Farming + "|24h %"] = "Change of the minimum buyout over the last 24 hours, from the collector's snapshots.",
            [Farming + "|7d %"] = "Change of the minimum buyout over the last 7 days, from the collector's snapshots.",
            [Farming + "|Volatility"] = "Standard deviation divided by the mean of the last 7 days of minimum buyouts, in percent. Needs at least 6 snapshots.",
            [Farming + "|z-score"] = "How far the current minimum buyout is from its 7-day mean, in standard deviations. Needs at least 6 snapshots.",
            [Farming + "|Trend/day"] = "Slope of a line fitted through the last 7 days of minimum buyouts, as a percentage of the mean per day. Needs 6 snapshots spanning 12 hours.",

            // Watchlist
            [Watchlist + "|Name"] = "The watched item.",
            [Watchlist + "|Scope"] = "The realm and faction the alert watches.",
            [Watchlist + "|Alert below (gold)"] = "An alert is recorded once when the minimum buyout falls below this price, in gold. Leave empty for no lower limit.",
            [Watchlist + "|Alert above (gold)"] = "An alert is recorded once when the minimum buyout rises above this price, in gold. Leave empty for no upper limit.",
            [Watchlist + "|Enabled"] = "Untick to pause this item's alerts without removing it.",

            // Ledger
            [Ledger + "|Item"] = "An item you sold or bought in the chosen period, from TSM's accounting data.",
            [Ledger + "|Sold"] = "How many of the item you sold in the period.",
            [Ledger + "|Revenue"] = "What you received for the sales, after " + Cut + " (TSM records it that way).",
            [Ledger + "|Bought"] = "How many of the item you bought in the period.",
            [Ledger + "|Spend"] = "What you paid for the purchases.",
            [Ledger + "|Net cash"] = "Revenue minus spend. Negative when you spent more on the item than it brought in.",
            [Ledger + "|Avg sell"] = "Revenue divided by the number sold.",
            [Ledger + "|Avg buy"] = "Spend divided by the number bought.",
            [Ledger + "|Sell-through"] = "Of the units you put on the auction house in the period, the share that sold: auction sales / (auction sales + expired or cancelled).",
            [Ledger + "|Last sale"] = "When you last sold the item, in your local time.",
            [Ledger + "|Sources"] = "Where the sales happened (auction house, vendor, trade and so on).",
            [Ledger + "|Est. craft profit (estimate)"] = "Units sold times (average sell price minus the cheapest complete craft cost at today's minimum buyouts). An estimate: it assumes you crafted the item at today's material prices.",
            [Locations + "|Character"] = "The character that holds the gold or items.",
            [Locations + "|Where"] = "Where the value sits: the character's gold, bags, bank, mail or auctions, or the warbank.",
            [Locations + "|Value"] = "What it is worth: gold at face value, items at the newest stored market value of the realm, else the region market value, else the vendor price. Items with no price count as 0.",

            // Alerts
            [Alerts + "|Time"] = "When the alert was recorded, in your local time.",
            [Alerts + "|Type"] = "What fired: Below / Above (a watchlist price), Scan (a flip rule), Vendor (a vendor flip) or Model (the saved model).",
            [Alerts + "|Message"] = "What happened. Double-click a row to open the item.",
            [Alerts + "|Read"] = "Whether you have seen the alert. \"Mark all read\" clears them.",

            // Details > Overview
            [Overview + "|Field"] = "A value TSM stores for the item.",
            [Overview + "|Copper Value"] = "The value as stored, in copper (counts and rates are shown as stored, before TSM's scaling).",
            [Overview + "|Formatted"] = "The same value as TSM shows it in game: gold, silver and copper for prices.",
        };

        /// <summary>The tooltip for a column header of a grid, or null when there is none.</summary>
        public static string? Get(string grid, string? header)
        {
            if (string.IsNullOrEmpty(header)) return null;
            if (Tips.TryGetValue(grid + "|" + header, out var tip)) return tip;
            return Tips.TryGetValue("|" + header, out tip) ? tip : null;
        }
    }
}
