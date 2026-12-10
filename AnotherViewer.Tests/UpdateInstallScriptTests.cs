using System;
using System.Diagnostics;
using System.IO;
using Xunit;

namespace AnotherViewer.Tests
{
    public class UpdateInstallScriptTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "av-upd-script-" + Guid.NewGuid().ToString("N"));
        private string AppDir => Path.Combine(_dir, "install", "app");
        private string CollectorDir => Path.Combine(_dir, "install", "collector");
        private string Staging => Path.Combine(_dir, "updates", "1.2.0", "staging");
        private string Log => Path.Combine(_dir, "update.log");

        public UpdateInstallScriptTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        private static string ScriptPath()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AnotherViewer.sln")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return Path.Combine(dir!.FullName, "scripts", "Update-Install.ps1");
        }

        private static void Write(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        private void MakeInstalled(bool collector = true)
        {
            Write(Path.Combine(AppDir, "AnotherViewer.App.exe"), "old app");
            Write(Path.Combine(AppDir, "old-only.txt"), "gone after the swap");
            if (collector)
                Write(Path.Combine(CollectorDir, "AnotherViewer.Collector.exe"), "old collector");
        }

        private void MakeStaged()
        {
            Write(Path.Combine(Staging, "app", "AnotherViewer.App.exe"), "new app");
            Write(Path.Combine(Staging, "app", "new-only.txt"), "new");
            Write(Path.Combine(Staging, "collector", "AnotherViewer.Collector.exe"), "new collector");
        }

        private static int ExitedPid()
        {
            using var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { CreateNoWindow = true, UseShellExecute = false })!;
            p.WaitForExit();
            return p.Id;
        }

        private int Run(int pid, bool withCollector = true, TimeSpan? timeout = null, string? workingDirectory = null, string extraArgs = "")
        {
            var args = $"-NoProfile -ExecutionPolicy Bypass -File \"{ScriptPath()}\" -ViewerPid {pid} -AppDir \"{AppDir}\" -StagingDir \"{Staging}\" -LogPath \"{Log}\" -SkipTask"
                + (withCollector ? $" -CollectorDir \"{CollectorDir}\"" : "") + extraArgs;
            using var p = Process.Start(new ProcessStartInfo("powershell.exe", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = workingDirectory ?? "" })!;
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            Assert.True(p.WaitForExit((int)(timeout ?? TimeSpan.FromSeconds(60)).TotalMilliseconds), "script did not finish");
            return p.ExitCode;
        }

        [Fact]
        public void Swap_ReplacesAppAndCollector_AndLeavesNoBackups()
        {
            MakeInstalled(); MakeStaged();

            Assert.Equal(0, Run(ExitedPid()));

            Assert.Equal("new app", File.ReadAllText(Path.Combine(AppDir, "AnotherViewer.App.exe")));
            Assert.True(File.Exists(Path.Combine(AppDir, "new-only.txt")));
            Assert.False(File.Exists(Path.Combine(AppDir, "old-only.txt")));
            Assert.Equal("new collector", File.ReadAllText(Path.Combine(CollectorDir, "AnotherViewer.Collector.exe")));
            Assert.False(Directory.Exists(AppDir + ".old"));
            Assert.False(Directory.Exists(CollectorDir + ".old"));
            Assert.False(Directory.Exists(Staging));
            Assert.False(Directory.Exists(Path.GetDirectoryName(Staging)), "the whole update folder goes, not just staging");
            Assert.Contains("updated", File.ReadAllText(Log), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Swap_Works_WhenTheScriptIsStartedWithTheAppFolderAsItsWorkingDirectory()
        {
            // the viewer is started from its own folder, and the updater it launches inherits that working directory
            MakeInstalled(); MakeStaged();

            Assert.Equal(0, Run(ExitedPid(), workingDirectory: AppDir));

            Assert.Equal("new app", File.ReadAllText(Path.Combine(AppDir, "AnotherViewer.App.exe")));
        }

        [Fact]
        public void Swap_Works_WhenTheCollectorFolderIsTheWorkingDirectory()
        {
            MakeInstalled(); MakeStaged();

            Assert.Equal(0, Run(ExitedPid(), workingDirectory: CollectorDir));

            Assert.Equal("new collector", File.ReadAllText(Path.Combine(CollectorDir, "AnotherViewer.Collector.exe")));
        }

        [Fact]
        public void Swap_CopesWithBracketsInThePaths_AndCopiesHiddenFiles()
        {
            MakeInstalled();
            Write(Path.Combine(Staging, "app", "AnotherViewer.App.exe"), "new app");
            var hidden = Path.Combine(Staging, "app", ".hidden");
            Write(hidden, "h");
            File.SetAttributes(hidden, FileAttributes.Hidden);
            Directory.CreateDirectory(Path.Combine(Staging, "app", "[sub]"));
            Write(Path.Combine(Staging, "app", "[sub]", "x.txt"), "x");

            Assert.Equal(0, Run(ExitedPid(), withCollector: false));

            Assert.True(File.Exists(Path.Combine(AppDir, ".hidden")));
            Assert.True(File.Exists(Path.Combine(AppDir, "[sub]", "x.txt")));
        }

        [Fact]
        public void FailedSwap_WithRestart_StartsTheOldViewerAgain()
        {
            MakeInstalled(); MakeStaged();
            // a real executable stands in for the viewer so that it can be started
            File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(AppDir, "AnotherViewer.App.exe"), overwrite: true);
            using var locked = new FileStream(Path.Combine(Staging, "collector", "AnotherViewer.Collector.exe"), FileMode.Open, FileAccess.Read, FileShare.None);

            Assert.Equal(1, Run(ExitedPid(), extraArgs: " -Restart"));

            Assert.True(File.Exists(Path.Combine(AppDir, "old-only.txt")), "the old install is back");
            Assert.Contains("viewer restarted", File.ReadAllText(Log), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void NoCollectorFolder_OnlyTheAppIsSwapped_AndNoCollectorFolderAppears()
        {
            MakeInstalled(collector: false); MakeStaged();

            Assert.Equal(0, Run(ExitedPid(), withCollector: false));

            Assert.Equal("new app", File.ReadAllText(Path.Combine(AppDir, "AnotherViewer.App.exe")));
            Assert.False(Directory.Exists(CollectorDir));
        }

        [Fact]
        public void CollectorPassedButNotInstalled_IsNotCreated()
        {
            MakeInstalled(collector: false); MakeStaged();

            Assert.Equal(0, Run(ExitedPid(), withCollector: true));

            Assert.False(Directory.Exists(CollectorDir));
        }

        [Fact]
        public void FailureHalfWay_RollsBack_AndKeepsTheOldVersionWorking()
        {
            MakeInstalled(); MakeStaged();
            // the app copy works, the collector copy cannot read this file: the swap fails after the app was replaced
            using var locked = new FileStream(Path.Combine(Staging, "collector", "AnotherViewer.Collector.exe"), FileMode.Open, FileAccess.Read, FileShare.None);

            Assert.Equal(1, Run(ExitedPid()));

            Assert.Equal("old app", File.ReadAllText(Path.Combine(AppDir, "AnotherViewer.App.exe")));
            Assert.True(File.Exists(Path.Combine(AppDir, "old-only.txt")));
            Assert.False(File.Exists(Path.Combine(AppDir, "new-only.txt")));
            Assert.Equal("old collector", File.ReadAllText(Path.Combine(CollectorDir, "AnotherViewer.Collector.exe")));
            Assert.False(Directory.Exists(AppDir + ".old"));
            Assert.False(Directory.Exists(CollectorDir + ".old"));
            Assert.Contains("rolled back", File.ReadAllText(Log), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void WaitsForTheViewerToExit_BeforeSwapping()
        {
            MakeInstalled(); MakeStaged();
            using var sleeper = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -Command Start-Sleep -Seconds 4") { CreateNoWindow = true, UseShellExecute = false })!;
            var started = DateTime.UtcNow;

            Assert.Equal(0, Run(sleeper.Id));

            Assert.True(sleeper.HasExited);
            Assert.True(DateTime.UtcNow - started >= TimeSpan.FromSeconds(2.5), "the swap must not start while the viewer still runs");
            Assert.Equal("new app", File.ReadAllText(Path.Combine(AppDir, "AnotherViewer.App.exe")));
        }
    }
}
