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
        /// Initializes the SQLite database and creates tables if they don't exist
        /// </summary>
        private void InitializeDatabase()
        {
            try
            {
                using var connection = new SQLiteConnection(_connectionString);
                connection.Open();

                // Create points table for history storage
                var createTableCommand = @"
                    CREATE TABLE IF NOT EXISTS points (
                      scope         TEXT    NOT NULL,
                      item_key      TEXT    NOT NULL,
                      field         TEXT    NOT NULL,
                      download_time INTEGER NOT NULL,
                      value         INTEGER NOT NULL,
                      PRIMARY KEY (scope, item_key, field, download_time)
                    ) WITHOUT ROWID;";

                using var command = new SQLiteCommand(createTableCommand, connection);
                command.ExecuteNonQuery();

                // Create index for faster queries
                var createIndexCommand = @"
                    CREATE INDEX IF NOT EXISTS ix_points_item 
                    ON points (item_key, field, download_time);";

                using var indexCommand = new SQLiteCommand(createIndexCommand, connection);
                indexCommand.ExecuteNonQuery();

                _logger?.LogInformation("History database initialized successfully");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to initialize history database");
                // Re-throw to let the calling code handle it appropriately
                throw;
            }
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
                var insertCommand = new SQLiteCommand(@"
                    INSERT OR IGNORE INTO points 
                    (scope, item_key, field, download_time, value)
                    VALUES (@scope, @item_key, @field, @download_time, @value)", connection);

                int totalRowsInserted = 0;
                int totalRowsSkipped = 0;

                foreach (var dataset in datasets)
                {
                    if (dataset.Tag == "APP_INFO")
                        continue; // metadata, not price data

                    foreach (var row in dataset.Rows)
                    {
                        for (int i = 0; i < Math.Min(row.Values.Length, dataset.Fields.Length); i++)
                        {
                            try
                            {
                                insertCommand.Parameters.Clear();
                                insertCommand.Parameters.AddWithValue("@scope", dataset.Scope);
                                insertCommand.Parameters.AddWithValue("@item_key", row.ItemKey);
                                insertCommand.Parameters.AddWithValue("@field", dataset.Fields[i]);
                                insertCommand.Parameters.AddWithValue("@download_time", dataset.DownloadTime);
                                insertCommand.Parameters.AddWithValue("@value", row.Values[i]);

                                var rowsAffected = insertCommand.ExecuteNonQuery();
                                if (rowsAffected > 0)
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
                    SELECT download_time, value 
                    FROM points 
                    WHERE scope=@scope AND item_key=@item_key AND field=@field AND download_time>=@from 
                    ORDER BY download_time", connection);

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
        /// Deletes all stored history points.
        /// </summary>
        public void ClearAll()
        {
            try
            {
                using var connection = new SQLiteConnection(_connectionString);
                connection.Open();

                using var command = new SQLiteCommand("DELETE FROM points", connection);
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
                "SELECT MIN(download_time) FROM points WHERE download_time >= @from AND download_time < @to", connection))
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
                    DELETE FROM points
                    WHERE download_time >= @start AND download_time < @end
                      AND download_time < (
                        SELECT MAX(p2.download_time) FROM points p2
                        WHERE p2.scope = points.scope AND p2.item_key = points.item_key AND p2.field = points.field
                          AND p2.download_time >= (points.download_time / @bucket) * @bucket
                          AND p2.download_time <  (points.download_time / @bucket + 1) * @bucket)",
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