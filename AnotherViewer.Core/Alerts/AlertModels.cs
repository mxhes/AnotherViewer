using System;

namespace AnotherViewer.Core.Alerts
{
    public enum AlertKind { Below, Above, Scan }

    /// <summary>A watched item: alert when its minimum buyout goes below / above the given copper price.</summary>
    public sealed record WatchRule(string Scope, string ItemKey, long? BelowCopper, long? AboveCopper, bool Enabled);

    /// <summary>One global rule that looks for good deals among all items (deal % and region sales per day).</summary>
    public sealed record ScanRule(bool Enabled, double MinDealPercent, double MinSoldPerDay)
    {
        public static ScanRule Default { get; } = new(false, 20, 5);
    }

    /// <summary>An alert the evaluator wants stored.</summary>
    public sealed record NewAlert(string Scope, string ItemKey, AlertKind Kind, string Message, long Value);

    /// <summary>A stored alert.</summary>
    public sealed record AlertRecord(long Id, DateTimeOffset CreatedUtc, string Scope, string ItemKey,
        AlertKind Kind, string Message, long Value, bool IsRead);
}
