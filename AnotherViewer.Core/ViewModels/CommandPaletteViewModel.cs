using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>One line of the command palette: a view to open, an action to run or an item to show.</summary>
    public sealed record PaletteEntry(string Title, string Hint, string Kind, Action Run);

    /// <summary>
    /// The Ctrl+K palette: type to filter the views, actions and items of the selected realm, move with the arrow keys, Enter runs the selected line.
    /// </summary>
    public sealed class CommandPaletteViewModel : ObservableObject
    {
        /// <summary>At most this many items are listed, so a one-letter query stays fast.</summary>
        public const int MaxItems = 8;

        private readonly MainViewModel _main;
        private bool _isOpen;
        private string _query = string.Empty;
        private IReadOnlyList<PaletteEntry> _results = Array.Empty<PaletteEntry>();
        private int _selectedIndex = -1;

        public CommandPaletteViewModel(MainViewModel main)
        {
            _main = main;
            ExecuteCommand = new RelayCommand(Execute);
            CloseCommand = new RelayCommand(Close);
        }

        public IRelayCommand ExecuteCommand { get; }
        public IRelayCommand CloseCommand { get; }

        public bool IsOpen { get => _isOpen; private set => SetProperty(ref _isOpen, value); }

        public string Query
        {
            get => _query;
            set { if (SetProperty(ref _query, value ?? string.Empty)) Refresh(); }
        }

        public IReadOnlyList<PaletteEntry> Results { get => _results; private set => SetProperty(ref _results, value); }

        public int SelectedIndex { get => _selectedIndex; set => SetProperty(ref _selectedIndex, value); }

        public void Open()
        {
            _query = string.Empty;
            OnPropertyChanged(nameof(Query));
            Refresh();
            IsOpen = true;
        }

        public void Close() => IsOpen = false;

        /// <summary>Moves the selection by one line, wrapping at both ends.</summary>
        public void Move(int delta)
        {
            if (Results.Count == 0) return;
            SelectedIndex = ((SelectedIndex < 0 ? 0 : SelectedIndex) + delta + Results.Count) % Results.Count;
        }

        /// <summary>Closes the palette, then runs the selected line.</summary>
        public void Execute()
        {
            if (SelectedIndex < 0 || SelectedIndex >= Results.Count) return;
            var entry = Results[SelectedIndex];
            Close();
            entry.Run();
        }

        private void Refresh()
        {
            var text = _query.Trim();
            var entries = new List<PaletteEntry>();
            foreach (var nav in _main.NavItems)
            {
                var view = nav.View;
                entries.Add(new PaletteEntry(nav.Title, nav.Shortcut, "View", () => _main.ShowView(view)));
            }
            entries.Add(new PaletteEntry("Refresh data", "F5", "Action", () => _main.RefreshCommand.Execute(null)));
            entries.Add(new PaletteEntry("Open data file", string.Empty, "Action", () => _main.OpenCommand.Execute(null)));
            entries.Add(new PaletteEntry("Export CSV", "Ctrl+E", "Action", () => _main.ExportItemsCommand.Execute(null)));
            entries.Add(new PaletteEntry("Fold or unfold left panel", "Ctrl+B", "Action", () => _main.ToggleSidebarCommand.Execute(null)));
            entries.Add(new PaletteEntry("Settings", string.Empty, "Action", () => _main.SettingsCommand.Execute(null)));
            entries.Add(new PaletteEntry("Data health", "history size, gaps, backup", "Action", () => _main.ShowDataHealthCommand.Execute(null)));

            var matches = text.Length == 0
                ? entries
                : entries.Where(e => e.Title.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (text.Length > 0)
                matches = matches.Concat(_main.FindItems(text, MaxItems)
                    .Select(i => new PaletteEntry(i.Name, i.ItemId.HasValue ? $"Item {i.ItemId}" : string.Empty, "Item", () => _main.OpenItem(i)))).ToList();

            Results = matches;
            SelectedIndex = matches.Count > 0 ? 0 : -1;
        }
    }
}
