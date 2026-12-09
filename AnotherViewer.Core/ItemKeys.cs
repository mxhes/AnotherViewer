namespace AnotherViewer.Core
{
    /// <summary>Helpers for TSM item keys: a plain item ID ("15510") or a variant string ("i:285282::i1").</summary>
    public static class ItemKeys
    {
        /// <summary>
        /// Extracts the base item ID from a key. Variant keys such as "i:285282::i1" map to 285282.
        /// Pet/other key kinds ("p:...") are not items and return false.
        /// </summary>
        public static bool TryGetItemId(string? key, out int itemId)
        {
            itemId = 0;
            if (string.IsNullOrEmpty(key))
                return false;

            if (int.TryParse(key, out itemId))
                return true;

            if (key.StartsWith("i:", System.StringComparison.Ordinal))
            {
                int end = key.IndexOf(':', 2);
                var idText = end < 0 ? key.Substring(2) : key.Substring(2, end - 2);
                return int.TryParse(idText, out itemId);
            }

            return false;
        }
    }
}
