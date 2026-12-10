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

            Assert.True(InstallLayout.TryResolve(app, out var appDir, out var collectorDir));
            Assert.Equal(app, appDir);
            Assert.Equal(collector, collectorDir);
        }

        [Fact]
        public void AppFolderWithoutACollector_HasNoCollectorPath()
        {
            var app = Directory.CreateDirectory(Path.Combine(_root, "AnotherViewer", "app")).FullName;

            Assert.True(InstallLayout.TryResolve(app, out _, out var collectorDir));
            Assert.Null(collectorDir);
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

            Assert.True(InstallLayout.TryResolve(app + Path.DirectorySeparatorChar, out var appDir, out _));
            Assert.Equal(app, appDir);
        }
    }
}
