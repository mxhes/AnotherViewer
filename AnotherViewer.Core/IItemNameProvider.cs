using System;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Provides item names for item keys
    /// </summary>
    public interface IItemNameProvider
    {
        /// <summary>
        /// Attempts to get the name for an item key
        /// </summary>
        /// <param name="itemKey">The item key</param>
        /// <param name="name">The item name if found</param>
        /// <returns>True if name was found, false otherwise</returns>
        bool TryGetName(string itemKey, out string name);
    }
}