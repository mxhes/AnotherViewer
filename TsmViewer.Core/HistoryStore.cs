using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using Microsoft.Extensions.Logging;
using TsmViewer.Core.Models;

namespace TsmViewer.Core
{
    /// <summary>
    /// Stores auction data history in SQLite database
    /// </summary>
    public class HistoryStore : IDisposable
    {
        private readonly string _connectionString;
        private readonly ILogger? _logger;
        private bool _disposed = false;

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
            // writers wait for each other instead of failing.
            _connectionString = $"Data Source={databasePath};Journal Mode=WAL;Default Timeout=30;Synchronous=Normal";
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
                                _logger?.LogWarning($"Failed to insert row for item {row.ItemKey}, field {dataset.Fields[i]}: {ex.Message}");
                                // Continue with other rows instead of failing the entire operation
                            }
                        }
                    }
                }

                transaction.Commit();

                if (totalRowsInserted > 0 || totalRowsSkipped > 0)
                {
                    _logger?.LogInformation($"History store updated: {totalRowsInserted} inserted, {totalRowsSkipped} skipped");
                }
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

                var queryCommand = new SQLiteCommand(@"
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

                _logger?.LogInformation($"History database cleared ({deleted} points deleted)");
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

        /// <summary>
        /// Performs database maintenance operations
        /// </summary>
        public void PerformMaintenance()
        {
            try
            {
                using var connection = new SQLiteConnection(_connectionString);
                connection.Open();

                // Run VACUUM to optimize the database
                using var vacuumCommand = new SQLiteCommand("VACUUM", connection);
                vacuumCommand.ExecuteNonQuery();

                _logger?.LogInformation("Database maintenance completed successfully");
            }
            catch (Exception ex)
            {
                _logger?.LogWarning($"Database maintenance failed: {ex.Message}");
                // Don't throw here as maintenance is not critical
            }
        }

        /// <summary>
        /// Disposes the HistoryStore
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Disposes the HistoryStore
        /// </summary>
        /// <param name="disposing">Whether to dispose managed resources</param>
        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                // Nothing to dispose in this implementation
                _disposed = true;
            }
        }
    }
}