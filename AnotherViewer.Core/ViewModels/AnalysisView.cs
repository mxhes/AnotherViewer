using System;
using System.Collections.Generic;
using System.Linq;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>
    /// A named setup of the Analysis tab: the filters, the sort and the hidden columns.
    /// Search text, realm and selection are deliberately not part of it.
    /// </summary>
    public sealed record AnalysisView(
        string Name,
        double MinSoldPerDay,
        double MinMarketGold,
        bool OnlyProfitable,
        bool HideFlagged,
        int? ClassId,
        string SortPath,
        bool SortDescending,
        IReadOnlyList<string> HiddenColumns,
        bool OnlyVendorFlips = false,
        bool OnlyDisenchantFlips = false)
    {
        /// <summary>True when everything except the name is the same (hidden columns compared as a set).</summary>
        public bool SameSetup(AnalysisView other) =>
            MinSoldPerDay == other.MinSoldPerDay
            && MinMarketGold == other.MinMarketGold
            && OnlyProfitable == other.OnlyProfitable
            && HideFlagged == other.HideFlagged
            && OnlyVendorFlips == other.OnlyVendorFlips
            && OnlyDisenchantFlips == other.OnlyDisenchantFlips
            && ClassId == other.ClassId
            && string.Equals(SortPath, other.SortPath, StringComparison.Ordinal)
            && SortDescending == other.SortDescending
            && (HiddenColumns ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal)
                .SetEquals(other.HiddenColumns ?? Array.Empty<string>());
    }

    /// <summary>A column of the Analysis grid that can be hidden. Ids are the grid's sort paths (plus Flags).</summary>
    public sealed record AnalysisColumn(string Id, string Header);

    public static class AnalysisColumns
    {
        /// <summary>Every hideable column in grid order. The Name column is always shown and is not listed.</summary>
        public static IReadOnlyList<AnalysisColumn> All { get; } = new[]
        {
            new AnalysisColumn("MinBuyout", "Min Buyout"),
            new AnalysisColumn("MarketValue", "Market Value"),
            new AnalysisColumn("DealPercent", "Deal %"),
            new AnalysisColumn("FlipProfit", "Flip Profit"),
            new AnalysisColumn("Deposit", "Deposit"),
            new AnalysisColumn("ProfitAfterDeposit", "Profit After Deposit"),
            new AnalysisColumn("VendorPrice", "Vendor Price"),
            new AnalysisColumn("VendorProfit", "Vendor Profit"),
            new AnalysisColumn("DeValue", "DE Value"),
            new AnalysisColumn("DeProfit", "DE Profit"),
            new AnalysisColumn("ProfitPerDay", "Profit/day"),
            new AnalysisColumn("ModelReturn", "Model %"),
            new AnalysisColumn("FlipMarginPercent", "Margin %"),
            new AnalysisColumn("RegionGapPercent", "Vs Region %"),
            new AnalysisColumn("NumAuctions", "Auctions"),
            new AnalysisColumn("SoldPerDay", "Sold/Day"),
            new AnalysisColumn("SaleRate", "Sale Rate"),
            new AnalysisColumn("Change24h", "24h %"),
            new AnalysisColumn("Change7d", "7d %"),
            new AnalysisColumn("Volatility", "Volatility"),
            new AnalysisColumn("ZScore", "z-score"),
            new AnalysisColumn("Trend", "Trend/day"),
            new AnalysisColumn("Sparkline", "Price 7d"),
            new AnalysisColumn("Flags", "Flags"),
        };

        public static bool IsKnown(string id) => All.Any(c => string.Equals(c.Id, id, StringComparison.Ordinal));

        /// <summary>The column id for a grid column header ("Flags" has no sort path of its own); null for Name and unknown headers.</summary>
        public static string? IdForHeader(string? header) =>
            All.FirstOrDefault(c => string.Equals(c.Header, header, StringComparison.Ordinal))?.Id;
    }

    /// <summary>The built-in views and the rules for names and for cleaning up views read from disk.</summary>
    public static class AnalysisViews
    {
        public const string DefaultName = "Default";
        public const int MaxNameLength = 40;

        private static readonly string[] HistoryColumns = { "Change24h", "Change7d", "Volatility", "ZScore", "Trend" };

        public static IReadOnlyList<AnalysisView> BuiltIn { get; } = new[]
        {
            new AnalysisView(DefaultName, 10, 1, true, true, null, "FlipProfit", true, Array.Empty<string>()),
            new AnalysisView("Quick flips", 30, 1, true, true, null, "ProfitPerDay", true, HistoryColumns),
            new AnalysisView("High volume", 100, 0, false, true, null, "SoldPerDay", true, Array.Empty<string>()),
            new AnalysisView("Dips", 5, 1, false, true, null, "ZScore", false, Array.Empty<string>()),
            new AnalysisView("Vendor flips", 0, 0, false, false, null, "VendorProfit", true, Array.Empty<string>(), OnlyVendorFlips: true),
            new AnalysisView("Disenchant flips", 0, 0, false, false, null, "DeProfit", true, Array.Empty<string>(), OnlyDisenchantFlips: true),
        };

        public static AnalysisView Default => BuiltIn[0];

        public static bool IsBuiltIn(string name) =>
            BuiltIn.Any(v => string.Equals(v.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Trims and checks a name for a new or replaced user view. A name that already belongs to one of
        /// <paramref name="userViews"/> is valid: whether to overwrite is the caller's decision.
        /// </summary>
        public static bool ValidateName(string? raw, IEnumerable<AnalysisView> userViews, out string cleaned, out string? error)
        {
            cleaned = (raw ?? string.Empty).Trim();
            error = null;
            if (cleaned.Length == 0)
                error = "Please enter a name for the view.";
            else if (cleaned.Length > MaxNameLength)
                error = $"The name can be at most {MaxNameLength} characters.";
            else if (IsBuiltIn(cleaned))
                error = $"\"{cleaned}\" is the name of a built-in view; please choose another name.";
            return error == null;
        }

        /// <summary>Largest minimum a filter box accepts (gold or items per day); keeps the copper conversion from overflowing.</summary>
        public const double MaxFilterAmount = 1_000_000_000;

        /// <summary>A typed or stored filter amount made usable: NaN and negatives mean "no minimum", infinity is capped.</summary>
        public static double CleanAmount(double value) =>
            double.IsNaN(value) || value < 0 ? 0 : Math.Min(value, MaxFilterAmount);

        /// <summary>A usable copy of a view read from disk, or null when its name is unusable.</summary>
        public static AnalysisView? Sanitize(AnalysisView? view)
        {
            if (view == null)
                return null;
            var name = (view.Name ?? string.Empty).Trim();
            if (name.Length == 0 || name.Length > MaxNameLength)
                return null;

            bool sortOk = view.SortPath is "Name" or "ItemKey"
                || (AnalysisColumns.IsKnown(view.SortPath ?? string.Empty) && view.SortPath is not ("Flags" or "Sparkline"));

            return view with
            {
                Name = name,
                MinSoldPerDay = CleanAmount(view.MinSoldPerDay),
                MinMarketGold = CleanAmount(view.MinMarketGold),
                SortPath = sortOk ? view.SortPath! : "FlipProfit",
                SortDescending = sortOk ? view.SortDescending : true,
                HiddenColumns = (view.HiddenColumns ?? Array.Empty<string>())
                    .Where(AnalysisColumns.IsKnown).Distinct(StringComparer.Ordinal).ToList(),
            };
        }

        /// <summary>Sanitises a list of user views: drops unusable ones, built-in names and duplicates (first wins).</summary>
        public static IReadOnlyList<AnalysisView> SanitizeAll(IEnumerable<AnalysisView?> views)
        {
            var result = new List<AnalysisView>();
            foreach (var view in views)
            {
                var clean = Sanitize(view);
                if (clean == null || IsBuiltIn(clean.Name))
                    continue;
                if (result.Any(v => string.Equals(v.Name, clean.Name, StringComparison.OrdinalIgnoreCase)))
                    continue;
                result.Add(clean);
            }
            return result;
        }
    }
}
