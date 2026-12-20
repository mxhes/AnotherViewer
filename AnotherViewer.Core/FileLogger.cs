using System;
using System.IO;
using Microsoft.Extensions.Logging;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Minimal file logger writing to &lt;directory&gt;\&lt;prefix&gt;-yyyyMMdd.log (plan §3).
    /// </summary>
    public sealed class FileLoggerProvider : ILoggerProvider
    {
        private readonly string _directory;
        private readonly string _prefix;
        // shared by every provider in the process: the viewer's crash logger and main logger append to the same daily file
        private static readonly object _lock = new();

        /// <summary>The log folder the viewer, the collector and the updater share (%APPDATA%\TsmViewer\logs, kept from before the rename).</summary>
        public static string DefaultDirectory { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TsmViewer", "logs");

        /// <summary>Log files not written to for this many days are deleted when a logger starts.</summary>
        public const int RetentionDays = 30;

        public FileLoggerProvider(string directory, string prefix = "anotherviewer")
        {
            _directory = directory;
            _prefix = prefix;
            Directory.CreateDirectory(directory);
            PurgeOldLogs(directory, TimeSpan.FromDays(RetentionDays), DateTime.UtcNow);
        }

        /// <summary>
        /// Deletes every *.log file in <paramref name="directory"/> (viewer, collector and update logs alike) last written
        /// more than <paramref name="maxAge"/> before <paramref name="nowUtc"/>. Returns how many were deleted; never throws.
        /// </summary>
        public static int PurgeOldLogs(string directory, TimeSpan maxAge, DateTime nowUtc)
        {
            int deleted = 0;
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*.log"))
                {
                    try
                    {
                        if (nowUtc - File.GetLastWriteTimeUtc(file) > maxAge)
                        {
                            File.Delete(file);
                            deleted++;
                        }
                    }
                    catch
                    {
                        // in use or no access: try again next start
                    }
                }
            }
            catch
            {
                // folder missing or unreadable: nothing to clean
            }
            return deleted;
        }

        public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

        public void Dispose() { }

        private void Write(string line)
        {
            try
            {
                var path = Path.Combine(_directory, $"{_prefix}-{DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)}.log");
                lock (_lock)
                    File.AppendAllText(path, line + Environment.NewLine);
            }
            catch
            {
                // Logging must never crash the app.
            }
        }

        private sealed class FileLogger : ILogger
        {
            private readonly FileLoggerProvider _provider;
            private readonly string _category;

            public FileLogger(FileLoggerProvider provider, string category)
            {
                _provider = provider;
                _category = category;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
                Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel}] {_category}: {formatter(state, exception)}";
                if (exception != null) line += Environment.NewLine + exception;
                _provider.Write(line);
            }
        }
    }
}
