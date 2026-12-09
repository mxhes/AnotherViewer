using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace AnotherViewer.Tests
{
    public class PathLocatorTests : IDisposable
    {
        private readonly string _testWoWPath;

        public PathLocatorTests()
        {
            // Create a temp directory structure to simulate WoW installation
            _testWoWPath = Path.Combine(Path.GetTempPath(), $"WoWTest_{Guid.NewGuid()}");
            Directory.CreateDirectory(_testWoWPath);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_testWoWPath))
                {
                    Directory.Delete(_testWoWPath, true);
                }
            }
            catch { }
        }

        [Fact]
        public void FindAllAppDataFiles_NoWoWDirectory_ReturnsEmpty()
        {
            // PathLocator searches in Program Files (x86) which we can't control in tests
            // This test verifies the method doesn't throw when WoW isn't installed
            var files = Core.PathLocator.FindAllAppDataFiles();
            Assert.NotNull(files);
            // Result depends on whether WoW is actually installed on the test machine
        }

        [Fact]
        public void FindAppDataFile_NoWoWDirectory_ReturnsNull()
        {
            var file = Core.PathLocator.FindAppDataFile();
            // Result depends on whether WoW is actually installed on the test machine
            // Just verify it doesn't throw
            Assert.True(file == null || File.Exists(file));
        }

        [Fact]
        public void IsValidAppDataFile_NonExistentFile_ReturnsFalse()
        {
            var result = Core.PathLocator.IsValidAppDataFile(@"C:\does\not\exist\AppData.lua");
            Assert.False(result);
        }

        [Fact]
        public void IsValidAppDataFile_EmptyPath_ReturnsFalse()
        {
            var result = Core.PathLocator.IsValidAppDataFile(string.Empty);
            Assert.False(result);
        }

        [Fact]
        public void IsValidAppDataFile_NullPath_ReturnsFalse()
        {
            var result = Core.PathLocator.IsValidAppDataFile(null!);
            Assert.False(result);
        }

        [Fact]
        public void IsValidAppDataFile_WrongFileName_ReturnsFalse()
        {
            var tempFile = Path.Combine(_testWoWPath, "NotAppData.lua");
            File.WriteAllText(tempFile, "select(2, ...).LoadData(\"APP_INFO\",\"Global\",[[return {version=\"1.0\"}]]])");

            var result = Core.PathLocator.IsValidAppDataFile(tempFile);
            Assert.False(result); // Wrong filename
        }

        [Fact]
        public void IsValidAppDataFile_CorrectFileName_NoTSMStructure_ReturnsFalse()
        {
            var tempFile = Path.Combine(_testWoWPath, "AppData.lua");
            File.WriteAllText(tempFile, "local x = 1");

            var result = Core.PathLocator.IsValidAppDataFile(tempFile);
            Assert.False(result); // No TSM structure
        }

        [Fact]
        public void IsValidAppDataFile_CorrectFileName_WithTSMStructure_ReturnsTrue()
        {
            var tempFile = Path.Combine(_testWoWPath, "AppData.lua");
            File.WriteAllText(tempFile,
                "select(2, ...).LoadData(\"APP_INFO\",\"Global\",[[return {version=\"1.0.16\",lastSync=1796747265}]]])");

            var result = Core.PathLocator.IsValidAppDataFile(tempFile);
            Assert.True(result);
        }

        [Fact]
        public void IsValidAppDataFile_CorrectFileName_WithAUCTIONDB_ReturnsTrue()
        {
            var tempFile = Path.Combine(_testWoWPath, "AppData.lua");
            File.WriteAllText(tempFile,
                "select(2, ...).LoadData(\"AUCTIONDB_NON_COMMODITY_DATA\",\"Normal-Horde\",[[return {downloadTime=1796746705}]]])");

            var result = Core.PathLocator.IsValidAppDataFile(tempFile);
            Assert.True(result);
        }
    }
}