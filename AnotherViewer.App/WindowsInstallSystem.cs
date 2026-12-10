using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.App
{
    /// <summary>The real processes, shortcuts and Task Scheduler calls behind <see cref="Installer"/>.</summary>
    public sealed class WindowsInstallSystem : IInstallSystem
    {
        public string StartMenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "AnotherViewer.lnk");
        public string DesktopShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "AnotherViewer.lnk");

        public bool IsViewerRunningFrom(string appDir)
        {
            var exe = Path.Combine(appDir, InstallPrompt.ViewerExeName);
            foreach (var p in Process.GetProcessesByName("AnotherViewer.App"))
            {
                using (p)
                {
                    if (p.Id == Environment.ProcessId) continue;
                    if (PathOf(p) is { } path && string.Equals(path, exe, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        public void StopCollector(string collectorDir, TimeSpan wait)
        {
            RunSchtasks($"/End /TN \"{CollectorTaskXml.TaskName}\"");
            var exe = Path.Combine(collectorDir, InstallPrompt.CollectorExeName);
            foreach (var p in Process.GetProcessesByName("AnotherViewer.Collector"))
            {
                using (p)
                {
                    try
                    {
                        if (PathOf(p) is { } path && string.Equals(path, exe, StringComparison.OrdinalIgnoreCase))
                        {
                            p.Kill();
                            p.WaitForExit((int)wait.TotalMilliseconds);
                        }
                    }
                    catch (Exception) { /* already gone, or not ours to stop */ }
                }
            }
        }

        public void CreateShortcut(string lnkPath, string target, string workingDir)
        {
            var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is not available.");
            dynamic shell = Activator.CreateInstance(type)!;
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
            dynamic link = shell.CreateShortcut(lnkPath);
            link.TargetPath = target;
            link.WorkingDirectory = workingDir;
            link.Description = "AnotherViewer";
            link.Save();
        }

        public void RegisterCollectorTask(string taskXml)
        {
            var file = Path.Combine(Path.GetTempPath(), "anotherviewer-task-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(file, taskXml, Encoding.Unicode);
            try
            {
                var (code, output) = RunSchtasks($"/Create /TN \"{CollectorTaskXml.TaskName}\" /XML \"{file}\" /F");
                if (code != 0)
                    throw new InvalidOperationException("schtasks /Create failed: " + output.Trim());
                RunSchtasks($"/Run /TN \"{CollectorTaskXml.TaskName}\"");
            }
            finally
            {
                try { File.Delete(file); } catch { }
            }
        }

        public void RemoveCollectorTask()
        {
            RunSchtasks($"/End /TN \"{CollectorTaskXml.TaskName}\"");
            RunSchtasks($"/Delete /TN \"{CollectorTaskXml.TaskName}\" /F");
        }

        private static string? PathOf(Process p)
        {
            try { return p.MainModule?.FileName; }
            catch (Exception) { return null; } // access denied (another user's / elevated process)
        }

        private static (int Code, string Output) RunSchtasks(string args)
        {
            var psi = new ProcessStartInfo("schtasks.exe", args)
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, output);
        }
    }
}
