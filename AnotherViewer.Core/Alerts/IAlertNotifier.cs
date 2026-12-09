using System.Collections.Generic;

namespace AnotherViewer.Core.Alerts
{
    /// <summary>Shows new alerts to the user outside the viewer (for example as Windows toasts).</summary>
    public interface IAlertNotifier
    {
        void Notify(IReadOnlyList<NewAlert> alerts);
    }
}
