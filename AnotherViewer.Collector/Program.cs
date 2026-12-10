using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Ledger;

namespace AnotherViewer.Collector
{
    /// <summary>
    /// Headless history collector. Watches TSM's AppData.lua and saves every new snapshot into the
    /// shared history database (%APPDATA%\TsmViewer\history.db) while the viewer is closed.
    ///
    /// Usage: AnotherViewer.Collector [--file &lt;AppData.lua&gt;] [--db &lt;history.db&gt;] [--once] [--poll-minutes N] [--test-toast] [--no-tray]
    /// --test-toast shows one Windows toast and exits (to check that notifications work).
    /// A tray icon (status, open viewer, check now, pause, exit) is shown unless --once, --test-toast or --no-tray is given.
    /// Read-only on the WoW folder. No network access.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            var options = Options.Parse(args);
            var settings = new SettingsManager(SettingsManager.DefaultFilePath);
            settings.Load();

            var logDir = FileLoggerProvider.DefaultDirectory;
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

            // Ctrl+C, logoff and shutdown stop the loop cleanly instead of killing it mid-write
            using var stop = new CancellationTokenSource();
            using var onInterrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; stop.Cancel(); });
            using var onTerminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; stop.Cancel(); });

            var status = new CollectorStatus();
            using var checkNow = new AutoResetEvent(false);   // Check now while still looking for AppData.lua
            SnapshotCollector? collector = null;

            int Work()
            {
              try
              {
                var file = options.File ?? ResolveDataFile(logger, settings);
                if (file == null)
                {
                    if (options.Once)
                    {
                        logger.LogError("No AppData.lua found. Open the viewer once to choose it, or pass --file.");
                        return 2;
                    }
                    // Started at logon before WoW/TSM is installed or its drive is mounted: keep looking instead of
                    // exiting, or nothing would be recorded until the next logon
                    logger.LogWarning("No AppData.lua found yet; looking again every {Minutes} min (choose it in the viewer, or pass --file)",
                        options.PollMinutes);
                    status.Waiting();
                    var waitHandles = new[] { stop.Token.WaitHandle, checkNow };
                    while (file == null)
                    {
                        if (WaitHandle.WaitAny(waitHandles, TimeSpan.FromMinutes(options.PollMinutes)) == 0)
                            return 0;
                        file = ResolveDataFile(logger, settings);
                    }
                    logger.LogInformation("Found {File}", file);
                }

                using var store = options.Database != null
                    ? new HistoryStore(options.Database, logger)
                    : new HistoryStore(logger);

                // Names make alert messages readable (the viewer's richer name sources are not needed here)
                // Names make alert messages readable; vendor prices let the vendor-flip rule fire while the viewer is closed
                string namesPath = settings.Current.ItemNamesCsvPath;
                string metaPath = settings.Current.ItemMetaCsvPath;
                var builder = ItemTableBuilder.FromCsv(namesPath, metaPath);

                collector = new SnapshotCollector(file, store, logger, builder) { Notifier = new ToastNotifier(logger, settings), Status = status };
                var active = collector;
                string? retentionText = null;
                void ApplyRetention()
                {
                    var retention = RetentionPolicy.FromSettings(settings.Current);
                    string text = retention == null ? "keep full history"
                        : $"{retention.FullResolutionDays} days full, {retention.DailyDays} days daily";
                    if (text != retentionText)
                    {
                        if (retention == null)
                            logger.LogInformation("Keep full history is on: history is never thinned");
                        else if (retention.FullResolutionDays != settings.Current.HistoryFullResolutionDays
                                 || retention.DailyDays != settings.Current.HistoryDailyDays)
                            logger.LogWarning("Invalid retention settings; using defaults (7 days full, 90 days daily)");
                        else if (retentionText != null)
                            logger.LogInformation("Retention changed: {Retention}", text);
                        retentionText = text;
                    }
                    active.Retention = retention;
                }
                ApplyRetention();
                var ledger = new LedgerSync(store, settings, logger);   // TSM accounting and net worth, imported when the file changes

                // The viewer edits settings.json while the collector runs: pick up a new data file, item names and
                // retention before every collection instead of only at the next logon
                active.BeforeCycle = () =>
                {
                    settings.Load();
                    ApplyRetention();
                    ledger.ImportIfChanged(active.File);   // never throws
                    if (options.File == null)
                    {
                        var configured = settings.Current.TsmAppDataPath;
                        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
                            active.Reconfigure(configured);
                        else if (!File.Exists(active.File) && PathLocator.FindAllAppDataFiles(logger) is { Count: > 0 } found)
                            active.Reconfigure(found[0]);
                    }
                    if (!string.Equals(settings.Current.ItemNamesCsvPath, namesPath, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(settings.Current.ItemMetaCsvPath, metaPath, StringComparison.OrdinalIgnoreCase))
                    {
                        namesPath = settings.Current.ItemNamesCsvPath;
                        metaPath = settings.Current.ItemMetaCsvPath;
                        active.Reconfigure(active.File, ItemTableBuilder.FromCsv(namesPath, metaPath));
                        logger.LogInformation("Item data reloaded from {Names} and {Meta}", namesPath, metaPath);
                    }
                };

                ledger.ImportIfChanged(active.File);
                active.CollectIfChanged();
                active.ThinIfDue();

                if (options.Once)
                    return 0;

                logger.LogInformation("Collector watching {File} (poll every {Minutes} min)", file, options.PollMinutes);
                active.Run(TimeSpan.FromMinutes(options.PollMinutes), stop.Token);
                return 0;
              }
              catch (Exception ex)
              {
                logger.LogError(ex, "Collector failed");
                return 1;
              }
            }

            if (options.Once || options.NoTray)
                return Work();

            // Tray: the message loop runs here (STA), the collection loop on a worker thread
            CollectorTray? tray = null;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                tray = new CollectorTray(status,
                    checkNow: () => { checkNow.Set(); collector?.RequestCheck(); },
                    setPaused: paused =>
                    {
                        if (collector != null) collector.Paused = paused;
                        else status.Paused = paused;
                    },
                    settings, exit: () => stop.Cancel(), logger);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Tray icon unavailable; collecting without it");
                tray?.Dispose();
                return Work();
            }

            using (tray)
            {
                var sync = SynchronizationContext.Current!;
                int exitCode = 0;
                var worker = new Thread(() =>
                {
                    try { exitCode = Work(); }
                    finally
                    {
                        // the loop ended (Exit, Ctrl+C, log-off or an error): remove the icon and end the message loop
                        sync.Post(_ => { tray.Dispose(); Application.ExitThread(); }, null);
                    }
                }) { Name = "Collector loop" };

                SessionEndingEventHandler onSessionEnding = (_, _) => stop.Cancel();
                SystemEvents.SessionEnding += onSessionEnding;
                Application.ApplicationExit += (_, _) => stop.Cancel();
                worker.Start();
                Application.Run();
                SystemEvents.SessionEnding -= onSessionEnding;
                stop.Cancel();
                if (!worker.Join(TimeSpan.FromSeconds(30)))
                    logger.LogWarning("The collection loop did not stop within 30 s; exiting anyway");
                return exitCode;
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

    internal sealed record Options(string? File, string? Database, bool Once, double PollMinutes, bool TestToast = false, bool NoTray = false)
    {
        public static Options Parse(string[] args)
        {
            string? file = null, db = null;
            bool once = false, testToast = false, noTray = false;
            double poll = 5;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--file" when i + 1 < args.Length: file = args[++i]; break;
                    case "--db" when i + 1 < args.Length: db = args[++i]; break;
                    case "--once": once = true; break;
                    case "--test-toast": testToast = true; break;
                    case "--no-tray": noTray = true; break;
                    case "--poll-minutes" when i + 1 < args.Length && double.TryParse(args[i + 1], out var m) && m > 0:
                        poll = m; i++; break;
                }
            }

            return new Options(file, db, once, poll, testToast, noTray);
        }
    }
}
