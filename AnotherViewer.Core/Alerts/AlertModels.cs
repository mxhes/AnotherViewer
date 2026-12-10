using System;

namespace AnotherViewer.Core.Alerts
{
    public enum AlertKind { Below, Above, Scan, Model, Vendor }

    /// <summary>A watched item: alert when its minimum buyout goes below / above the given copper price.</summary>
    public sealed record WatchRule(string Scope, string ItemKey, long? BelowCopper, long? AboveCopper, bool Enabled);

    /// <summary>One global rule that looks for good deals among all items (deal % and region sales per day).</summary>
    public sealed record ScanRule(bool Enabled, double MinDealPercent, double MinSoldPerDay)
    {
        public static ScanRule Default { get; } = new(false, 20, 5);
    }

    /// <summary>One global rule: alert when an item's minimum buyout is at least <paramref name="MinProfitCopper"/> below its vendor sell price.</summary>
    public sealed record VendorRule(bool Enabled, long MinProfitCopper)
    {
        public static VendorRule Default { get; } = new(false, 1000);
    }

    /// <summary>
    /// One global rule on the saved model's score: alert when an item's predicted return reaches the minimum.
    /// At most <paramref name="MaxPerSnapshot"/> new alerts per snapshot (best first), so a loose threshold cannot flood the list.
    /// </summary>
    public sealed record ModelRule(bool Enabled, double MinPredictedPercent, int MaxPerSnapshot)
    {
        public static ModelRule Default { get; } = new(false, 25, 5);
    }

    /// <summary>An alert the evaluator wants stored.</summary>
    public sealed record NewAlert(string Scope, string ItemKey, AlertKind Kind, string Message, long Value);

    /// <summary>A stored alert.</summary>
    public sealed record AlertRecord(long Id, DateTimeOffset CreatedUtc, string Scope, string ItemKey,
        AlertKind Kind, string Message, long Value, bool IsRead);
}
