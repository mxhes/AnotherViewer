using System;
using System.IO;
using System.Text.Json;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Holds one set of application settings and the file they are saved to. Pass the instance to whatever needs the
    /// settings; there is no global copy. A null file path keeps the settings in memory only (used by tests).
    /// </summary>
    public sealed class SettingsManager
    {
        /// <summary>The settings file the viewer and the collector share (in %APPDATA%\TsmViewer, kept from before the rename).</summary>
        public static string DefaultFilePath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TsmViewer", "settings.json");

        private readonly string? _filePath;
        // the collector's tray and its worker thread share one instance; Load, Save and Update must not interleave
        private readonly object _gate = new();

        public SettingsManager(string? filePath) { _filePath = filePath; }

        /// <summary>Gets the current settings (replaced by <see cref="Load"/>).</summary>
        public Settings Current { get; private set; } = new Settings();

        /// <summary>Loads settings from the file; defaults if it is missing or damaged. Without a file nothing changes.</summary>
        public void Load()
        {
            if (_filePath == null)
                return;
            lock (_gate)
                LoadCore();
        }

        private void LoadCore()
        {
            try
            {
                if (File.Exists(_filePath))
                {
                    var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_filePath!));
                    if (settings != null)
                        Current = settings;
                }
            }
            catch (IOException)
            {
                // Locked for a moment (the viewer is saving it): keep what we have and read it again next time
            }
            catch (UnauthorizedAccessException)
            {
                // Same: not a damaged file, so nothing to back up
            }
            catch
            {
                // Damaged settings: keep a copy before falling back to defaults, because the next Save() overwrites
                // the file and would otherwise lose the user's paths and views for good
                Current = new Settings();
                try { File.Copy(_filePath!, BackupPath, overwrite: true); } catch { /* best effort */ }
            }
        }

        /// <summary>Where a settings file that could not be read is copied before the defaults replace it.</summary>
        public string BackupPath => (_filePath ?? string.Empty) + ".bad";

        /// <summary>Saves settings to the file; failures are ignored. Without a file nothing happens.</summary>
        public void Save()
        {
            if (_filePath == null)
                return;
            lock (_gate)
                SaveCore();
        }

        /// <summary>
        /// Reads the file again, applies <paramref name="change"/> and saves, as one step, so a change made by another
        /// program (or another thread's Load) in between is kept and this change is not lost.
        /// </summary>
        public void Update(Action<Settings> change)
        {
            lock (_gate)
            {
                if (_filePath != null)
                    LoadCore();
                change(Current);
                if (_filePath != null)
                    SaveCore();
            }
        }

        private void SaveCore()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_filePath!)!);
                // Write a scratch file first so a crash or a full disk cannot leave a half-written settings.json
                var temp = _filePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
                if (File.Exists(_filePath))
                    File.Replace(temp, _filePath!, null);
                else
                    File.Move(temp, _filePath!);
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
        /// Gets or sets the path to TSM's TradeSkillMaster.lua (accounting data for the Ledger); empty = found automatically
        /// </summary>
        public string TsmSavedVariablesPath { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the path to the item names CSV file
        /// </summary>
        public string ItemNamesCsvPath { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the path to the item metadata CSV (quality, class, vendor price); empty = none
        /// </summary>
        public string ItemMetaCsvPath { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the path to the crafting recipe file (recipes.csv); empty = none (the Crafting tab then asks for the download)
        /// </summary>
        public string RecipesCsvPath { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets whether item names are also read from the WoW client's cache (read-only)
        /// </summary>
        public bool UseWowClientCache { get; set; } = true;

        /// <summary>
        /// Gets or sets whether the collector shows a Windows toast for new alerts (alerts are always stored)
        /// </summary>
        public bool ToastsEnabled { get; set; } = true;

        /// <summary>
        /// Gets or sets whether the viewer asks GitHub for a newer release (shortly after start and once a day)
        /// </summary>
        public bool CheckForUpdates { get; set; } = true;

        /// <summary>
        /// Gets or sets whether a newer release is downloaded in the background and installed when the viewer is closed
        /// </summary>
        public bool AutoInstallUpdates { get; set; } = false;

        /// <summary>Entries "&lt;full folder path&gt;|&lt;version&gt;" of unzipped releases whose install prompt the user switched off.</summary>
        public List<string> InstallPromptDismissed { get; set; } = new();

        /// <summary>"System" (follow Windows), "Light" or "Dark"; see <see cref="ThemeChoices.Parse"/>.</summary>
        [System.Text.Json.Serialization.JsonConverter(typeof(LenientStringConverter))]
        public string Theme { get; set; } = "System";

        /// <summary>The view that was open when the viewer closed (an <see cref="ViewModels.AppView"/> name); it opens there again.</summary>
        [System.Text.Json.Serialization.JsonConverter(typeof(LenientStringConverter))]
        public string LastView { get; set; } = "Items";

        /// <summary>The left panel is folded to its icon strip.</summary>
        public bool SidebarCollapsed { get; set; } = false;

        /// <summary>Crafting tab: use the cheaper of buying and crafting for each material (recursively).</summary>
        public bool CraftIntermediates { get; set; } = true;

        /// <summary>Crafting tab: only show recipes a character of the selected realm and faction knows (needs TSM's file).</summary>
        public bool OnlyKnownRecipes { get; set; } = false;

        /// <summary>The Crafting tab's shopping list: recipes and how many times each is crafted.</summary>
        [System.Text.Json.Serialization.JsonConverter(typeof(LenientShoppingListConverter))]
        public System.Collections.Generic.List<ShoppingEntry> ShoppingList { get; set; } = new();

        /// <summary>
        /// The user's saved Analysis views. Kept as raw JSON so that one damaged entry cannot make the whole
        /// settings file fail to load (see <see cref="ViewModels.SettingsAnalysisViewStore"/>).
        /// </summary>
        [System.Text.Json.Serialization.JsonConverter(typeof(LenientElementListConverter))]
        public System.Collections.Generic.List<System.Text.Json.JsonElement> AnalysisViews { get; set; } = new();

        /// <summary>
        /// The user's saved Items views (search, class, sort, columns). Raw JSON for the same reason as <see cref="AnalysisViews"/>
        /// (see <see cref="ViewModels.SettingsItemsViewStore"/>).
        /// </summary>
        [System.Text.Json.Serialization.JsonConverter(typeof(LenientElementListConverter))]
        public System.Collections.Generic.List<System.Text.Json.JsonElement> ItemsViews { get; set; } = new();

        /// <summary>Name of the Items view used last; empty = the default view.</summary>
        [System.Text.Json.Serialization.JsonConverter(typeof(LenientStringConverter))]
        public string LastItemsView { get; set; } = string.Empty;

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

        /// <summary>
        /// When true the collector never thins history: every snapshot stays at full resolution (the database grows
        /// without limit, roughly in proportion to the number of snapshots). Meant for building a data set for analysis or training.
        /// Already thinned data cannot be restored.
        /// </summary>
        public bool KeepFullHistory { get; set; } = false;
    }

    /// <summary>A recipe on the shopping list and how many times it is crafted.</summary>
    public sealed record ShoppingEntry(int SpellId, int Crafts);

    /// <summary>Reads the shopping list leniently: entries that are not {SpellId, Crafts} with positive numbers are dropped.</summary>
    public sealed class LenientShoppingListConverter : System.Text.Json.Serialization.JsonConverter<System.Collections.Generic.List<ShoppingEntry>>
    {
        public override System.Collections.Generic.List<ShoppingEntry> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var list = new System.Collections.Generic.List<ShoppingEntry>();
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                reader.Skip();
                return list;
            }
            using var doc = JsonDocument.ParseValue(ref reader);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("SpellId", out var spell) && spell.ValueKind == JsonValueKind.Number && spell.TryGetInt32(out int spellId)
                    && item.TryGetProperty("Crafts", out var crafts) && crafts.ValueKind == JsonValueKind.Number && crafts.TryGetInt32(out int n) && n > 0)
                    list.Add(new ShoppingEntry(spellId, n));
            }
            return list;
        }

        public override void Write(Utf8JsonWriter writer, System.Collections.Generic.List<ShoppingEntry> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var e in value)
            {
                writer.WriteStartObject();
                writer.WriteNumber("SpellId", e.SpellId);
                writer.WriteNumber("Crafts", e.Crafts);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
    }
}
