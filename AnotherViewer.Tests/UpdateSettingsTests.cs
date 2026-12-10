using System;
using System.IO;
using Xunit;
using AnotherViewer.Core;

namespace AnotherViewer.Tests
{
    public class UpdateSettingsTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "av-upd-settings-" + Guid.NewGuid().ToString("N"));
        public UpdateSettingsTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        [Fact]
        public void Defaults_CheckOnAutoInstallOff()
        {
            var s = new Settings();
            Assert.True(s.CheckForUpdates);
            Assert.False(s.AutoInstallUpdates);
        }

        [Fact]
        public void OldSettingsFile_WithoutTheNewKeys_LoadsWithDefaults()
        {
            var path = Path.Combine(_dir, "settings.json");
            File.WriteAllText(path, "{\"Theme\":\"Dark\"}");
            var manager = new SettingsManager(path);
            manager.Load();

            Assert.Equal("Dark", manager.Current.Theme);
            Assert.True(manager.Current.CheckForUpdates);
            Assert.False(manager.Current.AutoInstallUpdates);
        }

        [Fact]
        public void BothValues_RoundTrip()
        {
            var path = Path.Combine(_dir, "settings.json");
            var first = new SettingsManager(path);
            first.Current.CheckForUpdates = false;
            first.Current.AutoInstallUpdates = true;
            first.Save();

            var second = new SettingsManager(path);
            second.Load();
            Assert.False(second.Current.CheckForUpdates);
            Assert.True(second.Current.AutoInstallUpdates);
        }
    }
}
