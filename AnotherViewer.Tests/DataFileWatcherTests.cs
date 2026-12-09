using System;
using System.IO;
using System.Threading;
using Xunit;
using AnotherViewer.Core;

namespace AnotherViewer.Tests
{
    public class DataFileWatcherTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsmv_watch_" + Guid.NewGuid().ToString("N"));
        private readonly string _file;

        public DataFileWatcherTests()
        {
            Directory.CreateDirectory(_dir);
            _file = Path.Combine(_dir, "AppData.lua");
            File.WriteAllText(_file, "old");
        }

        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        private static bool Fired(ManualResetEventSlim e) => e.Wait(TimeSpan.FromSeconds(5));

        [Fact]
        public void Fires_WhenFileIsWrittenInPlace()
        {
            using var fired = new ManualResetEventSlim();
            using var watcher = DataFileWatcher.Watch(_file, () => fired.Set());
            Assert.NotNull(watcher);
            File.AppendAllText(_file, "more data");
            Assert.True(Fired(fired));
        }

        [Fact]
        public void Fires_WhenFileIsReplacedByRename()
        {
            using var fired = new ManualResetEventSlim();
            using var watcher = DataFileWatcher.Watch(_file, () => fired.Set());
            var temp = Path.Combine(_dir, "AppData.lua.tmp");
            File.WriteAllText(temp, "new content");
            File.Move(temp, _file, overwrite: true);
            Assert.True(Fired(fired));
        }

        [Fact]
        public void Fires_WhenFileIsDeletedAndRecreated()
        {
            using var fired = new ManualResetEventSlim();
            using var watcher = DataFileWatcher.Watch(_file, () => fired.Set());
            File.Delete(_file);
            fired.Reset();                       // deleting alone is not a change worth reloading
            File.WriteAllText(_file, "recreated");
            Assert.True(Fired(fired));
        }

        [Fact]
        public void IgnoresOtherFilesInTheFolder()
        {
            using var fired = new ManualResetEventSlim();
            using var watcher = DataFileWatcher.Watch(_file, () => fired.Set());
            File.WriteAllText(Path.Combine(_dir, "other.txt"), "x");
            Assert.False(fired.Wait(TimeSpan.FromMilliseconds(700)));
        }

        [Fact]
        public void MissingFolder_ReturnsNull()
        {
            Assert.Null(DataFileWatcher.Watch(Path.Combine(_dir, "nope", "AppData.lua"), () => { }));
        }
    }
}
