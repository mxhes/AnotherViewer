using System.IO;
using Xunit;
using AnotherViewer.Core;

namespace AnotherViewer.Tests
{
    public class ItemNameProviderTests
    {
        [Fact]
        public void CsvItemNameProvider_Should_Return_Name_When_Item_Exists()
        {
            // Create a temporary CSV file for testing
            string tempCsvPath = Path.GetTempFileName();
            File.WriteAllText(tempCsvPath, "id,name\n12345,Sapphire\n67890,Emerald");

            try
            {
                var provider = new CsvItemNameProvider(tempCsvPath);

                // Test that we can get a name for an existing item
                Assert.True(provider.TryGetName("12345", out string name));
                Assert.Equal("Sapphire", name);

                // Test that we can get a name for another existing item
                Assert.True(provider.TryGetName("67890", out name));
                Assert.Equal("Emerald", name);

                // Test that non-existent items return false
                Assert.False(provider.TryGetName("99999", out name));
                Assert.Empty(name);
            }
            finally
            {
                // Clean up the temporary file
                if (File.Exists(tempCsvPath))
                {
                    File.Delete(tempCsvPath);
                }
            }
        }

        [Fact]
        public void CsvItemNameProvider_Should_Handle_Empty_File()
        {
            string tempCsvPath = Path.GetTempFileName();

            try
            {
                var provider = new CsvItemNameProvider(tempCsvPath);

                // Should not throw and should return false for all lookups
                Assert.False(provider.TryGetName("12345", out string name));
                Assert.Empty(name);
            }
            finally
            {
                if (File.Exists(tempCsvPath))
                {
                    File.Delete(tempCsvPath);
                }
            }
        }

        [Fact]
        public void CsvItemNameProvider_Should_Handle_Null_Path()
        {
            var provider = new CsvItemNameProvider(null);

            // Should not throw and should return false for all lookups
            Assert.False(provider.TryGetName("12345", out string name));
            Assert.Empty(name);
        }
    }
}