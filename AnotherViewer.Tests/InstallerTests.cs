using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.Tests
{
    public class InstallerTests : IDisposable
    {
        private readonly string _tmp = Path.Combine(Path.GetTempPath(), "av-inst-" + Guid.NewGuid().ToString("N"));
        private string Root => Path.Combine(_tmp, "AnotherViewer");
        private string Src => Path.Combine(_tmp, "unzipped");
        private string Data => Path.Combine(_tmp, "data");

        public InstallerTests()
        {
            Directory.CreateDirectory(_tmp);
            Write(Path.Combine(Src, "app", "AnotherViewer.App.exe"), "new-app");
            Write(Path.Combine(Src, "app", "lib", "a.dll"), "new-lib");
            Write(Path.Combine(Src, "collector", "AnotherViewer.Collector.exe"), "new-collector");
        }

        public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

        private static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        private sealed class FakeSystem : IInstallSystem
        {
            public string Base = "";
            public bool Running;
            public List<string> Calls = new();
            public Action<string>? OnStopCollector;
            public string? TaskXml;
            public string StartMenuShortcut => Path.Combine(Base, "StartMenu", "AnotherViewer.lnk");
            public string DesktopShortcut => Path.Combine(Base, "Desktop", "AnotherViewer.lnk");
            public bool IsViewerRunningFrom(string appDir) { Calls.Add("running?"); return Running; }
            public void StopCollector(string collectorDir, TimeSpan wait) { Calls.Add("stop"); OnStopCollector?.Invoke(collectorDir); }
            public void CreateShortcut(string lnkPath, string target, string workingDir)
            {
                Calls.Add("shortcut:" + Path.GetFileName(Path.GetDirectoryName(lnkPath)));
                Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
                File.WriteAllText(lnkPath, target);
            }
            public void RegisterCollectorTask(string taskXml) { Calls.Add("register"); TaskXml = taskXml; }
            public void RemoveCollectorTask() { Calls.Add("removeTask"); }
        }

        private FakeSystem NewSystem() => new() { Base = _tmp };
        private Installer NewInstaller(FakeSystem s) => new(s, null, Root, Data);
        private static readonly InstallOptions All = new(true, true, true);

        [Fact]
        public void Install_Fresh_CopiesBothFolders_CreatesShortcutsAndTask()
        {
            var sys = NewSystem();
            var result = NewInstaller(sys).Install(Src, All);

            Assert.True(result.Ok, result.Error);
            Assert.Equal(Path.Combine(Root, "app", "AnotherViewer.App.exe"), result.ViewerExe);
            Assert.Equal("new-lib", File.ReadAllText(Path.Combine(Root, "app", "lib", "a.dll")));
            Assert.True(File.Exists(Path.Combine(Root, "collector", "AnotherViewer.Collector.exe")));
            Assert.False(Directory.Exists(Path.Combine(Root, "app.install")));
            Assert.True(File.Exists(sys.StartMenuShortcut));
            Assert.True(File.Exists(sys.DesktopShortcut));
            Assert.Contains("register", sys.Calls);
            Assert.Contains(Path.Combine(Root, "collector", "AnotherViewer.Collector.exe"), sys.TaskXml);
        }

        [Fact]
        public void Install_RemovesTheDownloadMark()
        {
            var file = Path.Combine(Src, "app", "AnotherViewer.App.exe");
            try { File.WriteAllText(file + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); }
            catch { return; } // no alternate data streams on this file system
            Assert.True(File.Exists(file + ":Zone.Identifier"));

            var result = NewInstaller(NewSystem()).Install(Src, All);

            Assert.True(result.Ok, result.Error);
            Assert.False(File.Exists(Path.Combine(Root, "app", "AnotherViewer.App.exe:Zone.Identifier")));
            Assert.True(File.Exists(file + ":Zone.Identifier")); // the source is left alone
        }

        [Fact]
        public void Install_ViewerRunning_RefusesBeforeCopying()
        {
            var sys = NewSystem();
            sys.Running = true;
            var result = NewInstaller(sys).Install(Src, All);

            Assert.False(result.Ok);
            Assert.Equal("Close the running AnotherViewer first.", result.Error);
            Assert.False(Directory.Exists(Root));
            Assert.Equal(new[] { "running?" }, sys.Calls);
        }

        [Fact]
        public void Install_Update_StopsCollectorBeforeSwap_AndSwaps()
        {
            Write(Path.Combine(Root, "app", "AnotherViewer.App.exe"), "old-app");
            Write(Path.Combine(Root, "collector", "AnotherViewer.Collector.exe"), "old-collector");
            var sys = NewSystem();
            string? collectorSeenByStop = null;
            sys.OnStopCollector = dir => collectorSeenByStop = File.ReadAllText(Path.Combine(dir, "AnotherViewer.Collector.exe"));

            var result = NewInstaller(sys).Install(Src, All);

            Assert.True(result.Ok, result.Error);
            Assert.Equal("old-collector", collectorSeenByStop); // stopped while the old files were still in place
            Assert.Equal("new-collector", File.ReadAllText(Path.Combine(Root, "collector", "AnotherViewer.Collector.exe")));
            Assert.Equal("new-app", File.ReadAllText(Path.Combine(Root, "app", "AnotherViewer.App.exe")));
            Assert.False(Directory.Exists(Path.Combine(Root, "app.old")));
            Assert.False(Directory.Exists(Path.Combine(Root, "collector.old")));
            Assert.True(sys.Calls.IndexOf("stop") < sys.Calls.IndexOf("register"));
        }

        [Fact]
        public void Install_CopyFails_LeavesTheOldInstallUntouched()
        {
            Write(Path.Combine(Root, "app", "AnotherViewer.App.exe"), "old-app");
            var sys = NewSystem();
            // a locked source file makes the copy fail half-way
            using var locked = new FileStream(Path.Combine(Src, "collector", "AnotherViewer.Collector.exe"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var result = NewInstaller(sys).Install(Src, All);

            Assert.False(result.Ok);
            Assert.False(string.IsNullOrEmpty(result.Error));
            Assert.Equal("old-app", File.ReadAllText(Path.Combine(Root, "app", "AnotherViewer.App.exe")));
            Assert.False(Directory.Exists(Path.Combine(Root, "app.install")));
            Assert.False(Directory.Exists(Path.Combine(Root, "collector.install")));
            Assert.False(Directory.Exists(Path.Combine(Root, "app.old")));
            Assert.DoesNotContain("register", sys.Calls);
        }

        [Fact]
        public void Install_UntickedOptions_LeaveExistingThingsAlone()
        {
            Write(Path.Combine(Root, "collector", "AnotherViewer.Collector.exe"), "old-collector");
            var sys = NewSystem();

            var result = NewInstaller(sys).Install(Src, new InstallOptions(false, false, false));

            Assert.True(result.Ok, result.Error);
            Assert.Equal("old-collector", File.ReadAllText(Path.Combine(Root, "collector", "AnotherViewer.Collector.exe")));
            Assert.Equal("new-app", File.ReadAllText(Path.Combine(Root, "app", "AnotherViewer.App.exe")));
            Assert.DoesNotContain(sys.Calls, c => c.StartsWith("shortcut") || c == "register" || c == "removeTask" || c == "stop");
        }

        [Fact]
        public void Install_CleansLeftoversFirst()
        {
            Write(Path.Combine(Root, "app.old", "x.txt"), "x");
            Write(Path.Combine(Root, "collector.install", "x.txt"), "x");
            Write(Path.Combine(Root, "app.failed", "x.txt"), "x");

            var result = NewInstaller(NewSystem()).Install(Src, All);

            Assert.True(result.Ok, result.Error);
            Assert.False(Directory.Exists(Path.Combine(Root, "app.old")));
            Assert.False(Directory.Exists(Path.Combine(Root, "app.failed")));
            Assert.False(Directory.Exists(Path.Combine(Root, "collector.install")));
        }

        [Fact]
        public void CollectorTaskXml_MatchesTheScriptSettings()
        {
            var xml = CollectorTaskXml.Build(@"PC\Max & Co", @"C:\Users\m\AnotherViewer\collector");
            var doc = XDocument.Parse(xml);
            XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            string V(params string[] path) => path.Aggregate((XElement)doc.Root!, (e, n) => e.Element(ns + n)!).Value;

            Assert.Equal("Saves TSM price snapshots to the AnotherViewer history database.", V("RegistrationInfo", "Description"));
            Assert.Equal(@"PC\Max & Co", V("Triggers", "LogonTrigger", "UserId"));
            Assert.Equal(@"PC\Max & Co", V("Principals", "Principal", "UserId"));
            Assert.Equal("InteractiveToken", V("Principals", "Principal", "LogonType"));
            Assert.Equal("LeastPrivilege", V("Principals", "Principal", "RunLevel"));
            Assert.Equal("5", V("Settings", "RestartOnFailure", "Count"));
            Assert.Equal("PT5M", V("Settings", "RestartOnFailure", "Interval"));
            Assert.Equal("PT0S", V("Settings", "ExecutionTimeLimit"));
            Assert.Equal("IgnoreNew", V("Settings", "MultipleInstancesPolicy"));
            Assert.Equal("true", V("Settings", "StartWhenAvailable"));
            Assert.Equal("false", V("Settings", "DisallowStartIfOnBatteries"));
            Assert.Equal("false", V("Settings", "StopIfGoingOnBatteries"));
            Assert.Equal(@"C:\Users\m\AnotherViewer\collector\AnotherViewer.Collector.exe", V("Actions", "Exec", "Command"));
            Assert.Equal(@"C:\Users\m\AnotherViewer\collector", V("Actions", "Exec", "WorkingDirectory"));
        }

        [Fact]
        public void UninstallTargets_ListsOnlyTheRootShortcutsAndOptionallyData()
        {
            var sys = NewSystem();
            var installer = NewInstaller(sys);

            var without = installer.UninstallTargets(false);
            var with = installer.UninstallTargets(true);

            Assert.Contains(Root, without);
            Assert.Contains(sys.StartMenuShortcut, without);
            Assert.Contains(sys.DesktopShortcut, without);
            Assert.DoesNotContain(Data, without);
            Assert.Contains(Data, with);
            Assert.All(with.Where(t => t.Contains(Path.DirectorySeparatorChar)),
                t => Assert.True(new[] { Root, sys.StartMenuShortcut, sys.DesktopShortcut, Data }.Contains(t), t));
        }

        [Fact]
        public void UninstallExceptRoot_RemovesTaskShortcutsAndDataOnlyWhenAsked()
        {
            var sys = NewSystem();
            sys.CreateShortcut(sys.StartMenuShortcut, "x", "x");
            sys.CreateShortcut(sys.DesktopShortcut, "x", "x");
            Write(Path.Combine(Data, "settings.json"), "{}");
            Write(Path.Combine(Root, "app", "a.exe"), "a");

            NewInstaller(sys).UninstallExceptRoot(false);

            Assert.False(File.Exists(sys.StartMenuShortcut));
            Assert.False(File.Exists(sys.DesktopShortcut));
            Assert.Contains("removeTask", sys.Calls);
            Assert.True(Directory.Exists(Data));
            Assert.True(File.Exists(Path.Combine(Root, "app", "a.exe"))); // the root goes later, from a helper process

            NewInstaller(sys).UninstallExceptRoot(true);
            Assert.False(Directory.Exists(Data));
        }
    }
}
