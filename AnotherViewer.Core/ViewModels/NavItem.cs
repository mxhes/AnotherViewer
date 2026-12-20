using CommunityToolkit.Mvvm.ComponentModel;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>The views of the main window, in the order of the left panel (Ctrl+1 to Ctrl+8 pick them in this order).</summary>
    public enum AppView { Items, Analysis, Crafting, Farming, Watchlist, Ledger, Alerts, Details }

    /// <summary>One entry of the left panel's view list: its title, icon glyph and a small badge (a count or a name, may be empty).</summary>
    public sealed class NavItem : ObservableObject
    {
        private string _badge = string.Empty;

        public NavItem(AppView view, string title, string glyph)
        {
            View = view;
            Title = title;
            Glyph = glyph;
        }

        public AppView View { get; }
        public string Title { get; }

        /// <summary>A character of the Segoe MDL2 Assets icon font.</summary>
        public string Glyph { get; }

        /// <summary>"Ctrl+3" and so on, for the tooltip.</summary>
        public string Shortcut => $"Ctrl+{(int)View + 1}";

        /// <summary>The tooltip: what the view shows, and its shortcut.</summary>
        public string ToolTipText => $"{Description} ({Shortcut})";

        private string Description => View switch
        {
            AppView.Items => "TSM's raw auction data per item: prices, auctions and region sales",
            AppView.Analysis => "Flip profit, deals, vendor and disenchant flips and price trends per item",
            AppView.Crafting => "Profit of every recipe at current auction prices, and a shopping list",
            AppView.Farming => "Herbs, ore, leather, cloth and other farmable goods ranked by what they sell for",
            AppView.Watchlist => "Items you track, price alerts and the rules the collector scans with",
            AppView.Ledger => "What you really sold and bought, and your net worth, from TSM's accounting",
            AppView.Alerts => "Alerts the collector recorded",
            AppView.Details => "Price history, overview and raw data of the selected item",
            _ => Title,
        };

        public string Badge
        {
            get => _badge;
            set { if (SetProperty(ref _badge, value ?? string.Empty)) OnPropertyChanged(nameof(HasBadge)); }
        }

        public bool HasBadge => _badge.Length > 0;
    }
}
