using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>
    /// A named setup of the Items tab: search text, class filter, sort and hidden columns.
    /// The realm and the selection are deliberately not part of it.
    /// </summary>
    public sealed record ItemsView(
        string Name,
        string SearchText,
        int? ClassId,
        string? SortPath,
        bool SortDescending,
        IReadOnlyList<string> HiddenColumns)
    {
        /// <summary>True when everything except the name is the same (hidden columns compared as a set).</summary>
        public bool SameSetup(ItemsView other) =>
            string.Equals((SearchText ?? string.Empty).Trim(), (other.SearchText ?? string.Empty).Trim(), StringComparison.Ordinal)
            && ClassId == other.ClassId
            && string.Equals(SortPath, other.SortPath, StringComparison.Ordinal)
            && (SortPath == null || SortDescending == other.SortDescending)
            && (HiddenColumns ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal)
                .SetEquals(other.HiddenColumns ?? Array.Empty<string>());
    }

    /// <summary>A column of the Items grid that can be hidden. Ids are the grid's sort paths.</summary>
    public sealed record ItemsColumn(string Id, string Header);

    /// <summary>The built-in view and the rules for names and for cleaning up views read from disk.</summary>
    public static class ItemsViews
    {
        public const string DefaultName = "Default";
        public const int MaxNameLength = 40;
        public const int MaxSearchLength = 200;

        /// <summary>Every hideable column in grid order. The Name column is always shown and is not listed.</summary>
        public static IReadOnlyList<ItemsColumn> Columns { get; } = new[]
        {
            new ItemsColumn("ItemKey", "Item Key"),
            new ItemsColumn("MinBuyout", "Min Buyout"),
            new ItemsColumn("NumAuctions", "Num Auctions"),
            new ItemsColumn("MarketValueRecent", "Market Value (recent)"),
            new ItemsColumn("MarketValue", "Market Value"),
            new ItemsColumn("Historical", "Historical"),
            new ItemsColumn("RegionMarketValue", "Region Market Value"),
            new ItemsColumn("RegionSoldPerDay", "Region Sold/Day"),
            new ItemsColumn("RegionSalePercent", "Region Sale Rate"),
        };

        public static ItemsView Default { get; } = new(DefaultName, string.Empty, null, null, false, Array.Empty<string>());

        public static bool IsKnownColumn(string id) => Columns.Any(c => string.Equals(c.Id, id, StringComparison.Ordinal));

        /// <summary>The column id for a grid column header; null for Name and unknown headers.</summary>
        public static string? IdForHeader(string? header) =>
            Columns.FirstOrDefault(c => string.Equals(c.Header, header, StringComparison.Ordinal))?.Id;

        public static bool IsBuiltIn(string? name) =>
            string.Equals(DefaultName, name?.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>Trims and checks a name for a new or replaced user view; an existing user view's name is valid (the caller decides about overwriting).</summary>
        public static bool ValidateName(string? raw, out string cleaned, out string? error)
        {
            cleaned = (raw ?? string.Empty).Trim();
            error = null;
            if (cleaned.Length == 0)
                error = "Please enter a name for the view.";
            else if (cleaned.Length > MaxNameLength)
                error = $"The name can be at most {MaxNameLength} characters.";
            else if (IsBuiltIn(cleaned))
                error = $"\"{cleaned}\" is the name of the built-in view; please choose another name.";
            return error == null;
        }

        /// <summary>A usable copy of a view read from disk, or null when its name is unusable.</summary>
        public static ItemsView? Sanitize(ItemsView? view)
        {
            if (view == null)
                return null;
            var name = (view.Name ?? string.Empty).Trim();
            if (name.Length == 0 || name.Length > MaxNameLength)
                return null;

            var search = (view.SearchText ?? string.Empty).Trim();
            if (search.Length > MaxSearchLength) search = search[..MaxSearchLength];
            bool sortOk = ItemSort.CanSort(view.SortPath);

            return view with
            {
                Name = name,
                SearchText = search,
                SortPath = sortOk ? view.SortPath : null,
                SortDescending = sortOk && view.SortDescending,
                HiddenColumns = (view.HiddenColumns ?? Array.Empty<string>())
                    .Where(IsKnownColumn).Distinct(StringComparer.Ordinal).ToList(),
            };
        }

        /// <summary>Sanitises a list of user views: drops unusable ones, the built-in name and duplicates (first wins).</summary>
        public static IReadOnlyList<ItemsView> SanitizeAll(IEnumerable<ItemsView?> views)
        {
            var result = new List<ItemsView>();
            foreach (var view in views)
            {
                var clean = Sanitize(view);
                if (clean == null || IsBuiltIn(clean.Name))
                    continue;
                if (result.Any(v => string.Equals(v.Name, clean.Name, StringComparison.OrdinalIgnoreCase)))
                    continue;
                result.Add(clean);
            }
            return result;
        }
    }

    /// <summary>The user's own Items views and the name of the view used last.</summary>
    public sealed record ItemsViewState(IReadOnlyList<ItemsView> UserViews, string? LastView);

    public interface IItemsViewStore
    {
        ItemsViewState Load();
        void Save(ItemsViewState state);
    }

    /// <summary>Keeps the Items views in settings.json. Each view is parsed on its own so one damaged entry cannot reset the file.</summary>
    public sealed class SettingsItemsViewStore : IItemsViewStore
    {
        private readonly Settings _settings;
        private readonly Action _persist;

        /// <summary>Uses the manager's settings as they are now, so call it after <see cref="SettingsManager.Load"/>.</summary>
        public SettingsItemsViewStore(SettingsManager settings) : this(settings.Current, settings.Save) { }

        public SettingsItemsViewStore(Settings settings, Action persist)
        {
            _settings = settings;
            _persist = persist;
        }

        public ItemsViewState Load()
        {
            var parsed = new List<ItemsView?>();
            foreach (var element in _settings.ItemsViews ?? new List<JsonElement>())
            {
                try { parsed.Add(element.Deserialize<ItemsView>()); }
                catch (Exception) { /* skip this entry only */ }
            }

            var last = _settings.LastItemsView;
            return new ItemsViewState(ItemsViews.SanitizeAll(parsed), string.IsNullOrWhiteSpace(last) ? null : last.Trim());
        }

        public void Save(ItemsViewState state)
        {
            _settings.ItemsViews = state.UserViews.Select(v => JsonSerializer.SerializeToElement(v)).ToList();
            _settings.LastItemsView = state.LastView ?? string.Empty;
            _persist();
        }
    }

    /// <summary>In-memory store (tests, and the default when no settings file is wanted).</summary>
    public sealed class MemoryItemsViewStore : IItemsViewStore
    {
        public ItemsViewState State { get; private set; } = new(Array.Empty<ItemsView>(), null);
        public int SaveCalls { get; private set; }

        public ItemsViewState Load() => State;

        public void Save(ItemsViewState state)
        {
            State = state;
            SaveCalls++;
        }
    }

    /// <summary>
    /// The saved-view drop-down of the Items tab: the list, the selection, Save as / Delete / Reset and persistence.
    /// It does not know the grid: <c>current</c> reads the tab's setup and <c>apply</c> puts a view's setup on the tab.
    /// </summary>
    public sealed class ItemsViewManager : ObservableObject
    {
        private readonly IItemsViewStore _store;
        private readonly IUserDialogs? _dialogs;
        private readonly ILogger? _logger;
        private readonly Func<string, ItemsView> _current;
        private readonly Action<ItemsView> _apply;
        private readonly List<ItemsView> _userViews;
        private IReadOnlyList<ItemsView> _views;
        private ItemsView _selected;

        public ItemsViewManager(IItemsViewStore store, IUserDialogs? dialogs, ILogger? logger, Func<string, ItemsView> current, Action<ItemsView> apply)
        {
            _store = store;
            _dialogs = dialogs;
            _logger = logger;
            _current = current;
            _apply = apply;
            SaveViewAsCommand = new RelayCommand(SaveViewAs);
            DeleteViewCommand = new RelayCommand(DeleteView, () => CanDeleteView);
            ResetViewCommand = new RelayCommand(Reset, () => IsModified);

            var state = _store.Load();
            _userViews = state.UserViews.ToList();
            _views = BuildViews();
            _selected = _views.FirstOrDefault(v => string.Equals(v.Name, state.LastView, StringComparison.OrdinalIgnoreCase))
                        ?? ItemsViews.Default;
        }

        /// <summary>Applies the remembered view to the tab; call once the tab can take it.</summary>
        public void ApplySelected() => _apply(_selected);

        public IRelayCommand SaveViewAsCommand { get; }
        public IRelayCommand DeleteViewCommand { get; }
        /// <summary>Puts the selected view back as saved.</summary>
        public IRelayCommand ResetViewCommand { get; }

        /// <summary>The built-in view followed by the user's own.</summary>
        public IReadOnlyList<ItemsView> Views { get => _views; private set => SetProperty(ref _views, value); }

        /// <summary>Choosing a view applies its search, class, sort and columns together and remembers it as the last used.</summary>
        public ItemsView SelectedView
        {
            get => _selected;
            set
            {
                if (value == null) return;
                _selected = value;
                OnPropertyChanged(nameof(SelectedView));
                _apply(value);
                RaiseStateChanged();
                Persist();
            }
        }

        public bool CanDeleteView => _userViews.Any(v => ReferenceEquals(v, _selected));

        /// <summary>True while the tab's setup differs from the selected view.</summary>
        public bool IsModified => !_current(_selected.Name).SameSetup(_selected);

        /// <summary>Called by the tab whenever search, class, sort or columns changed, so "(modified)" and Reset stay current.</summary>
        public void NotifySetupChanged()
        {
            OnPropertyChanged(nameof(IsModified));
            ResetViewCommand.NotifyCanExecuteChanged();
        }

        private IReadOnlyList<ItemsView> BuildViews() => new[] { ItemsViews.Default }.Concat(_userViews).ToList();

        private void Reset()
        {
            _apply(_selected);
            RaiseStateChanged();
        }

        private void RaiseStateChanged()
        {
            OnPropertyChanged(nameof(IsModified));
            OnPropertyChanged(nameof(CanDeleteView));
            DeleteViewCommand.NotifyCanExecuteChanged();
            ResetViewCommand.NotifyCanExecuteChanged();
        }

        private void Persist()
        {
            try { _store.Save(new ItemsViewState(_userViews.ToList(), _selected.Name)); }
            catch (Exception ex) { _logger?.LogWarning(ex, "Could not save the Items views"); }
        }

        private void SaveViewAs()
        {
            if (_dialogs == null) return;

            var initial = CanDeleteView ? _selected.Name : string.Empty;
            var typed = _dialogs.PromptText("Name for this view:", "Save view", initial);
            if (typed == null) return;

            if (!ItemsViews.ValidateName(typed, out var name, out var error))
            {
                _dialogs.Warning(error!, "Save view");
                return;
            }

            int existing = _userViews.FindIndex(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0 && !_dialogs.Confirm($"Replace the view \"{_userViews[existing].Name}\" with the current setup?", "Save view"))
                return;

            var view = ItemsViews.Sanitize(_current(name))!;
            if (existing >= 0) _userViews[existing] = view; else _userViews.Add(view);
            Views = BuildViews();
            _selected = Views[1 + (existing >= 0 ? existing : _userViews.Count - 1)];
            OnPropertyChanged(nameof(SelectedView));
            RaiseStateChanged();
            Persist();
        }

        private void DeleteView()
        {
            if (!CanDeleteView) return;
            if (_dialogs != null && !_dialogs.Confirm($"Delete the view \"{_selected.Name}\"?", "Delete view"))
                return;
            _userViews.RemoveAll(v => ReferenceEquals(v, _selected));
            Views = BuildViews();
            SelectedView = Views[0];   // applies Default and stores it as the last used view
        }
    }
}
