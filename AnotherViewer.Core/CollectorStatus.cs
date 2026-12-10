using System;

namespace AnotherViewer.Core
{
    /// <summary>Thread-safe state of the background collector, read by the tray icon.</summary>
    public sealed class CollectorStatus
    {
        private readonly object _lock = new object();
        private DateTimeOffset? _lastSnapshot;
        private int _items;
        private string? _error;
        private bool _waiting, _paused;

        public DateTimeOffset? LastSnapshot { get { lock (_lock) return _lastSnapshot; } }
        public int LastItemCount { get { lock (_lock) return _items; } }
        public string? LastError { get { lock (_lock) return _error; } }
        public bool WaitingForFile { get { lock (_lock) return _waiting; } }
        public bool Paused { get { lock (_lock) return _paused; } set { lock (_lock) _paused = value; } }

        public void Snapshot(DateTimeOffset at, int items)
        {
            lock (_lock) { _lastSnapshot = at; _items = items; _error = null; _waiting = false; }
        }

        public void Failed(string message) { lock (_lock) _error = message; }

        public void Waiting() { lock (_lock) { _waiting = true; _error = null; } }

        /// <summary>A check ran fine without finding anything new.</summary>
        public void CheckedOk() { lock (_lock) _error = null; }
    }

    /// <summary>Texts for the tray icon's tooltip and status menu line.</summary>
    public static class TrayText
    {
        public const int MaxTooltip = 63;   // NotifyIcon.Text limit
        private const int MaxError = 60;

        public static string Truncate(string text, int max) =>
            text.Length <= max ? text : text.Substring(0, max - 1) + "…";

        public static string Tooltip(CollectorStatus s)
        {
            string text;
            if (s.Paused) text = "AnotherViewer collector – paused";
            else if (s.WaitingForFile) text = "AnotherViewer collector – waiting for AppData.lua";
            else if (s.LastSnapshot is { } at) text = $"AnotherViewer collector – last snapshot {at.ToLocalTime():HH:mm}";
            else text = "AnotherViewer collector";
            return text.Length <= MaxTooltip ? text : text.Substring(0, MaxTooltip);
        }

        public static string StatusLine(CollectorStatus s, DateTimeOffset now)
        {
            if (s.LastError is { } error)
                return "Last check failed: " + Truncate(error, MaxError);
            if (s.WaitingForFile)
                return "AppData.lua not found";
            if (s.LastSnapshot is { } at)
            {
                var local = at.ToLocalTime();
                string when = local.Date == now.ToLocalTime().Date ? local.ToString("HH:mm") : local.ToString("dd.MM. HH:mm");
                return $"Last snapshot {when} ({s.LastItemCount} items)";
            }
            return "No snapshot yet";
        }
    }
}
