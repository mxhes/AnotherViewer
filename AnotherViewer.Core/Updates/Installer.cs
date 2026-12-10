using System.Security;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;

namespace AnotherViewer.Core.Updates
{
    public sealed record InstallOptions(bool StartMenu, bool Desktop, bool Collector);

    public sealed record InstallResult(bool Ok, string? Error, string? ViewerExe);

    /// <summary>The parts of an install that touch processes, COM and schtasks; faked in tests.</summary>
    public interface IInstallSystem
    {
        bool IsViewerRunningFrom(string appDir);
        /// <summary>Ends the collector task and the collector processes running from that folder; waits up to <paramref name="wait"/> for them to exit.</summary>
        void StopCollector(string collectorDir, TimeSpan wait);
        void CreateShortcut(string lnkPath, string target, string workingDir);
        /// <summary>Creates (replacing) the logon task from the XML and starts it.</summary>
        void RegisterCollectorTask(string taskXml);
        void RemoveCollectorTask();
        string StartMenuShortcut { get; }
        string DesktopShortcut { get; }
    }

    /// <summary>The logon task of the collector; matches the settings of scripts\Install-Collector.ps1.</summary>
    public static class CollectorTaskXml
    {
        public const string TaskName = "AnotherViewer Collector";
        public const string Description = "Saves TSM price snapshots to the AnotherViewer history database.";

        public static string Build(string userId, string collectorDir)
        {
            XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            var doc = new XDocument(new XDeclaration("1.0", "UTF-16", null),
                new XElement(ns + "Task", new XAttribute("version", "1.2"),
                    new XElement(ns + "RegistrationInfo", new XElement(ns + "Description", Description)),
                    new XElement(ns + "Triggers",
                        new XElement(ns + "LogonTrigger", new XElement(ns + "Enabled", "true"), new XElement(ns + "UserId", userId))),
                    new XElement(ns + "Principals",
                        new XElement(ns + "Principal", new XAttribute("id", "Author"),
                            new XElement(ns + "UserId", userId),
                            new XElement(ns + "LogonType", "InteractiveToken"),
                            new XElement(ns + "RunLevel", "LeastPrivilege"))),
                    new XElement(ns + "Settings",
                        new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                        new XElement(ns + "DisallowStartIfOnBatteries", "false"),
                        new XElement(ns + "StopIfGoingOnBatteries", "false"),
                        new XElement(ns + "AllowHardTerminate", "true"),
                        new XElement(ns + "StartWhenAvailable", "true"),
                        new XElement(ns + "AllowStartOnDemand", "true"),
                        new XElement(ns + "Enabled", "true"),
                        new XElement(ns + "ExecutionTimeLimit", "PT0S"),
                        new XElement(ns + "RestartOnFailure", new XElement(ns + "Interval", "PT5M"), new XElement(ns + "Count", "5"))),
                    new XElement(ns + "Actions", new XAttribute("Context", "Author"),
                        new XElement(ns + "Exec",
                            new XElement(ns + "Command", Path.Combine(collectorDir, InstallPrompt.CollectorExeName)),
                            new XElement(ns + "WorkingDirectory", collectorDir)))));
            using var writer = new Utf16StringWriter();
            doc.Save(writer);
            return writer.ToString();
        }

        private sealed class Utf16StringWriter : StringWriter
        {
            public override System.Text.Encoding Encoding => System.Text.Encoding.Unicode;
        }
    }

    /// <summary>
    /// Installs an unzipped release (folders app and collector) into the install root: copies next to the install, swaps
    /// the folders, and rolls back when something fails so the previous install stays usable. Never kills the installed viewer.
    /// </summary>
    public sealed class Installer
    {
        private static readonly string[] Folders = { "app", "collector" };
        private readonly IInstallSystem _system;
        private readonly ILogger? _logger;
        private readonly string _root;
        private readonly string _dataDir;

        public Installer(IInstallSystem system, ILogger? logger, string? installRoot = null, string? dataDir = null)
        {
            _system = system;
            _logger = logger;
            _root = Path.GetFullPath(installRoot ?? InstallLayout.DefaultInstallRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            _dataDir = dataDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TsmViewer");
        }

        public InstallResult Install(string sourceRoot, InstallOptions options)
        {
            var wanted = options.Collector ? Folders : new[] { "app" };
            // 0. never touch anything while the installed viewer runs
            if (_system.IsViewerRunningFrom(Path.Combine(_root, "app")))
                return new InstallResult(false, "Close the running AnotherViewer first.", null);
            foreach (var f in wanted)
                if (!Directory.Exists(Path.Combine(sourceRoot, f)))
                    return new InstallResult(false, $"The folder '{f}' is missing next to the viewer; unzip the whole release first.", null);

            try
            {
                Directory.CreateDirectory(_root);
                // 1. leftovers of an earlier attempt or update
                foreach (var f in Folders)
                {
                    DeleteQuietly(Path.Combine(_root, f + ".install"));
                    DeleteQuietly(Path.Combine(_root, f + ".old"));
                }
                foreach (var entry in Directory.GetFileSystemEntries(_root, "*.failed"))
                    DeleteQuietly(entry);

                // 2. copy next to the install
                try
                {
                    foreach (var f in wanted)
                        CopyTree(Path.Combine(sourceRoot, f), Path.Combine(_root, f + ".install"));
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Install: copy failed");
                    CleanInstallFolders();
                    return new InstallResult(false, "Copying the files failed: " + ex.Message, null);
                }

                // 3. the collector's files are in use while it runs
                if (options.Collector)
                    _system.StopCollector(Path.Combine(_root, "collector"), TimeSpan.FromSeconds(10));

                // 4. swap
                var swapped = new List<string>();
                try
                {
                    foreach (var f in wanted)
                    {
                        var dst = Path.Combine(_root, f);
                        if (Directory.Exists(dst))
                            Directory.Move(dst, dst + ".old");
                        swapped.Add(f);
                        Directory.Move(dst + ".install", dst);
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Install: swap failed");
                    Rollback(swapped);
                    CleanInstallFolders();
                    return new InstallResult(false, "Replacing the installed files failed: " + ex.Message, null);
                }
                foreach (var f in wanted)
                    DeleteQuietly(Path.Combine(_root, f + ".old"));

                // 5. shortcuts, 6. task
                var exe = Path.Combine(_root, "app", InstallPrompt.ViewerExeName);
                var appDir = Path.Combine(_root, "app");
                var problems = new List<string>();
                if (options.StartMenu)
                    Try(() => _system.CreateShortcut(_system.StartMenuShortcut, exe, appDir), "Start Menu shortcut", problems);
                if (options.Desktop)
                    Try(() => _system.CreateShortcut(_system.DesktopShortcut, exe, appDir), "Desktop shortcut", problems);
                if (options.Collector)
                    Try(() => _system.RegisterCollectorTask(CollectorTaskXml.Build(Environment.UserDomainName + "\\" + Environment.UserName, Path.Combine(_root, "collector"))),
                        "collector task", problems);

                // 7. the caller starts the installed viewer
                return new InstallResult(true, problems.Count == 0 ? null : "Installed, but could not create: " + string.Join(", ", problems), exe);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Install failed");
                CleanInstallFolders();
                return new InstallResult(false, ex.Message, null);
            }
        }

        /// <summary>What Uninstall removes, for the confirmation dialog.</summary>
        public IReadOnlyList<string> UninstallTargets(bool includeData)
        {
            var list = new List<string> { _root, _system.StartMenuShortcut, _system.DesktopShortcut, "Scheduled task: " + CollectorTaskXml.TaskName };
            if (includeData)
                list.Add(_dataDir);
            return list;
        }

        /// <summary>Everything but the install folder, which the running viewer cannot delete from under itself.</summary>
        public void UninstallExceptRoot(bool includeData)
        {
            Try(() => _system.RemoveCollectorTask(), "collector task", null);
            Try(() => _system.StopCollector(Path.Combine(_root, "collector"), TimeSpan.FromSeconds(10)), "collector process", null);
            foreach (var lnk in new[] { _system.StartMenuShortcut, _system.DesktopShortcut })
                Try(() => File.Delete(lnk), lnk, null);
            if (includeData)
                Try(() => { if (Directory.Exists(_dataDir)) Directory.Delete(_dataDir, true); }, "settings and history", null);
        }

        private void Try(Action action, string what, List<string>? problems)
        {
            try { action(); }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Install: {What} failed", what);
                problems?.Add(what);
            }
        }

        private void Rollback(List<string> swapped)
        {
            foreach (var f in swapped)
            {
                var dst = Path.Combine(_root, f);
                try
                {
                    if (Directory.Exists(dst + ".old"))
                    {
                        if (Directory.Exists(dst))
                            Directory.Delete(dst, true);
                        Directory.Move(dst + ".old", dst);
                    }
                }
                catch (Exception ex) { _logger?.LogError(ex, "Install: rollback of {Folder} failed", f); }
            }
        }

        private void CleanInstallFolders()
        {
            foreach (var f in Folders)
                DeleteQuietly(Path.Combine(_root, f + ".install"));
        }

        private static void DeleteQuietly(string path)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, true);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { }
        }

        private static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from))
            {
                var target = Path.Combine(to, Path.GetFileName(file));
                File.Copy(file, target, true);
                RemoveDownloadMark(target);
            }
            foreach (var dir in Directory.GetDirectories(from))
                CopyTree(dir, Path.Combine(to, Path.GetFileName(dir)));
        }

        /// <summary>Deletes the "downloaded from the internet" mark (alternate data stream) of a file we copied; the user chose Install.</summary>
        private static void RemoveDownloadMark(string file)
        {
            try { File.Delete(file + ":Zone.Identifier"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
        }
    }
}
