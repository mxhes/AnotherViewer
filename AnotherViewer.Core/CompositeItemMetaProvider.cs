using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>Tries several item meta providers in order and returns the first hit.</summary>
    public sealed class CompositeItemMetaProvider : IItemMetaProvider
    {
        private readonly List<IItemMetaProvider> _providers;

        public CompositeItemMetaProvider(IEnumerable<IItemMetaProvider?> providers)
        {
            _providers = providers.Where(p => p != null).Cast<IItemMetaProvider>().ToList();
        }

        public bool TryGetMeta(string itemKey, out ItemMeta meta)
        {
            foreach (var provider in _providers)
            {
                if (provider.TryGetMeta(itemKey, out meta))
                    return true;
            }
            meta = null!;
            return false;
        }
    }
}
