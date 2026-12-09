using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>Provides quality, class and vendor price for item keys.</summary>
    public interface IItemMetaProvider
    {
        bool TryGetMeta(string itemKey, out ItemMeta meta);
    }
}
