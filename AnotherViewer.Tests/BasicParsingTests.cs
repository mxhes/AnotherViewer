using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace AnotherViewer.Tests
{
    public class BasicParsingTests
    {
        [Fact]
        public void TestBase36Encoding()
        {
            // Test the known good decodes from the plan
            Assert.Equal(6680, Core.Base36.Decode("55K"));
            Assert.Equal(8346, Core.Base36.Decode("6FU"));
        }

        [Fact]
        public void TestPathLocatorFindsFiles()
        {
            // This test will be skipped if we don't have a real file
            var paths = Core.PathLocator.FindAllAppDataFiles();
            Assert.NotNull(paths);
        }
    }
}