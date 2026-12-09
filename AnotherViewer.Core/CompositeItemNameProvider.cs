using System.Collections.Generic;
using System.Linq;

namespace AnotherViewer.Core
{
    /// <summary>Tries several name providers in order and returns the first hit.</summary>
    public class CompositeItemNameProvider : IItemNameProvider
    {
        private readonly List<IItemNameProvider> _providers;

        public CompositeItemNameProvider(IEnumerable<IItemNameProvider?> providers)
        {
            _providers = providers.Where(p => p != null).Cast<IItemNameProvider>().ToList();
        }

        public bool TryGetName(string itemKey, out string name)
        {
            foreach (var provider in _providers)
            {
                if (provider.TryGetName(itemKey, out name))
                    return true;
            }

            name = string.Empty;
            return false;
        }
    }
}
