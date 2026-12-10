using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core;

namespace AnotherViewer.Collector
{
    /// <summary>
    /// Tray icon of the collector: status, open viewer, check now, notifications and pause switches, logs, exit.
    /// Must be created and disposed on the thread that runs the WinForms message loop.
    /// </summary>
    internal sealed class CollectorTray : IDisposable
    {
        /// <summary>The viewer installed next to the collector (<c>...\collector</c> and <c>...\app</c>).</summary>
        public static string ViewerPath { get; } =
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "app", "AnotherViewer.App.exe"));

        private readonly CollectorStatus _status;
        private readonly Action _checkNow;
        private readonly Action<bool> _setPaused;
        private readonly SettingsManager _settings;
        private readonly ILogger _logger;
        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem _statusItem = new ToolStripMenuItem { Enabled = false };
        private readonly ToolStripMenuItem _openViewer = new ToolStripMenuItem("Open viewer");
        private readonly ToolStripMenuItem _toasts = new ToolStripMenuItem("Windows notifications");
        private readonly ToolStripMenuItem _pause = new ToolStripMenuItem("Pause collecting");
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 30_000 };
        private readonly Icon? _ownedIcon;

        public CollectorTray(CollectorStatus status, Action checkNow, Action<bool> setPaused,
            SettingsManager settings, Action exit, ILogger logger)
        {
            _status = status;
            _checkNow = checkNow;
            _setPaused = setPaused;
            _settings = settings;
            _logger = logger;

            var checkItem = new ToolStripMenuItem("Check now");
            checkItem.Click += (_, _) => { _checkNow(); RefreshTooltip(); };
            _openViewer.Click += (_, _) => OpenViewer();
            _toasts.Click += (_, _) => ToggleToasts();
            _pause.Click += (_, _) => { _setPaused(!_status.Paused); RefreshTooltip(); };
            var logs = new ToolStripMenuItem("Open logs folder");
            logs.Click += (_, _) => OpenLogs();
            var exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += (_, _) => exit();

            _menu.Items.AddRange(new ToolStripItem[]
            {
                _statusItem, new ToolStripSeparator(),
                _openViewer, checkItem, new ToolStripSeparator(),
                _toasts, _pause, new ToolStripSeparator(),
                logs, exitItem,
            });
            _menu.Opening += (_, _) => RefreshMenu();

            try
            {
                if (File.Exists(ViewerPath))
                    _ownedIcon = Icon.ExtractAssociatedIcon(ViewerPath);
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read the viewer icon"); }

            _icon = new NotifyIcon
            {
                Icon = _ownedIcon ?? SystemIcons.Application,
                ContextMenuStrip = _menu,
                Text = TrayText.Tooltip(_status),
                Visible = true,
            };
            _icon.DoubleClick += (_, _) => OpenViewer();

            _timer.Tick += (_, _) => RefreshTooltip();
            _timer.Start();
        }

        private void RefreshTooltip() => _icon.Text = TrayText.Tooltip(_status);

        private void RefreshMenu()
        {
            _settings.Load();
            _statusItem.Text = TrayText.StatusLine(_status, DateTimeOffset.Now);
            _openViewer.Visible = File.Exists(ViewerPath);
            _toasts.Checked = _settings.Current.ToastsEnabled;
            _pause.Checked = _status.Paused;
            RefreshTooltip();
        }

        private void OpenViewer()
        {
            if (!File.Exists(ViewerPath))
                return;
            try { Process.Start(new ProcessStartInfo(ViewerPath) { UseShellExecute = true }); }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not start the viewer"); }
        }

        private void ToggleToasts()
        {
            _settings.Load();
            _settings.Current.ToastsEnabled = !_settings.Current.ToastsEnabled;
            _settings.Save();
            _logger.LogInformation("Windows notifications {State}", _settings.Current.ToastsEnabled ? "on" : "off");
        }

        private void OpenLogs()
        {
            try
            {
                var dir = FileLoggerProvider.DefaultDirectory;
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", dir);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not open the logs folder"); }
        }

        public void Dispose()
        {
            _timer.Stop();
            _timer.Dispose();
            _icon.Visible = false;   // otherwise a ghost icon stays until the mouse moves over it
            _icon.Dispose();
            _menu.Dispose();
            _ownedIcon?.Dispose();
        }
    }
}
