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
        private readonly object _lock = new();

        public FileLoggerProvider(string directory, string prefix = "anotherviewer")
        {
            _directory = directory;
            _prefix = prefix;
            Directory.CreateDirectory(directory);
        }

        public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

        public void Dispose() { }

        private void Write(string line)
        {
            try
            {
                var path = Path.Combine(_directory, $"{_prefix}-{DateTime.Now:yyyyMMdd}.log");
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
