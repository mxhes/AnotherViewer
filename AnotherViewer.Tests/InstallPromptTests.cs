using System;
using System.IO;
using Xunit;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.Tests
{
    public class InstallPromptTests : IDisposable
    {
        private readonly string _tmp = Path.Combine(Path.GetTempPath(), "av-prompt-" + Guid.NewGuid().ToString("N"));
        private string Root => Path.Combine(_tmp, "AnotherViewer");
        public InstallPromptTests() { Directory.CreateDirectory(_tmp); }
        public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

        private static readonly AppVersion V12 = new(1, 2, 0, null);
        private static readonly AppVersion V11 = new(1, 1, 0, null);
        private static readonly AppVersion V13 = new(1, 3, 0, null);
        private static readonly string[] None = Array.Empty<string>();

        private string Unzipped()
        {
            var rel = Path.Combine(_tmp, "Downloads", "rel");
            Directory.CreateDirectory(Path.Combine(rel, "app"));
            Directory.CreateDirectory(Path.Combine(rel, "collector"));
            File.WriteAllText(Path.Combine(rel, "collector", "AnotherViewer.Collector.exe"), "x");
            return Path.Combine(rel, "app");
        }

        [Fact]
        public void Decide_DevBuild_None()
        {
            var bin = Directory.CreateDirectory(Path.Combine(_tmp, "bin", "Debug")).FullName;
            Assert.Equal(InstallPromptKind.None, InstallPrompt.Decide(bin, V12, null, None, Root));
        }

        [Fact]
        public void Decide_RunningFromTheInstall_None()
        {
            var app = Directory.CreateDirectory(Path.Combine(Root, "app")).FullName;
            Directory.CreateDirectory(Path.Combine(Root, "collector"));
            File.WriteAllText(Path.Combine(Root, "collector", "AnotherViewer.Collector.exe"), "x");
            Assert.Equal(InstallPromptKind.None, InstallPrompt.Decide(app, V12, V11, None, Root));
        }

        [Fact]
        public void Decide_UnzippedRelease_FreshInstall()
        {
            Assert.Equal(InstallPromptKind.FreshInstall, InstallPrompt.Decide(Unzipped(), V12, null, None, Root));
        }

        [Fact]
        public void Decide_OlderInstalled_Update()
        {
            Directory.CreateDirectory(Path.Combine(Root, "app"));
            Assert.Equal(InstallPromptKind.UpdateInstalled, InstallPrompt.Decide(Unzipped(), V12, V11, None, Root));
        }

        [Theory]
        [InlineData(1, 2, 0)]
        [InlineData(1, 3, 0)]
        public void Decide_SameOrNewerInstalled_AlreadyInstalled(int a, int b, int c)
        {
            Directory.CreateDirectory(Path.Combine(Root, "app"));
            Assert.Equal(InstallPromptKind.AlreadyInstalled, InstallPrompt.Decide(Unzipped(), V12, new AppVersion(a, b, c, null), None, Root));
        }

        [Fact]
        public void Decide_AppFolderWithoutExe_Update()
        {
            Directory.CreateDirectory(Path.Combine(Root, "app"));
            Assert.Equal(InstallPromptKind.UpdateInstalled, InstallPrompt.Decide(Unzipped(), V12, null, None, Root));
        }

        [Fact]
        public void Decide_Dismissed_None_ButNewerVersionAsksAgain()
        {
            var app = Unzipped();
            var dismissed = new[] { InstallPrompt.DismissKey(app, V12).ToUpperInvariant() };
            Assert.Equal(InstallPromptKind.None, InstallPrompt.Decide(app, V12, null, dismissed, Root));
            Assert.Equal(InstallPromptKind.FreshInstall, InstallPrompt.Decide(app, V13, null, dismissed, Root));
        }

        [Fact]
        public void InstalledVersion_MissingExe_IsNull()
        {
            Assert.Null(InstallPrompt.InstalledVersion(Root));
        }
    }
}
