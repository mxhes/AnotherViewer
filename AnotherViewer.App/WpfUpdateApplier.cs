using System;
using System.Diagnostics;
using System.IO;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.App
{
    /// <summary>Starts Update-Install.ps1 from the staged release; it waits for this process to exit before it swaps the files.</summary>
    public sealed class WpfUpdateApplier : IUpdateApplier
    {
        public bool CanApply => InstallLayout.TryResolve(AppContext.BaseDirectory, out _, out _);

        public void Apply(string stagingPath, bool restart)
        {
            if (!InstallLayout.TryResolve(AppContext.BaseDirectory, out var appDir, out var collectorDir))
                throw new InvalidOperationException("This viewer is not running from an installed location.");

            var script = Path.Combine(stagingPath, "Update-Install.ps1");
            var args = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\" -ViewerPid {Environment.ProcessId}"
                + $" -AppDir \"{appDir}\" -StagingDir \"{stagingPath}\""
                + (collectorDir != null ? $" -CollectorDir \"{collectorDir}\"" : string.Empty)
                + (restart ? " -Restart" : string.Empty);
            Process.Start(new ProcessStartInfo("powershell.exe", args) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        }
    }
}
