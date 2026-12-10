using System;
using System.IO;

namespace AnotherViewer.Core.Updates
{
    /// <summary>
    /// Tells whether a folder is an installed viewer: its last segment is "app" (the layout Install-App.ps1 and the release
    /// zip use). The collector, when installed, is the sibling folder "collector". A Visual Studio / bin\Debug folder is not
    /// an install, so a developer's build output is never overwritten by an update.
    /// </summary>
    public static class InstallLayout
    {
        public static bool TryResolve(string baseDirectory, out string appDir, out string? collectorDir)
        {
            appDir = string.Empty;
            collectorDir = null;
            if (string.IsNullOrWhiteSpace(baseDirectory))
                return false;
            var full = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(Path.GetFileName(full), "app", StringComparison.OrdinalIgnoreCase))
                return false;
            appDir = full;
            var parent = Path.GetDirectoryName(full);
            if (parent != null)
            {
                var sibling = Path.Combine(parent, "collector");
                if (Directory.Exists(sibling))
                    collectorDir = sibling;
            }
            return true;
        }
    }
}
