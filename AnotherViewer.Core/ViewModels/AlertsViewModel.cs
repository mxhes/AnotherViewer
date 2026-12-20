using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Alerts;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>The alerts the collector recorded: an unread banner plus the newest alerts, with "mark all read".</summary>
    public sealed class AlertsViewModel : ObservableObject
    {
        public const int MaxShown = 200;

        private readonly HistoryStore? _store;
        private readonly ILogger? _logger;
        private IReadOnlyList<AlertRecord> _alerts = Array.Empty<AlertRecord>();
        private int _unreadCount;

        public AlertsViewModel(HistoryStore? store, ILogger? logger = null)
        {
            _store = store;
            _logger = logger;
            MarkAllReadCommand = new RelayCommand(MarkAllRead);
        }

        public IReadOnlyList<AlertRecord> Alerts { get => _alerts; private set => SetProperty(ref _alerts, value); }
        public int UnreadCount { get => _unreadCount; private set { if (SetProperty(ref _unreadCount, value)) { OnPropertyChanged(nameof(HasUnread)); OnPropertyChanged(nameof(BannerText)); } } }
        public bool HasUnread => _unreadCount > 0;
        public string BannerText => _unreadCount == 0 ? string.Empty : _unreadCount == 1 ? "1 new alert" : $"{_unreadCount} new alerts";
        public IRelayCommand MarkAllReadCommand { get; }

        /// <summary>Reloads the alerts from the database (the collector writes them while the viewer runs).</summary>
        public async System.Threading.Tasks.Task RefreshAsync()
        {
            if (_store == null) return;
            try
            {
                // the two queries run off the UI thread; the properties are set back on the caller's context
                var (alerts, unread) = await System.Threading.Tasks.Task.Run(
                    () => (_store.GetAlerts(MaxShown, unreadOnly: false), _store.CountUnreadAlerts()));
                Alerts = alerts;
                UnreadCount = unread;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Could not load alerts");
            }
        }

        public void Refresh()
        {
            if (_store == null) return;
            try
            {
                var alerts = _store.GetAlerts(MaxShown, unreadOnly: false);
                var unread = _store.CountUnreadAlerts();
                Alerts = alerts;
                UnreadCount = unread;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Could not load alerts");
            }
        }

        private void MarkAllRead()
        {
            if (_store == null) return;
            try { _store.MarkAllAlertsRead(); }
            catch (Exception ex) { _logger?.LogError(ex, "Could not mark alerts as read"); }
            Refresh();
        }
    }
}
