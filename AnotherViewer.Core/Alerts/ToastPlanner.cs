using System.Collections.Generic;
using System.Linq;

namespace AnotherViewer.Core.Alerts
{
    public sealed record ToastMessage(string Title, string Body);

    /// <summary>Turns new alerts into at most <see cref="MaxToasts"/> toasts plus one summary toast for the rest.</summary>
    public static class ToastPlanner
    {
        public const int MaxToasts = 5;

        public static IReadOnlyList<ToastMessage> Plan(IReadOnlyList<NewAlert> alerts)
        {
            var toasts = alerts.Take(MaxToasts)
                .Select(a => new ToastMessage(a.Kind switch
                {
                    AlertKind.Below => "TSM alert: price dropped",
                    AlertKind.Above => "TSM alert: price rose",
                    AlertKind.Model => "TSM alert: model pick",
                    AlertKind.Vendor => "TSM alert: below vendor price",
                    _ => "TSM alert: deal found",
                }, a.Message))
                .ToList();

            int rest = alerts.Count - toasts.Count;
            if (rest > 0)
                toasts.Add(new ToastMessage($"TSM alerts: {rest} more", "Open AnotherViewer to see all new alerts."));
            return toasts;
        }
    }
}
