using System;
using System.IO;

namespace AnotherViewer.Core.Updates
{
    /// <summary>
    /// Tells whether a folder is an installed viewer: its last segment is "app" (the layout Install-App.ps1 and the release
    /// zip use) and either a sibling folder "collector" exists or the folder sits directly in the install root
    /// (%USERPROFILE%\AnotherViewer). A Visual Studio / bin\Debug folder, a developer's publish\app or an unzipped download
    /// is not an install, so it is never overwritten by an update.
    /// </summary>
    public static class InstallLayout
    {
        public static string DefaultInstallRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AnotherViewer");

        public static bool TryResolve(string baseDirectory, out string appDir, out string? collectorDir, string? installRoot = null)
        {
            appDir = string.Empty;
            collectorDir = null;
            if (string.IsNullOrWhiteSpace(baseDirectory))
                return false;
            var full = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(Path.GetFileName(full), "app", StringComparison.OrdinalIgnoreCase))
                return false;
            var parent = Path.GetDirectoryName(full);
            if (parent == null)
                return false;
            var sibling = Path.Combine(parent, "collector");
            bool hasCollector = Directory.Exists(sibling);
            var root = Path.GetFullPath(installRoot ?? DefaultInstallRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            bool inInstallRoot = string.Equals(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), root, StringComparison.OrdinalIgnoreCase);
            if (!hasCollector && !inInstallRoot)
                return false;
            appDir = full;
            collectorDir = hasCollector ? sibling : null;
            return true;
        }
    }
}
