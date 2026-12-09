using System;
using System.IO;
using System.Text.Json;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Manages application settings
    /// </summary>
    public static class SettingsManager
    {
        private static readonly string _settingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TsmViewer");

        private static readonly string _settingsFilePath = Path.Combine(_settingsDirectory, "settings.json");

        /// <summary>
        /// Gets the current settings
        /// </summary>
        public static Settings CurrentSettings { get; private set; } = new Settings();

        /// <summary>
        /// Loads settings from file
        /// </summary>
        public static void LoadSettings()
        {
            try
            {
                if (File.Exists(_settingsFilePath))
                {
                    var json = File.ReadAllText(_settingsFilePath);
                    var settings = JsonSerializer.Deserialize<Settings>(json);
                    if (settings != null)
                    {
                        CurrentSettings = settings;
                    }
                }
            }
            catch
            {
                // If we can't load settings, use defaults
                CurrentSettings = new Settings();
            }
        }

        /// <summary>
        /// Saves settings to file
        /// </summary>
        public static void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(_settingsDirectory);
                var json = JsonSerializer.Serialize(CurrentSettings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_settingsFilePath, json);
            }
            catch
            {
                // If we can't save settings, ignore
            }
        }
    }

    /// <summary>
    /// Application settings
    /// </summary>
    public class Settings
    {
        /// <summary>
        /// Gets or sets the path to the TSM AppData.lua file
        /// </summary>
        public string TsmAppDataPath { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the path to the item names CSV file
        /// </summary>
        public string ItemNamesCsvPath { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the path to the item metadata CSV (quality, class, vendor price); empty = none
        /// </summary>
        public string ItemMetaCsvPath { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets whether item names are also read from the WoW client's cache (read-only)
        /// </summary>
        public bool UseWowClientCache { get; set; } = true;

        /// <summary>
        /// Gets or sets whether the collector shows a Windows toast for new alerts (alerts are always stored)
        /// </summary>
        public bool ToastsEnabled { get; set; } = true;

        /// <summary>"System" (follow Windows), "Light" or "Dark"; see <see cref="ThemeChoices.Parse"/>.</summary>
        [System.Text.Json.Serialization.JsonConverter(typeof(LenientStringConverter))]
        public string Theme { get; set; } = "System";

        /// <summary>
        /// The user's saved Analysis views. Kept as raw JSON so that one damaged entry cannot make the whole
        /// settings file fail to load (see <see cref="ViewModels.SettingsAnalysisViewStore"/>).
        /// </summary>
        [System.Text.Json.Serialization.JsonConverter(typeof(LenientElementListConverter))]
        public System.Collections.Generic.List<System.Text.Json.JsonElement> AnalysisViews { get; set; } = new();

        /// <summary>Name of the Analysis view used last; empty = the default view.</summary>
        [System.Text.Json.Serialization.JsonConverter(typeof(LenientStringConverter))]
        public string LastAnalysisView { get; set; } = string.Empty;

        /// <summary>
        /// Days of history kept at full resolution (older points are thinned to one per day)
        /// </summary>
        public int HistoryFullResolutionDays { get; set; } = 7;

        /// <summary>
        /// Days of history kept at daily resolution (older points are thinned to one per week)
        /// </summary>
        public int HistoryDailyDays { get; set; } = 90;
    }
}