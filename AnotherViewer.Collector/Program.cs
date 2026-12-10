using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;

namespace AnotherViewer.Collector
{
    /// <summary>
    /// Headless history collector. Watches TSM's AppData.lua and saves every new snapshot into the
    /// shared history database (%APPDATA%\TsmViewer\history.db) while the viewer is closed.
    ///
    /// Usage: AnotherViewer.Collector [--file &lt;AppData.lua&gt;] [--db &lt;history.db&gt;] [--once] [--poll-minutes N] [--test-toast]
    /// --test-toast shows one Windows toast and exits (to check that notifications work).
    /// Read-only on the WoW folder. No network access.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            var options = Options.Parse(args);
            var settings = new SettingsManager(SettingsManager.DefaultFilePath);
            settings.Load();

            var logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TsmViewer", "logs");
            using var factory = LoggerFactory.Create(b => b
                .SetMinimumLevel(LogLevel.Information)
                .AddProvider(new FileLoggerProvider(logDir, "collector")));
            var logger = factory.CreateLogger("Collector");

            if (options.TestToast)
            {
                new ToastNotifier(logger, settings).Show(new ToastMessage("AnotherViewer", "Test notification from the collector"));
                Thread.Sleep(3000);   // give the toast time to reach the shell before the process exits
                return 0;
            }

            // One collector at a time
            using var mutex = new Mutex(true, MutexCollectorProbe.CollectorMutexName, out bool isFirst);
            if (!isFirst)
            {
                logger.LogInformation("Another collector is already running; exiting");
                return 0;
            }

            try
            {
                var file = options.File ?? ResolveDataFile(logger, settings);
                if (file == null)
                {
                    logger.LogError("No AppData.lua found. Open the viewer once to choose it, or pass --file.");
                    return 2;
                }

                using var store = options.Database != null
                    ? new HistoryStore(options.Database, logger)
                    : new HistoryStore(logger);

                var retention = RetentionPolicy.FromSettings(settings.Current);
                if (retention == null)
                    logger.LogInformation("Keep full history is on: history is never thinned");
                else if (retention.FullResolutionDays != settings.Current.HistoryFullResolutionDays
                         || retention.DailyDays != settings.Current.HistoryDailyDays)
                    logger.LogWarning("Invalid retention settings; using defaults (7 days full, 90 days daily)");

                // Names make alert messages readable (the viewer's richer name sources are not needed here)
                var builder = new ItemTableBuilder(new CsvItemNameProvider(settings.Current.ItemNamesCsvPath));

                var collector = new SnapshotCollector(file, store, logger, builder) { Retention = retention, Notifier = new ToastNotifier(logger, settings) };
                collector.CollectIfChanged();
                collector.ThinIfDue();

                if (options.Once)
                    return 0;

                logger.LogInformation("Collector watching {File} (poll every {Minutes} min)", file, options.PollMinutes);

                // Ctrl+C, logoff and shutdown stop the loop cleanly instead of killing it mid-write
                using var stop = new CancellationTokenSource();
                using var onInterrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; stop.Cancel(); });
                using var onTerminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; stop.Cancel(); });
                collector.Run(TimeSpan.FromMinutes(options.PollMinutes), stop.Token);
                return 0;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Collector failed");
                return 1;
            }
        }

        private static string? ResolveDataFile(ILogger logger, SettingsManager settings)
        {
            settings.Load();
            var configured = settings.Current.TsmAppDataPath;
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
                return configured;

            var found = PathLocator.FindAllAppDataFiles(logger);
            return found.Count > 0 ? found[0] : null;
        }
    }

    internal sealed record Options(string? File, string? Database, bool Once, double PollMinutes, bool TestToast = false)
    {
        public static Options Parse(string[] args)
        {
            string? file = null, db = null;
            bool once = false, testToast = false;
            double poll = 5;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--file" when i + 1 < args.Length: file = args[++i]; break;
                    case "--db" when i + 1 < args.Length: db = args[++i]; break;
                    case "--once": once = true; break;
                    case "--test-toast": testToast = true; break;
                    case "--poll-minutes" when i + 1 < args.Length && double.TryParse(args[i + 1], out var m) && m > 0:
                        poll = m; i++; break;
                }
            }

            return new Options(file, db, once, poll, testToast);
        }
    }
}
