using System;
using System.IO;
using Xunit;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.Tests
{
    public class InstallLayoutTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "av-layout-" + Guid.NewGuid().ToString("N"));
        public InstallLayoutTests() { Directory.CreateDirectory(_root); }
        public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

        [Fact]
        public void AppFolderWithASiblingCollector_GivesBothPaths()
        {
            var app = Directory.CreateDirectory(Path.Combine(_root, "AnotherViewer", "app")).FullName;
            var collector = Directory.CreateDirectory(Path.Combine(_root, "AnotherViewer", "collector")).FullName;

            Assert.True(InstallLayout.TryResolve(app, out var appDir, out var collectorDir, installRoot: Path.GetDirectoryName(app)));
            Assert.Equal(app, appDir);
            Assert.Equal(collector, collectorDir);
        }

        [Fact]
        public void TryResolve_UnzippedReleaseWithSiblingCollector_IsNotAnInstall()
        {
            var app = Directory.CreateDirectory(Path.Combine(_root, "Downloads", "release", "app")).FullName;
            Directory.CreateDirectory(Path.Combine(_root, "Downloads", "release", "collector"));

            Assert.False(InstallLayout.TryResolve(app, out _, out _, installRoot: Path.Combine(_root, "AnotherViewer")));
        }

        [Fact]
        public void TryResolve_InTheRoot_IsAnInstall_WithCollectorWhenPresent()
        {
            var root = Path.Combine(_root, "AnotherViewer");
            var app = Directory.CreateDirectory(Path.Combine(root, "app")).FullName;
            Assert.True(InstallLayout.TryResolve(app, out _, out var none, installRoot: root));
            Assert.Null(none);

            var collector = Directory.CreateDirectory(Path.Combine(root, "collector")).FullName;
            Assert.True(InstallLayout.TryResolve(app, out _, out var some, installRoot: root));
            Assert.Equal(collector, some);
        }

        [Fact]
        public void AppFolderWithoutACollector_HasNoCollectorPath()
        {
            var app = Directory.CreateDirectory(Path.Combine(_root, "AnotherViewer", "app")).FullName;

            Assert.True(InstallLayout.TryResolve(app, out _, out var collectorDir, installRoot: Path.GetDirectoryName(app)));
            Assert.Null(collectorDir);
        }

        [Fact]
        public void AnyFolderCalledApp_WithoutACollectorAndOutsideTheInstallRoot_IsNotAnInstall()
        {
            // a developer's publish\app or an unzipped download
            var app = Directory.CreateDirectory(Path.Combine(_root, "publish", "app")).FullName;

            Assert.False(InstallLayout.TryResolve(app, out _, out _, installRoot: Path.Combine(_root, "AnotherViewer")));
        }

        [Fact]
        public void TheDefaultInstallRoot_IsAnotherViewerInTheUserProfile()
        {
            var app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AnotherViewer", "app");

            Assert.True(InstallLayout.TryResolve(app, out var appDir, out _));
            Assert.Equal(app, appDir);
        }

        [Fact]
        public void ADeveloperBuildFolder_IsNotAnInstall()
        {
            var bin = Directory.CreateDirectory(Path.Combine(_root, "AnotherViewer.App", "bin", "Debug", "net11.0-windows")).FullName;

            Assert.False(InstallLayout.TryResolve(bin, out _, out _));
        }

        [Theory]
        [InlineData("APP")]
        [InlineData("app")]
        public void TrailingSeparatorAndLetterCase_AreAccepted(string folder)
        {
            var app = Directory.CreateDirectory(Path.Combine(_root, "AnotherViewer", folder)).FullName;

            Assert.True(InstallLayout.TryResolve(app + Path.DirectorySeparatorChar, out var appDir, out _, installRoot: Path.GetDirectoryName(app)));
            Assert.Equal(app, appDir);
        }
    }
}
