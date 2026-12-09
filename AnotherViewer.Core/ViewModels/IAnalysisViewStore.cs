using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>The user's own views and the name of the view used last.</summary>
    public sealed record AnalysisViewState(IReadOnlyList<AnalysisView> UserViews, string? LastView);

    public interface IAnalysisViewStore
    {
        AnalysisViewState Load();
        void Save(AnalysisViewState state);
    }

    /// <summary>Keeps the views in settings.json. Each view is parsed on its own so one damaged entry cannot reset the file.</summary>
    public sealed class SettingsAnalysisViewStore : IAnalysisViewStore
    {
        private readonly Settings _settings;
        private readonly Action _persist;

        /// <summary>Uses the manager's settings as they are now, so call it after <see cref="SettingsManager.Load"/>.</summary>
        public SettingsAnalysisViewStore(SettingsManager settings) : this(settings.Current, settings.Save) { }

        public SettingsAnalysisViewStore(Settings settings, Action persist)
        {
            _settings = settings;
            _persist = persist;
        }

        public AnalysisViewState Load()
        {
            var parsed = new List<AnalysisView?>();
            foreach (var element in _settings.AnalysisViews ?? new List<JsonElement>())
            {
                try { parsed.Add(element.Deserialize<AnalysisView>()); }
                catch (Exception) { /* skip this entry only */ }
            }

            var last = _settings.LastAnalysisView;
            return new AnalysisViewState(AnalysisViews.SanitizeAll(parsed), string.IsNullOrWhiteSpace(last) ? null : last.Trim());
        }

        public void Save(AnalysisViewState state)
        {
            _settings.AnalysisViews = state.UserViews.Select(v => JsonSerializer.SerializeToElement(v)).ToList();
            _settings.LastAnalysisView = state.LastView ?? string.Empty;
            _persist();
        }
    }

    /// <summary>In-memory store (tests, and the default when no settings file is wanted).</summary>
    public sealed class MemoryAnalysisViewStore : IAnalysisViewStore
    {
        public AnalysisViewState State { get; private set; } = new(Array.Empty<AnalysisView>(), null);
        public int SaveCalls { get; private set; }

        public AnalysisViewState Load() => State;

        public void Save(AnalysisViewState state)
        {
            State = state;
            SaveCalls++;
        }
    }
}
