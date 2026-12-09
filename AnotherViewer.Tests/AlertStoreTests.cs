using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class AlertStoreTests : IDisposable
    {
        private readonly string _db = Path.Combine(Path.GetTempPath(), $"TsmAlert_{Guid.NewGuid():N}.db");
        private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        public void Dispose()
        {
            SQLiteConnection.ClearAllPools();
            foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" }) try { File.Delete(f); } catch { }
        }

        private static NewAlert Alert(string key, AlertKind kind = AlertKind.Below, long value = 100) =>
            new("Realm-A", key, kind, $"msg {key}", value);

        [Fact]
        public void Watch_UpsertGetRemove_RoundTrips()
        {
            using var store = new HistoryStore(_db);
            store.UpsertWatch(new WatchRule("Realm-A", "15510", 125000, null, true));
            store.UpsertWatch(new WatchRule("Realm-A", "i:1::i1", null, 900000, false));
            store.UpsertWatch(new WatchRule("Realm-A", "15510", 100000, 500000, true));   // update

            var rules = store.GetWatches().OrderBy(w => w.ItemKey, StringComparer.Ordinal).ToList();
            Assert.Equal(2, rules.Count);
            Assert.Equal(new WatchRule("Realm-A", "15510", 100000, 500000, true), rules[0]);
            Assert.Equal(new WatchRule("Realm-A", "i:1::i1", null, 900000, false), rules[1]);

            store.RemoveWatch("Realm-A", "15510");
            Assert.Single(store.GetWatches());
        }

        [Fact]
        public void ScanRule_DefaultThenSaved()
        {
            using var store = new HistoryStore(_db);
            Assert.Equal(ScanRule.Default, store.GetScanRule());
            Assert.False(ScanRule.Default.Enabled);

            store.SaveScanRule(new ScanRule(true, 30, 8));
            Assert.Equal(new ScanRule(true, 30, 8), store.GetScanRule());
            store.SaveScanRule(new ScanRule(false, 25, 2));
            Assert.Equal(new ScanRule(false, 25, 2), store.GetScanRule());
        }

        [Fact]
        public void SaveEvaluation_InsertsAlertsAndReplacesState()
        {
            using var store = new HistoryStore(_db);
            store.SaveEvaluation(new[] { Alert("1") }, new HashSet<string> { "below|Realm-A|1" }, Now);
            Assert.Equal(new[] { "below|Realm-A|1" }, store.GetActiveRuleKeys());

            store.SaveEvaluation(new[] { Alert("2", AlertKind.Scan, 555) }, new HashSet<string> { "scan|Realm-A|2" }, Now.AddMinutes(5));
            Assert.Equal(new[] { "scan|Realm-A|2" }, store.GetActiveRuleKeys());   // replaced, not merged

            var alerts = store.GetAlerts(10, unreadOnly: false);
            Assert.Equal(2, alerts.Count);
            Assert.Equal("2", alerts[0].ItemKey);                                   // newest first
            Assert.Equal(AlertKind.Scan, alerts[0].Kind);
            Assert.Equal(555, alerts[0].Value);
            Assert.Equal(Now.AddMinutes(5), alerts[0].CreatedUtc);
            Assert.False(alerts[0].IsRead);
        }

        [Fact]
        public void Alerts_UnreadCountAndMarkAllRead()
        {
            using var store = new HistoryStore(_db);
            store.SaveEvaluation(new[] { Alert("1"), Alert("2") }, new HashSet<string>(), Now);
            Assert.Equal(2, store.CountUnreadAlerts());
            Assert.Equal(2, store.GetAlerts(10, unreadOnly: true).Count);

            store.MarkAllAlertsRead();
            Assert.Equal(0, store.CountUnreadAlerts());
            Assert.Empty(store.GetAlerts(10, unreadOnly: true));
            Assert.Equal(2, store.GetAlerts(10, unreadOnly: false).Count);
            Assert.All(store.GetAlerts(10, false), a => Assert.True(a.IsRead));
        }

        [Fact]
        public void GetAlerts_NewestFirstAndLimited()
        {
            using var store = new HistoryStore(_db);
            for (int i = 0; i < 5; i++)
                store.SaveEvaluation(new[] { Alert(i.ToString()) }, new HashSet<string>(), Now.AddMinutes(i));

            var top = store.GetAlerts(3, unreadOnly: false);
            Assert.Equal(new[] { "4", "3", "2" }, top.Select(a => a.ItemKey));
        }

        [Fact]
        public void PurgeAlerts_ByAgeAndReadState()
        {
            using var store = new HistoryStore(_db);
            store.SaveEvaluation(new[] { Alert("read31") }, new HashSet<string>(), Now.AddDays(-31));
            store.SaveEvaluation(new[] { Alert("read29") }, new HashSet<string>(), Now.AddDays(-29));
            store.MarkAllAlertsRead();
            store.SaveEvaluation(new[] { Alert("unread181") }, new HashSet<string>(), Now.AddDays(-181));
            store.SaveEvaluation(new[] { Alert("unread179") }, new HashSet<string>(), Now.AddDays(-179));

            Assert.Equal(2, store.PurgeAlerts(Now));
            Assert.Equal(new[] { "read29", "unread179" }, store.GetAlerts(10, false).Select(a => a.ItemKey).OrderBy(x => x, StringComparer.Ordinal));
        }

        [Fact]
        public void ClearAll_KeepsWatchlistScanRuleAndAlerts()
        {
            using var store = new HistoryStore(_db);
            store.UpsertWatch(new WatchRule("Realm-A", "1", 10, null, true));
            store.SaveScanRule(new ScanRule(true, 30, 8));
            store.SaveEvaluation(new[] { Alert("1") }, new HashSet<string> { "below|Realm-A|1" }, Now);
            store.InsertDatasetValues(new List<Dataset>
            {
                new("T", "Realm-A", 100, new[] { "minBuyout" }, new List<DatasetRow> { new("1", new long[] { 5 }) })
            });

            store.ClearAll();

            Assert.Equal(0, store.CountPoints());
            Assert.Single(store.GetWatches());
            Assert.Equal(new ScanRule(true, 30, 8), store.GetScanRule());
            Assert.Single(store.GetAlerts(10, false));
            Assert.Single(store.GetActiveRuleKeys());
        }

        [Fact]
        public void Thin_PurgesOldAlerts_ButNotWatchlist()
        {
            using var store = new HistoryStore(_db);
            store.UpsertWatch(new WatchRule("Realm-A", "1", 10, null, true));
            store.SaveEvaluation(new[] { Alert("old") }, new HashSet<string>(), Now.AddDays(-200));
            store.SaveEvaluation(new[] { Alert("new") }, new HashSet<string>(), Now.AddDays(-1));

            store.Thin(new RetentionPolicy(), Now);

            Assert.Equal(new[] { "new" }, store.GetAlerts(10, false).Select(a => a.ItemKey));
            Assert.Single(store.GetWatches());
        }

        [Fact]
        public void OpenOldDatabase_CreatesAlertTables()
        {
            using (var c = new SQLiteConnection($"Data Source={_db}"))
            {
                c.Open();
                foreach (var sql in new[]
                {
                    "CREATE TABLE series (id INTEGER PRIMARY KEY, scope TEXT NOT NULL, item_key TEXT NOT NULL, field TEXT NOT NULL, UNIQUE (scope, item_key, field))",
                    "CREATE TABLE samples (series_id INTEGER NOT NULL, download_time INTEGER NOT NULL, value INTEGER NOT NULL, PRIMARY KEY (series_id, download_time)) WITHOUT ROWID",
                })
                    using (var cmd = new SQLiteCommand(sql, c)) cmd.ExecuteNonQuery();
            }
            SQLiteConnection.ClearAllPools();

            using var store = new HistoryStore(_db);
            Assert.Empty(store.GetWatches());
            Assert.Empty(store.GetAlerts(10, false));
            Assert.Equal(0, store.CountUnreadAlerts());
            Assert.Empty(store.GetActiveRuleKeys());
        }
    }
}
