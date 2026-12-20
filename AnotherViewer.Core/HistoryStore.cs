using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Stores auction data history in SQLite database
    /// </summary>
    public class HistoryStore : IDisposable
    {
        private readonly string _connectionString;
        private readonly string _databasePath;
        private readonly ILogger? _logger;

        /// <summary>
        /// Initializes a new instance of the HistoryStore class
        /// </summary>
        /// <param name="logger">Optional logger for logging operations</param>
        public HistoryStore(ILogger? logger = null) : this(DefaultDatabasePath, logger)
        {
        }

        /// <summary>
        /// Gets the default history database path (%APPDATA%\TsmViewer\history.db), shared by the
        /// viewer and the background collector.
        /// </summary>
        public static string DefaultDatabasePath =>
            Environment.GetEnvironmentVariable("TSMVIEWER_HISTORY_DB") is { Length: > 0 } custom   // development/testing override
                ? custom
                : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TsmViewer", "history.db");

        /// <summary>
        /// Initializes a history store backed by the given database file (created if missing).
        /// </summary>
        /// <param name="databasePath">Path of the SQLite file</param>
        /// <param name="logger">Optional logger for logging operations</param>
        public HistoryStore(string databasePath, ILogger? logger = null)
        {
            _logger = logger;

            var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            // WAL lets the viewer read while the collector writes; the busy timeout makes two
            // writers wait for each other instead of failing. Pooling keeps closed connections open underneath, so the
            // many small calls (alerts and status every minute, the watchlist) do not open the file and apply these
            // settings again each time.
            _databasePath = databasePath;
            _connectionString = $"Data Source={databasePath};Journal Mode=WAL;Default Timeout=30;Synchronous=Normal;Pooling=True";
            InitializeDatabase();
        }

        /// <summary>
        /// Creates the compact schema: a <c>series</c> table naming each (scope, item, field) once and a
        /// <c>samples</c> table of (series id, time, value) integers (about 8x smaller than repeating the
        /// text keys on every point). A database from the older single-table layout is migrated in place.
        /// </summary>
        private void InitializeDatabase()
        {
            try
            {
                using var connection = new SQLiteConnection(_connectionString);
                connection.Open();

                // IMMEDIATE so that two processes starting together (viewer + collector) migrate one after the other
                using (var transaction = connection.BeginTransaction(System.Data.IsolationLevel.Serializable))
                {
                    Execute(connection, transaction, @"
                        CREATE TABLE IF NOT EXISTS series (
                          id       INTEGER PRIMARY KEY,
                          scope    TEXT NOT NULL,
                          item_key TEXT NOT NULL,
                          field    TEXT NOT NULL,
                          UNIQUE (scope, item_key, field)
                        );");
                    Execute(connection, transaction, @"
                        CREATE TABLE IF NOT EXISTS samples (
                          series_id     INTEGER NOT NULL,
                          download_time INTEGER NOT NULL,
                          value         INTEGER NOT NULL,
                          PRIMARY KEY (series_id, download_time)
                        ) WITHOUT ROWID;");
                    // Watchlist, scan rule, alerts and the "already fired" state. Not touched by ClearAll or thinning (except old alerts).
                    Execute(connection, transaction, @"
                        CREATE TABLE IF NOT EXISTS watch (
                          scope        TEXT NOT NULL,
                          item_key     TEXT NOT NULL,
                          below_copper INTEGER,
                          above_copper INTEGER,
                          enabled      INTEGER NOT NULL DEFAULT 1,
                          PRIMARY KEY (scope, item_key)
                        );");
                    Execute(connection, transaction, @"
                        CREATE TABLE IF NOT EXISTS scan_rule (
                          id               INTEGER PRIMARY KEY CHECK (id = 1),
                          enabled          INTEGER NOT NULL,
                          min_deal_percent REAL NOT NULL,
                          min_sold_per_day REAL NOT NULL
                        );");
                    Execute(connection, transaction, @"
                        CREATE TABLE IF NOT EXISTS vendor_rule (
                          id                INTEGER PRIMARY KEY CHECK (id = 1),
                          enabled           INTEGER NOT NULL,
                          min_profit_copper INTEGER NOT NULL
                        );");
                    Execute(connection, transaction, @"
                        CREATE TABLE IF NOT EXISTS model_rule (
                          id                    INTEGER PRIMARY KEY CHECK (id = 1),
                          enabled               INTEGER NOT NULL,
                          min_predicted_percent REAL NOT NULL,
                          max_per_snapshot      INTEGER NOT NULL
                        );");
                    Execute(connection, transaction, @"
                        CREATE TABLE IF NOT EXISTS alert (
                          id          INTEGER PRIMARY KEY AUTOINCREMENT,
                          created_utc INTEGER NOT NULL,
                          scope       TEXT NOT NULL,
                          item_key    TEXT NOT NULL,
                          kind        TEXT NOT NULL,
                          message     TEXT NOT NULL,
                          value       INTEGER NOT NULL,
                          is_read     INTEGER NOT NULL DEFAULT 0
                        );");
                    Execute(connection, transaction, @"
                        CREATE TABLE IF NOT EXISTS rule_state (
                          rule_key TEXT PRIMARY KEY,
                          active   INTEGER NOT NULL
                        );");

                    // No separate time index: it would add ~40% to the file, and only the rare thinning pass filters by time
                    Execute(connection, transaction, "DROP INDEX IF EXISTS ix_samples_time;");

                    bool legacy;
                    using (var check = new SQLiteCommand(
                        "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='points'", connection, transaction))
                        legacy = Convert.ToInt64(check.ExecuteScalar()) > 0;

                    if (legacy)
                    {
                        Execute(connection, transaction,
                            "INSERT OR IGNORE INTO series (scope, item_key, field) SELECT DISTINCT scope, item_key, field FROM points;");
                        Execute(connection, transaction, @"
                            INSERT OR IGNORE INTO samples (series_id, download_time, value)
                            SELECT s.id, p.download_time, p.value FROM points p
                            JOIN series s ON s.scope = p.scope AND s.item_key = p.item_key AND s.field = p.field;");
                        Execute(connection, transaction, "DROP TABLE points;");
                        _migrated = true;
                    }

                    transaction.Commit();
                }

                if (_migrated)
                {
                    using var vacuum = new SQLiteCommand("VACUUM", connection);
                    vacuum.ExecuteNonQuery();
                    _logger?.LogInformation("History database migrated to the compact schema");
                }

                _logger?.LogInformation("History database initialized successfully");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to initialize history database");
                // Re-throw to let the calling code handle it appropriately
                throw;
            }
        }

        private bool _migrated;

        private static void Execute(SQLiteConnection connection, SQLiteTransaction transaction, string sql)
        {
            using var command = new SQLiteCommand(sql, connection, transaction);
            command.ExecuteNonQuery();
        }

        /// <summary>Total number of stored points (for diagnostics and tests).</summary>
        public long CountPoints()
        {
            using var connection = new SQLiteConnection(_connectionString);
            connection.Open();
            using var command = new SQLiteCommand("SELECT COUNT(*) FROM samples", connection);
            return Convert.ToInt64(command.ExecuteScalar());
        }

        /// <summary>
        /// Inserts dataset values into the history store
        /// </summary>
        /// <param name="datasets">Datasets to insert</param>
        public void InsertDatasetValues(List<Dataset> datasets)
        {
            if (datasets == null || datasets.Count == 0)
                return;

            try
            {
                using var connection = new SQLiteConnection(_connectionString);
                connection.Open();

                using var transaction = connection.BeginTransaction();

                // Prepare the insert command
                using var insertCommand = new SQLiteCommand(@"
                    INSERT OR IGNORE INTO samples (series_id, download_time, value)
                    VALUES (@series, @download_time, @value)", connection, transaction);
                var pSeries = insertCommand.Parameters.Add("@series", System.Data.DbType.Int64);
                var pTime = insertCommand.Parameters.Add("@download_time", System.Data.DbType.Int64);
                var pValue = insertCommand.Parameters.Add("@value", System.Data.DbType.Int64);

                using var newSeries = new SQLiteCommand(@"
                    INSERT INTO series (scope, item_key, field) VALUES (@scope, @item_key, @field);
                    SELECT last_insert_rowid();", connection, transaction);
                var nScope = newSeries.Parameters.Add("@scope", System.Data.DbType.String);
                var nKey = newSeries.Parameters.Add("@item_key", System.Data.DbType.String);
                var nField = newSeries.Parameters.Add("@field", System.Data.DbType.String);

                int totalRowsInserted = 0;
                int totalRowsSkipped = 0;
                int totalRowsFailed = 0;

                foreach (var dataset in datasets)
                {
                    if (dataset.Tag == "APP_INFO")
                        continue; // metadata, not price data

                    // All known series of this scope in one query instead of one lookup per point
                    var ids = new Dictionary<(string, string), long>();
                    using (var load = new SQLiteCommand(
                        "SELECT id, item_key, field FROM series WHERE scope = @scope", connection, transaction))
                    {
                        load.Parameters.AddWithValue("@scope", dataset.Scope);
                        using var reader = load.ExecuteReader();
                        while (reader.Read())
                            ids[(reader.GetString(1), reader.GetString(2))] = reader.GetInt64(0);
                    }

                    pTime.Value = dataset.DownloadTime;
                    foreach (var row in dataset.Rows)
                    {
                        for (int i = 0; i < Math.Min(row.Values.Length, dataset.Fields.Length); i++)
                        {
                            try
                            {
                                var field = dataset.Fields[i];
                                if (!ids.TryGetValue((row.ItemKey, field), out var seriesId))
                                {
                                    nScope.Value = dataset.Scope; nKey.Value = row.ItemKey; nField.Value = field;
                                    seriesId = Convert.ToInt64(newSeries.ExecuteScalar());
                                    ids[(row.ItemKey, field)] = seriesId;
                                }

                                pSeries.Value = seriesId;
                                pValue.Value = row.Values[i];
                                if (insertCommand.ExecuteNonQuery() > 0)
                                    totalRowsInserted++;
                                else
                                    totalRowsSkipped++;
                            }
                            catch (Exception ex)
                            {
                                // one systematic failure would otherwise write a log line (and open the log file) per value
                                if (++totalRowsFailed <= 5)
                                    _logger?.LogWarning(ex, "Failed to insert row for item {ItemKey}, field {Field}", row.ItemKey, dataset.Fields[i]);
                                // Continue with other rows instead of failing the entire operation
                            }
                        }
                    }
                }

                transaction.Commit();

                if (totalRowsInserted > 0 || totalRowsSkipped > 0)
                {
                    _logger?.LogInformation("History store updated: {Inserted} inserted, {Skipped} skipped", totalRowsInserted, totalRowsSkipped);
                }
                if (totalRowsFailed > 5)
                    _logger?.LogWarning("{Failed} values could not be stored (the first 5 are logged above)", totalRowsFailed);
            }
            catch (SQLiteException ex)
            {
                _logger?.LogError(ex, "SQLite error while inserting dataset values");
                // Re-throw to let calling code handle it appropriately
                throw;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to insert dataset values into history store");
                // Re-throw to let calling code handle it appropriately
                throw;
            }
        }

        /// <summary>
        /// Queries historical data for a specific item and field
        /// </summary>
        /// <param name="scope">The scope to query</param>
        /// <param name="itemKey">The item key to query</param>
        /// <param name="field">The field to query</param>
        /// <param name="fromTime">The start time for the query</param>
        /// <returns>List of historical points</returns>
        public List<(long downloadTime, long value)> QueryHistory(
            string scope, 
            string itemKey, 
            string field, 
            long fromTime)
        {
            var points = new List<(long downloadTime, long value)>();

            try
            {
                using var connection = new SQLiteConnection(_connectionString);
                connection.Open();

                using var queryCommand = new SQLiteCommand(@"
                    SELECT m.download_time, m.value
                    FROM samples m JOIN series s ON s.id = m.series_id
                    WHERE s.scope=@scope AND s.item_key=@item_key AND s.field=@field AND m.download_time>=@from
                    ORDER BY m.download_time", connection);

                queryCommand.Parameters.AddWithValue("@scope", scope);
                queryCommand.Parameters.AddWithValue("@item_key", itemKey);
                queryCommand.Parameters.AddWithValue("@field", field);
                queryCommand.Parameters.AddWithValue("@from", fromTime);

                using var reader = queryCommand.ExecuteReader();
                while (reader.Read())
                {
                    var downloadTime = reader.GetInt64(0); // download_time column
                    var value = reader.GetInt64(1); // value column
                    points.Add((downloadTime, value));
                }
            }
            catch (SQLiteException ex)
            {
                _logger?.LogError(ex, "SQLite error while querying history data");
                // Re-throw to let calling code handle it appropriately
                throw;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to query history data");
                // Re-throw to let calling code handle it appropriately
                throw;
            }

            return points;
        }

        /// <summary>
        /// Reads one field for every item of a scope in a single query (for analysis over the whole table).
        /// Each list is ordered by time.
        /// </summary>
        public Dictionary<string, List<(long downloadTime, long value)>> QueryFieldForScope(string scope, string field, long fromTime)
        {
            var result = new Dictionary<string, List<(long downloadTime, long value)>>(StringComparer.Ordinal);

            using var connection = new SQLiteConnection(_connectionString);
            connection.Open();

            using var command = new SQLiteCommand(@"
                SELECT s.item_key, m.download_time, m.value
                FROM series s JOIN samples m ON m.series_id = s.id
                WHERE s.scope = @scope AND s.field = @field AND m.download_time >= @from
                ORDER BY s.id, m.download_time", connection);
            command.Parameters.AddWithValue("@scope", scope);
            command.Parameters.AddWithValue("@field", field);
            command.Parameters.AddWithValue("@from", fromTime);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var key = reader.GetString(0);
                if (!result.TryGetValue(key, out var list))
                    result[key] = list = new List<(long, long)>();
                list.Add((reader.GetInt64(1), reader.GetInt64(2)));
            }
            return result;
        }

        /// <summary>The newest snapshot time stored for any item's <paramref name="field"/> in <paramref name="scope"/>, or null.</summary>
        public long? GetLatestDownloadTime(string scope, string field)
        {
            using var connection = new SQLiteConnection(_connectionString);
            connection.Open();
            using var command = new SQLiteCommand(@"
                SELECT MAX(t) FROM (
                  SELECT (SELECT MAX(download_time) FROM samples WHERE series_id = s.id) AS t
                  FROM series s WHERE s.scope = @scope AND s.field = @field)", connection);   // one index seek per series, not a scan
            command.Parameters.AddWithValue("@scope", scope);
            command.Parameters.AddWithValue("@field", field);
            var value = command.ExecuteScalar();
            return value == null || value is DBNull ? null : Convert.ToInt64(value);
        }

        /// <summary>
        /// Counts the stored history and how regularly it was collected. Reads the whole samples table (a second or two
        /// for millions of values), so call it on demand and off the UI thread.
        /// </summary>
        public HistoryStats GetStats()
        {
            var times = new List<long>();
            long samples, series;
            using (var connection = new SQLiteConnection(_connectionString))
            {
                connection.Open();
                using (var command = new SQLiteCommand(@"
                    SELECT DISTINCT m.download_time FROM samples m JOIN series s ON s.id = m.series_id
                    WHERE s.field = 'minBuyout' ORDER BY m.download_time", connection))
                using (var reader = command.ExecuteReader())
                    while (reader.Read())
                        times.Add(reader.GetInt64(0));
                using (var command = new SQLiteCommand("SELECT COUNT(*) FROM samples", connection))
                    samples = Convert.ToInt64(command.ExecuteScalar());
                using (var command = new SQLiteCommand("SELECT COUNT(*) FROM series", connection))
                    series = Convert.ToInt64(command.ExecuteScalar());
            }
            return HistoryStats.FromTimes(times, samples, series, DatabaseFileBytes());
        }

        /// <summary>Size of the database file and its write-ahead log; 0 when they cannot be read.</summary>
        public long DatabaseFileBytes()
        {
            long total = 0;
            foreach (var path in new[] { _databasePath, _databasePath + "-wal" })
            {
                try { if (File.Exists(path)) total += new FileInfo(path).Length; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return total;
        }

        /// <summary>
        /// Copies the whole database (history, watchlist, alerts) to <paramref name="destination"/> with SQLite's online
        /// backup, so it is safe while the collector writes. An existing file is replaced.
        /// </summary>
        public void BackupTo(string destination)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(destination));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            string temp = destination + ".tmp";
            if (File.Exists(temp))
                File.Delete(temp);
            try
            {
                using (var source = new SQLiteConnection(_connectionString))
                using (var target = new SQLiteConnection($"Data Source={temp};Pooling=False"))
                {
                    source.Open();
                    target.Open();
                    source.BackupDatabase(target, "main", "main", -1, null, 0);
                }
                File.Move(temp, destination, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp))
                    try { File.Delete(temp); } catch (IOException) { }
            }
        }

        /// <summary>Every stored series grouped by scope and field, with the number of items that have it.</summary>
        public List<(string scope, string field, long items)> ListSeries()
        {
            var result = new List<(string, string, long)>();
            using var connection = new SQLiteConnection(_connectionString);
            connection.Open();
            using var command = new SQLiteCommand(
                "SELECT scope, field, COUNT(*) FROM series GROUP BY scope, field ORDER BY scope, field", connection);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                result.Add((reader.GetString(0), reader.GetString(1), reader.GetInt64(2)));
            return result;
        }

        /// <summary>
        /// Deletes all stored history points.
        /// </summary>
        public void ClearAll()
        {
            try
            {
                using var connection = new SQLiteConnection(_connectionString);
                connection.Open();

                using var command = new SQLiteCommand("DELETE FROM samples; DELETE FROM series;", connection);
                int deleted = command.ExecuteNonQuery();

                _logger?.LogInformation("History database cleared ({Deleted} points deleted)", deleted);

                // Give the space back: without this the file keeps its full size after a clear
                try
                {
                    using (var checkpoint = new SQLiteCommand("PRAGMA wal_checkpoint(TRUNCATE)", connection))
                        checkpoint.ExecuteNonQuery();
                    using var vacuum = new SQLiteCommand("VACUUM", connection);
                    vacuum.ExecuteNonQuery();
                    using var truncate = new SQLiteCommand("PRAGMA wal_checkpoint(TRUNCATE)", connection);
                    truncate.ExecuteNonQuery();
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Post-clear vacuum failed (data is cleared)");
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to clear history database");
                throw;
            }
        }

        /// <summary>
        /// Thins old history according to the retention policy (see <see cref="RetentionPolicy"/>).
        /// Safe to run repeatedly and while the viewer or collector is writing: it works in small
        /// transactions and only ever removes points that have a newer point in the same bucket.
        /// </summary>
        public ThinResult Thin(RetentionPolicy? policy = null, DateTimeOffset? now = null)
        {
            policy ??= new RetentionPolicy();
            if (!policy.IsValid)
                throw new ArgumentException("DailyDays must be greater than FullResolutionDays (and both positive).", nameof(policy));

            var time = now ?? DateTimeOffset.UtcNow;
            long fullCutoff = policy.FullResolutionCutoff(time);
            long dailyCutoff = policy.DailyCutoff(time);

            try { PurgeAlerts(time); }
            catch (Exception ex) { _logger?.LogWarning(ex, "Purging old alerts failed"); }

            long weekly = ThinZone(long.MinValue, dailyCutoff, RetentionPolicy.SecondsPerWeek, windowBuckets: 8);
            long daily = ThinZone(dailyCutoff, fullCutoff, RetentionPolicy.SecondsPerDay, windowBuckets: 7);

            bool vacuumed = false;
            long total = weekly + daily;
            if (total > 0)
            {
                try
                {
                    using var connection = new SQLiteConnection(_connectionString);
                    connection.Open();
                    using (var checkpoint = new SQLiteCommand("PRAGMA wal_checkpoint(TRUNCATE)", connection))
                        checkpoint.ExecuteNonQuery();

                    // Give the space back to the file system after a big first-time thinning
                    if (total >= 500_000)
                    {
                        using var vacuum = new SQLiteCommand("VACUUM", connection);
                        vacuum.ExecuteNonQuery();
                        vacuumed = true;
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Post-thinning checkpoint/vacuum failed (data is fine)");
                }
            }

            _logger?.LogInformation("History thinned: {Daily} daily-zone and {Weekly} weekly-zone points removed{Vacuum}",
                daily, weekly, vacuumed ? " (vacuumed)" : string.Empty);
            return new ThinResult(daily, weekly, vacuumed);
        }

        /// <summary>
        /// Within [from, to) keeps only the latest point of every (series, bucket). Processed in windows
        /// of whole buckets so each transaction stays short.
        /// </summary>
        private long ThinZone(long from, long to, long bucketSeconds, int windowBuckets)
        {
            long deleted = 0;

            using var connection = new SQLiteConnection(_connectionString);
            connection.Open();

            long start;
            using (var minCommand = new SQLiteCommand(
                "SELECT MIN(download_time) FROM samples WHERE download_time >= @from AND download_time < @to", connection))
            {
                minCommand.Parameters.AddWithValue("@from", from);
                minCommand.Parameters.AddWithValue("@to", to);
                var min = minCommand.ExecuteScalar();
                if (min == null || min is DBNull)
                    return 0;
                start = (Convert.ToInt64(min) / bucketSeconds) * bucketSeconds;
            }

            long window = bucketSeconds * windowBuckets;
            for (long windowStart = start; windowStart < to; windowStart += window)
            {
                long windowEnd = Math.Min(windowStart + window, to);

                using var transaction = connection.BeginTransaction();
                using var delete = new SQLiteCommand(@"
                    DELETE FROM samples
                    WHERE download_time >= @start AND download_time < @end
                      AND download_time < (
                        SELECT MAX(p2.download_time) FROM samples p2
                        WHERE p2.series_id = samples.series_id
                          AND p2.download_time >= (samples.download_time / @bucket) * @bucket
                          AND p2.download_time <  (samples.download_time / @bucket + 1) * @bucket)",
                    connection, transaction);
                delete.Parameters.AddWithValue("@start", windowStart);
                delete.Parameters.AddWithValue("@end", windowEnd);
                delete.Parameters.AddWithValue("@bucket", bucketSeconds);
                deleted += delete.ExecuteNonQuery();
                transaction.Commit();
            }

            return deleted;
        }

        // ---------- watchlist, alerts and rule state ----------

        /// <summary>All watched items.</summary>
        public IReadOnlyList<WatchRule> GetWatches()
        {
            var list = new List<WatchRule>();
            using var connection = Open();
            using var command = new SQLiteCommand(
                "SELECT scope, item_key, below_copper, above_copper, enabled FROM watch ORDER BY scope, item_key", connection);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                list.Add(new WatchRule(reader.GetString(0), reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetInt64(2),
                    reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    reader.GetInt64(4) != 0));
            return list;
        }

        /// <summary>Adds a watch rule or replaces the one for the same (scope, item key).</summary>
        public void UpsertWatch(WatchRule rule)
        {
            using var connection = Open();
            using var command = new SQLiteCommand(@"
                INSERT INTO watch (scope, item_key, below_copper, above_copper, enabled)
                VALUES (@scope, @key, @below, @above, @enabled)
                ON CONFLICT(scope, item_key) DO UPDATE SET
                    below_copper = excluded.below_copper, above_copper = excluded.above_copper, enabled = excluded.enabled", connection);
            command.Parameters.AddWithValue("@scope", rule.Scope);
            command.Parameters.AddWithValue("@key", rule.ItemKey);
            command.Parameters.AddWithValue("@below", (object?)rule.BelowCopper ?? DBNull.Value);
            command.Parameters.AddWithValue("@above", (object?)rule.AboveCopper ?? DBNull.Value);
            command.Parameters.AddWithValue("@enabled", rule.Enabled ? 1 : 0);
            command.ExecuteNonQuery();
        }

        public void RemoveWatch(string scope, string itemKey)
        {
            using var connection = Open();
            using var command = new SQLiteCommand("DELETE FROM watch WHERE scope = @scope AND item_key = @key", connection);
            command.Parameters.AddWithValue("@scope", scope);
            command.Parameters.AddWithValue("@key", itemKey);
            command.ExecuteNonQuery();
        }

        /// <summary>The global scan rule (disabled defaults when none was saved).</summary>
        public ScanRule GetScanRule()
        {
            using var connection = Open();
            using var command = new SQLiteCommand("SELECT enabled, min_deal_percent, min_sold_per_day FROM scan_rule WHERE id = 1", connection);
            using var reader = command.ExecuteReader();
            return reader.Read()
                ? new ScanRule(reader.GetInt64(0) != 0, reader.GetDouble(1), reader.GetDouble(2))
                : ScanRule.Default;
        }

        public void SaveScanRule(ScanRule rule)
        {
            using var connection = Open();
            using var command = new SQLiteCommand(@"
                INSERT INTO scan_rule (id, enabled, min_deal_percent, min_sold_per_day) VALUES (1, @enabled, @deal, @sold)
                ON CONFLICT(id) DO UPDATE SET enabled = excluded.enabled,
                    min_deal_percent = excluded.min_deal_percent, min_sold_per_day = excluded.min_sold_per_day", connection);
            command.Parameters.AddWithValue("@enabled", rule.Enabled ? 1 : 0);
            command.Parameters.AddWithValue("@deal", rule.MinDealPercent);
            command.Parameters.AddWithValue("@sold", rule.MinSoldPerDay);
            command.ExecuteNonQuery();
        }

        /// <summary>The global vendor-flip rule (disabled defaults when none was saved).</summary>
        public VendorRule GetVendorRule()
        {
            using var connection = Open();
            using var command = new SQLiteCommand("SELECT enabled, min_profit_copper FROM vendor_rule WHERE id = 1", connection);
            using var reader = command.ExecuteReader();
            return reader.Read()
                ? new VendorRule(reader.GetInt64(0) != 0, reader.GetInt64(1))
                : VendorRule.Default;
        }

        public void SaveVendorRule(VendorRule rule)
        {
            using var connection = Open();
            using var command = new SQLiteCommand(@"
                INSERT INTO vendor_rule (id, enabled, min_profit_copper) VALUES (1, @enabled, @min)
                ON CONFLICT(id) DO UPDATE SET enabled = excluded.enabled, min_profit_copper = excluded.min_profit_copper", connection);
            command.Parameters.AddWithValue("@enabled", rule.Enabled ? 1 : 0);
            command.Parameters.AddWithValue("@min", rule.MinProfitCopper);
            command.ExecuteNonQuery();
        }

        /// <summary>The global model rule (disabled defaults when none was saved).</summary>
        public ModelRule GetModelRule()
        {
            using var connection = Open();
            using var command = new SQLiteCommand("SELECT enabled, min_predicted_percent, max_per_snapshot FROM model_rule WHERE id = 1", connection);
            using var reader = command.ExecuteReader();
            return reader.Read()
                ? new ModelRule(reader.GetInt64(0) != 0, reader.GetDouble(1), (int)reader.GetInt64(2))
                : ModelRule.Default;
        }

        public void SaveModelRule(ModelRule rule)
        {
            using var connection = Open();
            using var command = new SQLiteCommand(@"
                INSERT INTO model_rule (id, enabled, min_predicted_percent, max_per_snapshot) VALUES (1, @enabled, @min, @max)
                ON CONFLICT(id) DO UPDATE SET enabled = excluded.enabled,
                    min_predicted_percent = excluded.min_predicted_percent, max_per_snapshot = excluded.max_per_snapshot", connection);
            command.Parameters.AddWithValue("@enabled", rule.Enabled ? 1 : 0);
            command.Parameters.AddWithValue("@min", rule.MinPredictedPercent);
            command.Parameters.AddWithValue("@max", rule.MaxPerSnapshot);
            command.ExecuteNonQuery();
        }

        /// <summary>Rule keys whose condition is currently true (they do not alert again until they clear).</summary>
        public HashSet<string> GetActiveRuleKeys()
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            using var connection = Open();
            using var command = new SQLiteCommand("SELECT rule_key FROM rule_state WHERE active = 1", connection);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                keys.Add(reader.GetString(0));
            return keys;
        }

        /// <summary>Stores new alerts and replaces the active rule keys, all in one transaction.</summary>
        public void SaveEvaluation(IReadOnlyList<NewAlert> alerts, IReadOnlySet<string> activeKeys, DateTimeOffset now)
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            using (var insert = new SQLiteCommand(@"
                INSERT INTO alert (created_utc, scope, item_key, kind, message, value, is_read)
                VALUES (@time, @scope, @key, @kind, @message, @value, 0)", connection, transaction))
            {
                var pTime = insert.Parameters.Add("@time", System.Data.DbType.Int64);
                var pScope = insert.Parameters.Add("@scope", System.Data.DbType.String);
                var pKey = insert.Parameters.Add("@key", System.Data.DbType.String);
                var pKind = insert.Parameters.Add("@kind", System.Data.DbType.String);
                var pMessage = insert.Parameters.Add("@message", System.Data.DbType.String);
                var pValue = insert.Parameters.Add("@value", System.Data.DbType.Int64);
                pTime.Value = now.ToUnixTimeSeconds();
                foreach (var a in alerts)
                {
                    pScope.Value = a.Scope; pKey.Value = a.ItemKey; pKind.Value = a.Kind.ToString();
                    pMessage.Value = a.Message; pValue.Value = a.Value;
                    insert.ExecuteNonQuery();
                }
            }

            Execute(connection, transaction, "DELETE FROM rule_state;");
            using (var state = new SQLiteCommand("INSERT OR IGNORE INTO rule_state (rule_key, active) VALUES (@key, 1)", connection, transaction))
            {
                var pKey = state.Parameters.Add("@key", System.Data.DbType.String);
                foreach (var key in activeKeys)
                {
                    pKey.Value = key;
                    state.ExecuteNonQuery();
                }
            }

            transaction.Commit();
        }

        /// <summary>Newest alerts first.</summary>
        public IReadOnlyList<AlertRecord> GetAlerts(int limit, bool unreadOnly)
        {
            var list = new List<AlertRecord>();
            using var connection = Open();
            using var command = new SQLiteCommand($@"
                SELECT id, created_utc, scope, item_key, kind, message, value, is_read FROM alert
                {(unreadOnly ? "WHERE is_read = 0" : string.Empty)}
                ORDER BY created_utc DESC, id DESC LIMIT @limit", connection);
            command.Parameters.AddWithValue("@limit", limit);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                Enum.TryParse<AlertKind>(reader.GetString(4), out var kind);
                list.Add(new AlertRecord(reader.GetInt64(0), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(1)),
                    reader.GetString(2), reader.GetString(3), kind, reader.GetString(5), reader.GetInt64(6), reader.GetInt64(7) != 0));
            }
            return list;
        }

        public int CountUnreadAlerts()
        {
            using var connection = Open();
            using var command = new SQLiteCommand("SELECT COUNT(*) FROM alert WHERE is_read = 0", connection);
            return Convert.ToInt32(command.ExecuteScalar());
        }

        public void MarkAllAlertsRead()
        {
            using var connection = Open();
            using var command = new SQLiteCommand("UPDATE alert SET is_read = 1 WHERE is_read = 0", connection);
            command.ExecuteNonQuery();
        }

        /// <summary>Deletes read alerts older than 30 days and unread alerts older than 180 days. Returns the number removed.</summary>
        public int PurgeAlerts(DateTimeOffset now)
        {
            using var connection = Open();
            using var command = new SQLiteCommand(
                "DELETE FROM alert WHERE (is_read = 1 AND created_utc < @read) OR (is_read = 0 AND created_utc < @unread)", connection);
            command.Parameters.AddWithValue("@read", now.AddDays(-30).ToUnixTimeSeconds());
            command.Parameters.AddWithValue("@unread", now.AddDays(-180).ToUnixTimeSeconds());
            return command.ExecuteNonQuery();
        }

        /// <summary>Opens a pooled connection to the same database file (for stores that live beside the price history).</summary>
        internal SQLiteConnection OpenConnection() => Open();

        /// <summary>The newest stored value of <paramref name="field"/> per item key in <paramref name="scope"/>.</summary>
        public Dictionary<string, long> QueryLatestValues(string scope, string field)
        {
            var result = new Dictionary<string, long>(StringComparer.Ordinal);
            using var connection = Open();
            using var command = new SQLiteCommand(@"
                SELECT s.item_key,
                       (SELECT m.value FROM samples m WHERE m.series_id = s.id ORDER BY m.download_time DESC LIMIT 1)
                FROM series s WHERE s.scope = @scope AND s.field = @field", connection);
            command.Parameters.AddWithValue("@scope", scope);
            command.Parameters.AddWithValue("@field", field);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                if (!reader.IsDBNull(1))
                    result[reader.GetString(0)] = reader.GetInt64(1);
            return result;
        }

        private SQLiteConnection Open()
        {
            var connection = new SQLiteConnection(_connectionString);
            connection.Open();
            return connection;
        }

        /// <summary>
        /// The store opens a short-lived connection per call and holds nothing between calls,
        /// so there is nothing to release; this exists so callers can scope it with <c>using</c>.
        /// </summary>
        public void Dispose() { }
    }
}
