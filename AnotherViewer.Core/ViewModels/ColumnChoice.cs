using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>One entry of the Columns menu: a hideable Analysis column with a check mark.</summary>
    public sealed class ColumnChoice : ObservableObject
    {
        private readonly Action<string, bool> _changed;
        private bool _isVisible = true;

        public ColumnChoice(string id, string header, Action<string, bool> changed)
        {
            Id = id;
            Header = header;
            _changed = changed;
        }

        public string Id { get; }
        public string Header { get; }

        /// <summary>Set by the user (the menu): tells the view model, which marks the setup as modified.</summary>
        public bool IsVisible
        {
            get => _isVisible;
            set { if (SetProperty(ref _isVisible, value)) _changed(Id, value); }
        }

        /// <summary>Set while a view is applied: updates the check mark without reporting a user change.</summary>
        internal void SetVisibleQuietly(bool visible)
        {
            if (_isVisible == visible) return;
            _isVisible = visible;
            OnPropertyChanged(nameof(IsVisible));
        }
    }
}
