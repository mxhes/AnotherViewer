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

        public string Badge
        {
            get => _badge;
            set { if (SetProperty(ref _badge, value ?? string.Empty)) OnPropertyChanged(nameof(HasBadge)); }
        }

        public bool HasBadge => _badge.Length > 0;
    }
}
