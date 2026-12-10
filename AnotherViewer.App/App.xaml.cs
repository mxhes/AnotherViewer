using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core;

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
            base.OnStartup(e);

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
