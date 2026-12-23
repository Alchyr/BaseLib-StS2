using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using BaseLib.Config.UI;
using BaseLib.Extensions;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;

namespace BaseLib.Config;

// NMainMenu is recreated every time you return from a run, etc., so this isn't a run-once as it seems.
// We also check for errors when exiting the mod config submenu, as that won't trigger this code.
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
public static class NMainMenu_Ready_Patch
{
    public static void Postfix()
    {
        if (ModConfig.ModConfigLogger.PendingUserMessages.Count == 0) return;
        Callable.From(ModConfig.ShowAndClearPendingErrors).CallDeferred();
    }
}

[HarmonyPatch(typeof(NGame), nameof(NGame.Quit))]
public static class NGameQuitModConfigSavePatch
{
    public static void Prefix()
    {
        BaseLibMain.Logger.Info("NGame.Quit(): saving all ModConfigs");
        foreach (var modConfig in ModConfigRegistry.GetAll())
            modConfig.Save();
    }
}

/// <summary>
/// Base class for a mod's settings: the static properties of the subclass. They are stored in BaseLib's mod storage,
/// normally in one file per assembly, named after it.
/// </summary>
public abstract class ModConfig
{
    private const string SettingsTheme = "res://themes/settings_screen_line_header.tres";

    // NaN and infinity don't exist in JSON; this stores them as strings instead of throwing
    private static readonly JsonSerializerOptions PrimitiveOptions = new()
        { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    /// <summary>
    /// Event that fires when <see cref="Changed()"/> is called. Custom controls must call Changed() when mutating
    /// a property.
    /// </summary>
    public event EventHandler? ConfigChanged;
    public event Action? OnConfigReloaded;
    public void ConfigReloaded() => OnConfigReloaded?.Invoke();

    private ModConfigFile? _file; // Null if there are no settings to store, or no access to the storage
    public string ModPrefix { get; private set; }
    [ConfigIgnore] public string? ModId { get; set; } // Injected by ModConfigRegistry

    private readonly string _modConfigName;
    private CancellationTokenSource? _saveDebounceToken;
    private readonly SemaphoreSlim _configFileLock = new SemaphoreSlim(1, 1);
    private readonly Lock _debounceLock = new();
    private int _failedSaves; // In a row

    protected readonly List<PropertyInfo> ConfigProperties = [];
    private readonly Dictionary<string, object?> _defaultValues = new();
    private bool _hasVisibleSettings;
    private bool _hasButton;

    public static class ModConfigLogger
    {
        public static List<string> PendingUserMessages { get; } = [];

        /// <summary>
        /// Show a message in the console, and optionally in the GUI. Only use showInGui=true if truly necessary;
        /// players won't enjoy having warnings/errors shoved in their faces unless it's something that truly impacts them.
        /// </summary>
        public static void Warn(string message, bool showInGui = false)
        {
            BaseLibMain.Logger.Warn(message);
            if (showInGui && !PendingUserMessages.Contains(message)) PendingUserMessages.Add(message);
        }

        /// <inheritdoc cref="Warn" />
        public static void Error(string message, bool showInGui = true)
        {
            BaseLibMain.Logger.Error(message);
            if (showInGui && !PendingUserMessages.Contains(message)) PendingUserMessages.Add(message);
        }
    }

    static ModConfig()
    {
        // Enable serialization/deserialization of Godot.Color, preserving "overbright" values (>1.0)
        TypeDescriptor.AddAttributes(typeof(Color), new TypeConverterAttribute(typeof(GodotColorConverter)));
    }

    protected ModConfig() : this(null) { }

    /// <summary>
    /// Only for mods that passed a filename to older BaseLib versions.
    /// </summary>
    /// <param name="legacyFilename">Only used to find the settings saved by older BaseLib versions; it doesn't affect
    /// where they are stored now. A released mod that passes it should keep doing so, or its users may lose their
    /// settings.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ModConfig(string? legacyFilename)
    {
        ModPrefix = GetType().GetPrefix();
        ModId = null;
        _modConfigName = GetType().Assembly.GetName().Name!;

        CheckConfigProperties();
        Init(legacyFilename);
    }

    public bool HasSettings() => ConfigProperties.Count > 0;
    public bool HasVisibleSettings() => _hasVisibleSettings;

    /// <summary>
    /// True if there are saved settings that couldn't be read. The properties then have their default values, and saving
    /// is refused, as it would overwrite the saved settings. A later successful <see cref="Load()"/> clears it.
    /// </summary>
    internal bool HasUnreadSettings { get; private set; }

    /// <summary>
    /// If true, this ModConfig will show up in the mod list. By default, a mod is shown if it has any visible setting
    /// or button, but for a fully custom UI, there may be rare cases where you need to override this.
    /// </summary>
    public virtual bool VisibleInModList() => _hasVisibleSettings || _hasButton;

    private void CheckConfigProperties()
    {
        var configType = GetType();

        _hasVisibleSettings = false;
        _hasButton = false;
        ConfigProperties.Clear();

        foreach (var property in configType.GetProperties())
        {
            if (property.GetCustomAttribute<ConfigIgnoreAttribute>() != null) continue;
            if (!property.CanRead || !property.CanWrite) continue;
            if (property.GetMethod?.IsStatic != true)
            {
                ModConfigLogger.Warn($"Ignoring {_modConfigName} property {property.Name}: only static properties are supported");
                continue;
            }

            ConfigProperties.Add(property);

            if (property.GetCustomAttribute<ConfigHideInUI>() == null)
                _hasVisibleSettings = true;
        }

        _hasButton = configType
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
            .Any(m => m.GetCustomAttribute<ConfigButtonAttribute>() != null);
    }

    public T? GetDefaultValue<T>(string propertyName)
    {
        if (_defaultValues.TryGetValue(propertyName, out var val) && val is T typedValue)
        {
            return typedValue;
        }

        return default;
    }

    /// <summary>
    /// Restores the default value for all relevant config properties: all except those marked with
    /// [<see cref="ConfigIgnoreAttribute">ConfigIgnore</see>] or
    /// [<see cref="ConfigIgnoreRestoreDefaultsAttribute">ConfigIgnoreRestoreDefaults</see>].
    /// </summary>
    protected virtual void RestoreDefaultsNoConfirm()
    {
        foreach (var property in ConfigProperties)
        {
            if (property.GetCustomAttribute<ConfigIgnoreRestoreDefaultsAttribute>() != null) continue;

            var defaultValue = GetDefaultValue<object?>(property.Name);
            property.SetValue(null, defaultValue);
        }

        Save();
        OnConfigReloaded?.Invoke();
    }

    public abstract void SetupConfigUI(Control optionContainer);

    private void Init(string? legacyFilename)
    {
        foreach (var property in ConfigProperties)
        {
            _defaultValues.TryAdd(property.Name, property.GetValue(null));
        }

        if (!HasSettings()) return;

        try
        {
            _file = new ModConfigFile(GetType(), legacyFilename);

            if (_file.HasSavedFile)
            {
                HasUnreadSettings = true; // Until Load() has read them
                Load();
            }
            else Save(); // Save default values
        }
        catch (Exception e)
        {
            // Probably a game update that changed ModStorage. Go on without a file, so that the mods still load.
            _file = null;
            HasUnreadSettings = false;
            ModConfigLogger.Error("BaseLib failed to access its ModStorage. All mods use their default settings for now, " +
                                  "and changes to them won't be saved. Updating BaseLib may fix this.");
            BaseLibMain.Logger.Error($"Can't store the settings of {GetType().FullName}: {e}");
        }
    }

    public void Changed()
    {
        ConfigChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Static helper to reload your mod's config, for when you don't have easy access to the instance.
    /// </summary>
    /// <typeparam name="T">Your ModConfig subclass</typeparam>
    /// <example><code>
    /// internal class MyConfig : SimpleModConfig { ... }
    /// ModConfig.Load&lt;MyConfig&gt;();
    /// </code></example>
    public static void Load<T>() where T : ModConfig
    {
        ModConfigRegistry.Get<T>()?.Load();
    }

    /// <summary>
    /// <para>Save after <paramref name="delayMs"/> ms, unless SaveDebounced was called again during the delay, in which
    /// case the old request is canceled and the new one replaces it.</para>
    /// <para>Note that you ONLY ever need to call this if you yourself modify the properties at runtime. BaseLib will
    /// always save when the user changes something in the settings screen.</para>
    /// </summary>
    /// <typeparam name="T">Your ModConfig subclass</typeparam>
    /// <example><code>
    /// internal class MyConfig : SimpleModConfig { ... }
    /// ModConfig.SaveDebounced&lt;MyConfig&gt;();
    /// </code></example>
    public static void SaveDebounced<T>(int delayMs = 1000) where T : ModConfig
    {
        ModConfigRegistry.Get<T>()?.SaveDebounced(delayMs);
    }

    /// <summary>
    /// <para>Save after <paramref name="delayMs"/> ms, unless SaveDebounced was called again during the delay, in which case
    /// the old request is canceled and the new one replaces it.</para>
    /// <para>Note that you ONLY ever need to call this if you yourself modify the properties at runtime. BaseLib will always
    /// save when the user changes something in the settings screen.</para>
    /// </summary>
    public void SaveDebounced(int delayMs = 1000) => SaveDebouncedInternal(delayMs);

    private async void SaveDebouncedInternal(int delayMs = 1000)
    {
        try
        {
            // Cancel the previous request, if any, prior to replacing it; lock to prevent a race condition
            // when SaveDebounced is called from multiple threads simultaneously
            CancellationToken token;
            lock (_debounceLock)
            {
                _saveDebounceToken?.Cancel();
                _saveDebounceToken = new CancellationTokenSource();
                token = _saveDebounceToken.Token;
            }

            await Task.Delay(delayMs, token);

            if (!await _configFileLock.WaitAsync(TimeSpan.FromSeconds(3), token))
            {
                BaseLibMain.Logger.Warn($"Timed out waiting for {_modConfigName} save lock in SaveDebounced; skipping save");
                return;
            }

            try
            {
                SaveInternal();
            }
            finally
            {
                _configFileLock.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // Another save request came in to replace this one; this is fully expected
        }
        catch (Exception ex)
        {
            ModConfigLogger.Error($"Failed to save config for {_modConfigName}: {ex.Message}", false);
        }
    }

    /// <summary>
    /// Immediately save the current configuration to disk. Prefer using <see cref="SaveDebounced"/> (on the instance or
    /// its static variant) instead unless you absolutely must save *now*. Indeed, using SaveDebounced(0) is likely still
    /// better than calling this directly.<br/>
    /// </summary>
    public void Save()
    {
        if (!_configFileLock.Wait(TimeSpan.FromSeconds(3)))
        {
            BaseLibMain.Logger.Warn($"Timed out waiting to save config {_modConfigName}.");
            return;
        }

        try { SaveInternal(); }
        catch (Exception ex)
        {
            ModConfigLogger.Error($"Failed to save config {_modConfigName}.");
            BaseLibMain.Logger.Error(ex.ToString());
        }
        finally { _configFileLock.Release(); }
    }

    private void SaveInternal()
    {
        if (_file == null) return;

        if (HasUnreadSettings)
        {
            ModConfigLogger.Warn($"Not saving config {_modConfigName}: its saved settings couldn't be read, and would be overwritten.");
            return;
        }

        Dictionary<string, JsonElement> values = [];

        // Convert all the values. If one fails, the file keeps its stored value.
        foreach (var property in ConfigProperties)
        {
            try
            {
                values.Add(property.Name, ToJson(property));
            }
            catch (Exception ex)
            {
                ModConfigLogger.Warn($"Failed to convert {_modConfigName} property {property.Name} for saving; " +
                                     $"any previously saved value is kept. Error: {ex.Message}");
            }
        }

        if (_file.Write(values))
        {
            _failedSaves = 0;
            return;
        }

        _failedSaves++;
        ModConfigLogger.Error($"Failed to save config {_modConfigName}. Saving will be tried again.", _failedSaves == 1);
        if (_failedSaves <= 3) SaveDebounced(2000); // After that, the next change or quitting the game saves again
    }

    private static JsonElement ToJson(PropertyInfo property)
    {
        var value = property.GetValue(null);

        if (property.GetCustomAttribute<ConfigSerializeAttribute>() != null)
        {
            var element = JsonSerializer.SerializeToElement(value, property.PropertyType);

            // Older versions stored all values as strings of JSON, so when loading, a string is always parsed as
            // JSON. A value that is itself a string must therefore be stored that way.
            return element.ValueKind == JsonValueKind.String ? JsonSerializer.SerializeToElement(element.GetRawText()) : element;
        }

        // Numbers, bools and chars (but not enums, which aren't primitive)
        if (value is decimal || value?.GetType().IsPrimitive == true)
            return JsonSerializer.SerializeToElement(value, value.GetType(), PrimitiveOptions);

        return JsonSerializer.SerializeToElement(
            TypeDescriptor.GetConverter(property.PropertyType).ConvertToInvariantString(value)
            ?? throw new InvalidOperationException("Converter returned null."));
    }

    public void Load()
    {
        if (!_configFileLock.Wait(TimeSpan.FromSeconds(3)))
        {
            BaseLibMain.Logger.Warn($"Timed out waiting to load config {_modConfigName}.");
            return;
        }

        try
        {
            LoadInternal();
        }
        finally
        {
            _configFileLock.Release();
        }
    }

    private void LoadInternal()
    {
        if (_file == null) return;

        // On a reload, the values in memory are the user's settings, not the defaults
        var isReload = !HasUnreadSettings;
        var result = _file.Read(out var values);
        if (result != ModConfigFile.ReadResult.Unreadable) HasUnreadSettings = false;

        // Missing or bad values, or an empty or corrupt file. If true, the file is re-saved below to repair it.
        var hasSoftErrors = false;

        switch (result)
        {
            case ModConfigFile.ReadResult.Missing:
                ModConfigLogger.Error($"Load for {_modConfigName} failed. File not found: {_file.FileName}");
                return;

            case ModConfigFile.ReadResult.Unreadable when isReload:
                // Only this reload failed: the current values are fine, and can still be saved
                ModConfigLogger.Warn($"Couldn't reload the settings for {_modConfigName}, keeping the current values.");
                return;

            case ModConfigFile.ReadResult.Unreadable:
                ModConfigLogger.Error($"Couldn't read the saved settings for {_modConfigName}. " +
                                      "Another program may be using the file.\n" +
                                      $"Your settings are safe, but {_modConfigName} uses its default settings for now. " +
                                      "Restart the game to try again.");
                return;

            case ModConfigFile.ReadResult.Empty:
                ModConfigLogger.Warn($"Config file {_modConfigName} was empty or null, likely due to a previous crash. " +
                                     (isReload ? "Keeping the current values." : "Restoring config to defaults."));
                hasSoftErrors = true;
                break;

            case ModConfigFile.ReadResult.Corrupt:
                ModConfigLogger.Error(
                    $"Failed to parse mod configuration for {_modConfigName}; the file is corrupt.\n" +
                    $"The broken file was kept as: {_file.BrokenFileName}\n" +
                    (isReload ? "The current settings were kept." : "The mod's configuration has been restored to default."));
                hasSoftErrors = true;
                break;

            case ModConfigFile.ReadResult.Ok:
                foreach (var property in ConfigProperties)
                {
                    if (!values!.TryGetValue(property.Name, out var value))
                    {
                        // Missing value; might be due to a new mod version, etc. Re-save later to fill it in.
                        ModConfigLogger.Warn($"Config {_modConfigName} has no value for {property.Name}; will re-save to fill in the default.");
                        hasSoftErrors = true;
                        continue;
                    }

                    if (!TryApplyPropertyValue(property, value)) hasSoftErrors = true;
                }

                if (hasSoftErrors)
                    ModConfigLogger.Warn($"Loaded config {_modConfigName} with some missing or invalid fields.");
                break;
        }

        if (!hasSoftErrors) return;

        // If we got here via Load() we hold _configFileLock, so we can't call Save() here, or it will deadlock
        ModConfigLogger.Warn($"Re-saving config {_modConfigName} to repair missing or invalid values.");
        SaveInternal();
    }

    // Convert a single value and update the property. Return true on success, false on failure.
    // Any value may be stored as a string, as older BaseLib versions did.
    private static bool TryApplyPropertyValue(PropertyInfo property, JsonElement value)
    {
        try
        {
            object? configVal = null;
            var text = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
            if (property.GetCustomAttribute<ConfigSerializeAttribute>() != null)
            {
                configVal = JsonSerializer.Deserialize(text, property.PropertyType);
            }
            else if (value.ValueKind != JsonValueKind.Null)
            {
                var converter = TypeDescriptor.GetConverter(property.PropertyType);
                configVal = converter.ConvertFromInvariantString(text);
            }

            if (configVal == null)
            {
                ModConfigLogger.Warn($"Failed to load saved config value \"{value}\" for property {property.Name}:" +
                                     "Converter returned null.");
                return false;
            }

            var oldVal = property.GetValue(null);
            if (!configVal.Equals(oldVal))
            {
                property.SetValue(null, configVal);
            }

            return true;
        }
        catch (Exception ex)
        {
            ModConfigLogger.Warn($"Failed to load saved config value \"{value}\" for property {property.Name}. " +
                                 $"Error: {ex.Message}");
            return false;
        }
    }

    protected string GetLabelText(string labelName)
    {
        return GetLabelText(labelName, true);
    }
    protected string GetLabelText(string labelName, bool slugify)
    {
        var key = slugify ? StringHelper.Slugify(labelName) : labelName;
        var loc = LocString.GetIfExists("settings_ui", $"{ModPrefix}{key}.title");
        return loc != null ? loc.GetFormattedText() : labelName;
    }

    protected static string GetBaseLibLabelText(string labelName)
    {
        var loc = LocString.GetIfExists("settings_ui", $"BASELIB-{StringHelper.Slugify(labelName)}.title");
        return loc != null ? loc.GetFormattedText() : labelName;
    }

    /// <summary>
    /// Creates a raw control, with no layout (label, margins), no automatic hover tip, etc.<br/>
    /// Use the Create*Option methods instead unless you need a custom layout (or use them, and customize them).
    /// </summary>
    /// <param name="property">The property this control is bound to. Fetch with e.g. GetType().GetProperty() in
    /// a ModConfig.</param>
    protected NConfigTickbox CreateRawTickboxControl(PropertyInfo property)
    {
        var tickbox = new NConfigTickbox();
        tickbox.Initialize(this, property);
        return tickbox;
    }

    /// <inheritdoc cref="CreateRawTickboxControl"/>
    protected NConfigSlider CreateRawSliderControl(PropertyInfo property)
    {
        var slider = new NConfigSlider();
        slider.Initialize(this, property);
        return slider;
    }

    /// <inheritdoc cref="CreateRawTickboxControl"/>
    protected NConfigLineEdit CreateRawLineEditControl(PropertyInfo property)
    {
        var lineEdit = new NConfigLineEdit();
        lineEdit.Initialize(this, property);
        return lineEdit;
    }

    /// <inheritdoc cref="CreateRawTickboxControl"/>
    protected NConfigColorPicker CreateRawColorPickerControl(PropertyInfo property)
    {
        var colorPicker = new NConfigColorPicker();
        colorPicker.Initialize(this, property);
        return colorPicker;
    }

    /// <summary>
    /// Creates a raw button control. You may want <see cref="SimpleModConfig.CreateButton" /> instead.
    /// </summary>
    /// <param name="labelText">The text to place on the button</param>
    /// <param name="onPressed">Action to perform when the user clicks/presses the button.</param>
    protected NConfigButton CreateRawButtonControl(string labelText, Action onPressed)
    {
        var button = new NConfigButton();
        button.Initialize(labelText, onPressed);
        return button;
    }

    /// <inheritdoc cref="CreateRawTickboxControl"/>
    protected NDropdownPositioner CreateRawDropdownControl(PropertyInfo property)
    {
        var dropdown = new NConfigDropdown();
        dropdown.Initialize(this, property, ModPrefix, Changed);
        dropdown.SetFromProperty();

        var dropdownPositioner = new NDropdownPositioner();
        dropdownPositioner.SetCustomMinimumSize(new(324, 64));
        dropdownPositioner.FocusMode = Control.FocusModeEnum.None;
        dropdownPositioner.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        dropdownPositioner.SizeFlagsVertical = Control.SizeFlags.Fill;

        dropdownPositioner._dropdownNode = dropdown;

        dropdownPositioner.AddChild(dropdown);
        dropdownPositioner.MouseFilter = Control.MouseFilterEnum.Ignore;

        return dropdownPositioner;
    }

    /// <inheritdoc cref="CreateRawTickboxControl"/>
    public static MegaRichTextLabel CreateRawLabelControl(string labelText, int fontSize)
    {
        var kreonNormal = PreloadManager.Cache.GetAsset<Font>("res://themes/kreon_regular_shared.tres");
        var kreonBold = PreloadManager.Cache.GetAsset<Font>("res://themes/kreon_bold_shared.tres");

        MegaRichTextLabel label = new()
        {
            Name = "Label",
            Theme = PreloadManager.Cache.GetAsset<Theme>(SettingsTheme),
            AutoSizeEnabled = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            BbcodeEnabled = true,
            ScrollActive = false,
            VerticalAlignment = VerticalAlignment.Center,
            Text = labelText
        };

        label.AddThemeFontOverride("normal_font", kreonNormal);
        label.AddThemeFontOverride("bold_font", kreonBold);
        label.AddThemeFontSizeOverrideAll(fontSize);

        return label;
    }

    protected static ColorRect CreateDividerControl()
    {
        return new ColorRect
        {
            Name = "Divider",
            CustomMinimumSize = new Vector2(0, 2),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Color = new Color(0.909804f, 0.862745f, 0.745098f, 0.25098f)
        };
    }

    public static void ShowAndClearPendingErrors()
    {
        var pendingMessages = ModConfigLogger.PendingUserMessages;
        if (pendingMessages.Count <= 0) return;

        var errorPopup = NErrorPopup.Create("Mod configuration error",
            string.Join('\n', pendingMessages), false);
        if (errorPopup == null || NModalContainer.Instance == null) return;
        NModalContainer.Instance.Add(errorPopup);

        var vertPopup = errorPopup.GetNodeOrNull<NVerticalPopup>("VerticalPopup");
        if (vertPopup == null) return;
        vertPopup.BodyLabel.AddThemeFontSizeOverrideAll(22);

        pendingMessages.Clear();
    }
}