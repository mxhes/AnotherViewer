using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.App
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private ILogger? _crashLogger;

        /// <summary>Where the viewer, the collector and the updater write their logs (kept in TsmViewer from before the rename).</summary>
        private static string LogDirectory => FileLoggerProvider.DefaultDirectory;

        protected override void OnStartup(StartupEventArgs e)
        {
            try
            {
                var factory = LoggerFactory.Create(b => b.AddProvider(new FileLoggerProvider(LogDirectory, "anotherviewer")));
                _crashLogger = factory.CreateLogger("Unhandled");
            }
            catch
            {
                // no logging available; still show the dialog below
            }

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                _crashLogger?.LogCritical(args.ExceptionObject as Exception, "Fatal unhandled exception");
            // fire-and-forget refreshes (alerts, data health, model check) would otherwise fail without a trace
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                _crashLogger?.LogError(args.Exception, "Unobserved background task exception");
                args.SetObserved();
            };

            // StartupUri opens the main window in base.OnStartup, so the install question comes first. A bug in it must
            // never keep the viewer from starting.
            bool runThisCopy = true;
            try { runThisCopy = OfferInstall(); }
            catch (Exception ex)
            {
                _crashLogger?.LogError(ex, "Install prompt failed");
                ShutdownMode = ShutdownMode.OnLastWindowClose;
            }
            if (!runThisCopy)
            {
                Shutdown();
                return;
            }
            base.OnStartup(e);
        }

        /// <summary>Returns false when this copy should exit (the installed viewer was started instead, or it is starting).</summary>
        private bool OfferInstall()
        {
            var settings = new SettingsManager(SettingsManager.DefaultFilePath);
            settings.Load();
            var running = AppVersion.Current;
            var installed = InstallPrompt.InstalledVersion();
            var kind = InstallPrompt.Decide(AppContext.BaseDirectory, running, installed, settings.Current.InstallPromptDismissed);
            if (kind == InstallPromptKind.None)
                return true;

            // closing the dialog must not count as "last window closed" before the main window exists
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                ThemeManager.Apply(ThemeChoices.Parse(settings.Current.Theme));
                var root = InstallLayout.DefaultInstallRoot;
                var dialog = new InstallDialog(kind, running, installed, root);
                dialog.ShowDialog();
                if (dialog.DontAskAgain)
                {
                    settings.Current.InstallPromptDismissed.Add(InstallPrompt.DismissKey(AppContext.BaseDirectory, running));
                    settings.Save();
                }
                switch (dialog.Choice)
                {
                    case InstallChoice.StartInstalled:
                        return !StartViewer(Path.Combine(root, "app", InstallPrompt.ViewerExeName));
                    case InstallChoice.Install:
                        return !RunInstall(dialog.Options, root);
                    default:
                        return true;
                }
            }
            finally
            {
                ShutdownMode = ShutdownMode.OnLastWindowClose;
            }
        }

        /// <summary>Installs; returns true when the installed viewer was started (so this copy exits).</summary>
        private bool RunInstall(InstallOptions options, string root)
        {
            // AppContext.BaseDirectory is "...\app\"; the release root holds app and collector
            var source = Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))!;
            var installer = new Installer(new WindowsInstallSystem(), _crashLogger, root);
            while (true)
            {
                InstallResult result;
                using (new WaitCursor())
                    result = installer.Install(source, options);
                if (result.Ok)
                {
                    if (result.Error != null)
                        MessageBox.Show(result.Error, "AnotherViewer", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return StartViewer(result.ViewerExe!);
                }
                if (result.Error == "Close the running AnotherViewer first.")
                {
                    var again = MessageBox.Show(result.Error + "\n\nYes tries again, No runs this copy without installing.", "AnotherViewer",
                        MessageBoxButton.YesNo, MessageBoxImage.Information);
                    if (again == MessageBoxResult.Yes)
                        continue;
                    return false;
                }
                MessageBox.Show("The installation failed. Nothing was changed in your existing install.\n\n" + result.Error, "AnotherViewer",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private bool StartViewer(string exe)
        {
            try
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
                return true;
            }
            catch (Exception ex)
            {
                _crashLogger?.LogError(ex, "Could not start {Exe}", exe);
                MessageBox.Show("Could not start " + exe + ": " + ex.Message, "AnotherViewer", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private sealed class WaitCursor : IDisposable
        {
            public WaitCursor() { System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait; }
            public void Dispose() { System.Windows.Input.Mouse.OverrideCursor = null; }
        }

        // A bug in one handler should not take the whole viewer down with it
        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            _crashLogger?.LogError(e.Exception, "Unhandled UI exception");
            MessageBox.Show(
                "Something went wrong: " + e.Exception.Message + "\n\nDetails were written to the log in " + LogDirectory + ".",
                "AnotherViewer", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
