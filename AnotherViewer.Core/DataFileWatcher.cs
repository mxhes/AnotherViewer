using System;
using System.IO;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Watches one data file for a new version. The file can arrive by an in-place write, by being
    /// renamed over the old one, or by being deleted and created again; all three count as a change
    /// (a plain delete does not).
    /// </summary>
    public static class DataFileWatcher
    {
        /// <summary>Starts watching <paramref name="filePath"/>; null when its folder does not exist.</summary>
        public static FileSystemWatcher? Watch(string filePath, Action onChange)
        {
            var directory = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return null;

            var watcher = new FileSystemWatcher(directory, Path.GetFileName(filePath))
            {
                // FileName is what makes Created and Renamed events arrive at all
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            watcher.Changed += (_, _) => onChange();
            watcher.Created += (_, _) => onChange();
            watcher.Renamed += (_, _) => onChange();
            return watcher;
        }
    }
}
