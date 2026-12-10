using System.Diagnostics;

namespace AnotherViewer.Core.Updates
{
    public enum InstallPromptKind { None, FreshInstall, UpdateInstalled, AlreadyInstalled }

    /// <summary>Decides whether a viewer started from an unzipped release should offer to install itself.</summary>
    public static class InstallPrompt
    {
        public const string ViewerExeName = "AnotherViewer.App.exe";
        public const string CollectorExeName = "AnotherViewer.Collector.exe";

        /// <param name="baseDirectory">The folder the running viewer starts from (its "app" folder).</param>
        /// <param name="installed">The version in &lt;root&gt;\app, null when there is none or it cannot be read.</param>
        public static InstallPromptKind Decide(string baseDirectory, AppVersion running, AppVersion? installed,
            IReadOnlyCollection<string> dismissed, string? installRoot = null)
        {
            if (string.IsNullOrWhiteSpace(baseDirectory))
                return InstallPromptKind.None;
            if (InstallLayout.TryResolve(baseDirectory, out _, out _, installRoot))
                return InstallPromptKind.None;
            var full = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parent = Path.GetDirectoryName(full);
            if (parent == null || !string.Equals(Path.GetFileName(full), "app", StringComparison.OrdinalIgnoreCase)
                || !File.Exists(Path.Combine(parent, "collector", CollectorExeName)))
                return InstallPromptKind.None;
            var key = DismissKey(baseDirectory, running);
            foreach (var d in dismissed)
                if (string.Equals(d, key, StringComparison.OrdinalIgnoreCase))
                    return InstallPromptKind.None;

            if (installed == null)
            {
                var root = installRoot ?? InstallLayout.DefaultInstallRoot;
                return Directory.Exists(Path.Combine(root, "app")) ? InstallPromptKind.UpdateInstalled : InstallPromptKind.FreshInstall;
            }
            return running.IsNewerThan(installed.Value) ? InstallPromptKind.UpdateInstalled : InstallPromptKind.AlreadyInstalled;
        }

        public static string DismissKey(string baseDirectory, AppVersion running) =>
            Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + "|" + running;

        /// <summary>The version of the viewer installed in the root, null when missing or unreadable.</summary>
        public static AppVersion? InstalledVersion(string? installRoot = null)
        {
            try
            {
                var exe = Path.Combine(installRoot ?? InstallLayout.DefaultInstallRoot, "app", ViewerExeName);
                if (!File.Exists(exe))
                    return null;
                var text = FileVersionInfo.GetVersionInfo(exe).ProductVersion;
                if (text == null)
                    return null;
                var plus = text.IndexOf('+');
                if (plus >= 0)
                    text = text[..plus];
                return AppVersion.TryParse(text, out var v) ? v : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
