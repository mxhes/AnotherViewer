using Microsoft.Extensions.Logging;
using Microsoft.Toolkit.Uwp.Notifications;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;

namespace AnotherViewer.Collector
{
    /// <summary>
    /// Shows new alerts as Windows toasts. The setting is re-read from settings.json before every notification so the
    /// viewer's "Windows notifications" checkbox takes effect without restarting the collector. A failing toast is
    /// logged and never stops collection.
    /// </summary>
    internal sealed class ToastNotifier : IAlertNotifier
    {
        private readonly ILogger _logger;

        public ToastNotifier(ILogger logger) { _logger = logger; }

        public void Notify(IReadOnlyList<NewAlert> alerts)
        {
            SettingsManager.LoadSettings();
            if (!SettingsManager.CurrentSettings.ToastsEnabled)
                return;

            foreach (var toast in ToastPlanner.Plan(alerts))
                Show(toast);
        }

        public void Show(ToastMessage toast)
        {
            try
            {
                new ToastContentBuilder().AddText(toast.Title).AddText(toast.Body).Show();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not show toast '{Title}'", toast.Title);
            }
        }
    }
}
