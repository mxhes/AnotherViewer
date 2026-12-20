using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>
    /// The "Data health" window: how much history is stored, how regularly it was collected, whether thinning removes
    /// detail, and a button that copies the database somewhere safe.
    /// </summary>
    public sealed class DataHealthViewModel : ObservableObject
    {
        /// <summary>How many of the newest days the per-day list shows.</summary>
        public const int DaysShown = 14;

        private readonly HistoryStore? _store;
        private readonly SettingsManager _settings;
        private readonly IUserDialogs _dialogs;
        private readonly ILogger? _logger;
        private readonly Func<DateTime> _today;
        private bool _isBusy;
        private string _summary = "Not loaded yet.";
        private string _thinningNote = string.Empty;
        private IReadOnlyList<string> _days = Array.Empty<string>();
        private string _backupStatus = string.Empty;

        public DataHealthViewModel(HistoryStore? store, SettingsManager settings, IUserDialogs dialogs, ILogger? logger = null, Func<DateTime>? today = null)
        {
            _store = store;
            _settings = settings;
            _dialogs = dialogs;
            _logger = logger;
            _today = today ?? (() => DateTime.UtcNow.Date);
            RefreshCommand = new AsyncRelayCommand(RefreshAsync);
            BackupCommand = new AsyncRelayCommand(BackupAsync);
        }

        public IAsyncRelayCommand RefreshCommand { get; }
        public IAsyncRelayCommand BackupCommand { get; }

        public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }

        /// <summary>The counts, one per line.</summary>
        public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }

        /// <summary>Whether old history is being thinned, and what that costs.</summary>
        public string ThinningNote { get => _thinningNote; private set => SetProperty(ref _thinningNote, value); }

        /// <summary>Snapshots per day for the newest days, newest first.</summary>
        public IReadOnlyList<string> Days { get => _days; private set => SetProperty(ref _days, value); }

        public string BackupStatus { get => _backupStatus; private set => SetProperty(ref _backupStatus, value); }

        /// <summary>Reads the statistics off the UI thread (a second or two for millions of values).</summary>
        public async Task RefreshAsync()
        {
            ThinningNote = DescribeThinning(_settings.Current);
            if (_store == null)
            {
                Summary = "The history database could not be opened.";
                Days = Array.Empty<string>();
                return;
            }

            IsBusy = true;
            try
            {
                var stats = await Task.Run(_store.GetStats);
                Summary = Describe(stats);
                Days = DescribeDays(stats, _today());
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Could not read the history statistics");
                Summary = "The statistics could not be read: " + ex.Message;
                Days = Array.Empty<string>();
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Asks for a file name and copies the database there (safe while the collector runs).</summary>
        public async Task BackupAsync()
        {
            if (_store == null)
                return;
            var path = _dialogs.PickSaveFile("SQLite database (*.db)|*.db|All files (*.*)|*.*",
                $"history-backup-{_today():yyyyMMdd}.db");
            if (path == null)
                return;

            IsBusy = true;
            BackupStatus = "Copying the database...";
            try
            {
                await Task.Run(() => _store.BackupTo(path));
                BackupStatus = $"Backup saved to {path}";
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Backup failed");
                BackupStatus = "Backup failed: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        public static string Describe(HistoryStats stats)
        {
            var ci = CultureInfo.CurrentCulture;
            if (stats.Snapshots == 0)
                return "No snapshots stored yet. Keep the collector running while TSM scans.";

            var lines = new List<string>
            {
                string.Format(ci, "Snapshots: {0:N0}, from {1:g} to {2:g} ({3:0.0} days)",
                    stats.Snapshots, stats.First!.Value.ToLocalTime(), stats.Last!.Value.ToLocalTime(), stats.Span.TotalDays),
                string.Format(ci, "Longest gap: {0:0.0} hours; {1} gaps over {2:0} hours",
                    stats.LongestGap.TotalHours, stats.GapsOverSixHours, HistoryStats.GapThreshold.TotalHours),
                string.Format(ci, "Stored values: {0:N0} in {1:N0} series", stats.Samples, stats.Series),
                FormatSize(stats, ci),
            };
            return string.Join(Environment.NewLine, lines);
        }

        private static string FormatSize(HistoryStats stats, CultureInfo ci)
        {
            double mb = stats.FileBytes / 1048576.0;
            double days = stats.Span.TotalDays;
            return days >= 1
                ? string.Format(ci, "Database size: {0:0.0} MB, growing about {1:0.0} MB per day", mb, mb / days)
                : string.Format(ci, "Database size: {0:0.0} MB", mb);
        }

        public static IReadOnlyList<string> DescribeDays(HistoryStats stats, DateTime today)
        {
            var ci = CultureInfo.CurrentCulture;
            var counts = stats.PerDay.ToDictionary(d => d.Day, d => d.Snapshots);
            if (counts.Count == 0)
                return Array.Empty<string>();
            var rows = new List<string>();
            for (int i = 0; i < DaysShown; i++)
            {
                var day = today.AddDays(-i);
                if (day < stats.PerDay[0].Day)
                    break;
                counts.TryGetValue(day, out int n);
                rows.Add(string.Format(ci, "{0:ddd d MMM}: {1} {2}", day, n, n == 1 ? "snapshot" : "snapshots"));
            }
            return rows;
        }

        public static string DescribeThinning(Settings settings)
        {
            if (settings.KeepFullHistory)
                return "Thinning is off: every snapshot is kept at full resolution.";
            var policy = RetentionPolicy.FromSettings(settings) ?? new RetentionPolicy();
            return string.Format(CultureInfo.CurrentCulture,
                "Thinning is on: snapshots older than {0} days are reduced to one per day and older than {1} days to one per week, which cannot be undone. " +
                "A price model needs the hourly snapshots, so turn on \"Keep full history\" in Settings before you collect data for one.",
                policy.FullResolutionDays, policy.DailyDays);
        }
    }
}
