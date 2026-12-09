using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TsmViewer.Core
{
    /// <summary>
    /// Item name provider that loads names from a CSV file
    /// </summary>
    public class CsvItemNameProvider : IItemNameProvider
    {
        private readonly Dictionary<string, string> _itemNameMap;

        /// <summary>
        /// Initializes a new instance of the CsvItemNameProvider class
        /// </summary>
        /// <param name="csvFilePath">Path to the CSV file containing item names</param>
        public CsvItemNameProvider(string? csvFilePath)
        {
            _itemNameMap = new Dictionary<string, string>();

            if (!string.IsNullOrEmpty(csvFilePath) && File.Exists(csvFilePath))
            {
                try
                {
                    var lines = File.ReadAllLines(csvFilePath);
                    foreach (var line in lines.Skip(1)) // Skip header
                    {
                        var parts = line.Split(',');
                        if (parts.Length >= 2)
                        {
                            var id = parts[0].Trim();
                            var name = parts[1].Trim();

                            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name))
                            {
                                _itemNameMap[id] = name;
                            }
                        }
                    }
                }
                catch
                {
                    // If we can't read the CSV, continue with empty map
                }
            }
        }

        /// <summary>
        /// Attempts to get the name for an item key
        /// </summary>
        /// <param name="itemKey">The item key</param>
        /// <param name="name">The item name if found</param>
        /// <returns>True if name was found, false otherwise</returns>
        public bool TryGetName(string itemKey, out string name)
        {
            if (_itemNameMap.TryGetValue(itemKey, out name))
            {
                return true;
            }

            // If it's a numeric key, try to look it up by ID
            if (long.TryParse(itemKey, out long id) && _itemNameMap.TryGetValue(id.ToString(), out name))
            {
                return true;
            }

            name = string.Empty;
            return false;
        }
    }
}