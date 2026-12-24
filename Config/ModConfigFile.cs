using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BaseLib.Extensions;
using MegaCrit.Sts2.Core.Modding;

namespace BaseLib.Config;

/// <summary>
/// The file that stores one <see cref="ModConfig"/>'s values, in BaseLib's mod storage. It has no locking of its own:
/// <see cref="ModConfig"/> calls it under its config file lock.
/// The file is one JSON object, with the property names as keys. Keys starting with <c>$</c> are reserved for BaseLib.
/// </summary>
internal sealed class ModConfigFile
{
    internal enum ReadResult
    {
        /// <summary>The file was read and parsed.</summary>
        Ok,
        /// <summary>There is no file.</summary>
        Missing,
        /// <summary>The file is blank or contains JSON <c>null</c>.</summary>
        Empty,
        /// <summary>The file isn't valid JSON for a config. It was backed up, so it can be overwritten.</summary>
        Corrupt,
        /// <summary>The file couldn't be read, or it is corrupt and couldn't be backed up.</summary>
        Unreadable,
    }

    private const string Folder = "mod_configs/";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // The config type that uses each file name (assembly name or full type name)
    private static readonly ConcurrentDictionary<string, Type> NameOwners = new(StringComparer.OrdinalIgnoreCase);

    private readonly ModStorage _storage;
    private readonly string _name;
    private readonly LegacyConfigMigration _legacy;

    // The file's entries as of the last read or write, to skip saves that change nothing, and to keep entries that
    // aren't properties (e.g. of a newer mod version). Null if the file must be written.
    private Dictionary<string, JsonElement>? _stored;

    /// <summary>The file name, for messages (e.g. <c>MyMod.json</c>).</summary>
    public string FileName => Path.GetFileName(_name);

    /// <summary>The name of the file that has the corrupt data after <see cref="ReadResult.Corrupt"/>, for messages.</summary>
    public string BrokenFileName => Path.GetFileName(BackupNameFor(_name));

    public ModConfigFile(Type configType, string? legacyFilename)
    {
        _storage = ModStorage.For(BaseLibMain.ModId);

        // Only one config per assembly can use the assembly's name
        var assemblyName = configType.Assembly.GetName().Name!;
        var isOwner = NameOwners.GetOrAdd(assemblyName, configType) == configType;
        var baseName = isOwner ? assemblyName : configType.FullName!;
        _name = StorageNameFor(baseName);

        // Full type names aren't unique across mods. Extremely rare edge case, though, as it would require multiple mods
        // to have multiple configs that clash.
        var owner = NameOwners.GetOrAdd(baseName, configType);
        if (owner != configType)
        {
            ModConfig.ModConfigLogger.Error(
                $"Two mod configs use the same settings file, {FileName}, and may overwrite each other's settings: " +
                $"{owner.FullName} in {owner.Assembly.GetName().Name}, and {configType.FullName} in {assemblyName}.\n" +
                "Please report this to the authors of these mods.");
        }

        _legacy = new LegacyConfigMigration(legacyFilename ?? configType.GetRootNamespace());

        // Normally done by the migration, but not if copying or renaming the old file failed then
        if (Exists) _legacy.Retire();
    }

    /// <summary>
    /// The file's full name in the storage. If the storage would refuse <paramref name="baseName"/>, a shortened and
    /// hashed form of it is used.
    /// </summary>
    internal static string StorageNameFor(string baseName)
    {
        // The backup name is the longest one, so if it is allowed, the normal name is too
        if (ModStorageRules.CheckDataName(BackupNameFor($"{Folder}{baseName}.json")) == null)
            return $"{Folder}{baseName}.json";

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(baseName)), 0, 4);
        var safeName = string.Concat(baseName.Take(39).Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_'));
        return $"{Folder}{safeName}-{hash}.json";
    }

    private static string BackupNameFor(string name) => Path.ChangeExtension(name, ".broken.json");

    private bool Exists => _storage.Exists(_name);

    /// <summary>True if there are saved settings, here or in the location used by older BaseLib versions.</summary>
    public bool HasSavedFile => Exists || _legacy.HasFile;

    /// <summary>
    /// Reads and parses the file. If there is none, migrates the one from older BaseLib versions, if any.
    /// </summary>
    /// <param name="values">The stored values; only set for <see cref="ReadResult.Ok"/>.</param>
    public ReadResult Read(out Dictionary<string, JsonElement>? values)
    {
        values = null;
        string? text;

        if (Exists)
        {
            text = ReadTextWithRetry();
            if (text != null && Parse(text, out _) != ReadResult.Ok)
            {
                // Retry: another program may have been in the middle of writing it
                Thread.Sleep(100);
                text = ReadTextWithRetry();
            }

            if (text == null) return Exists ? ReadResult.Unreadable : ReadResult.Missing;
        }
        else if (_legacy.HasFile)
        {
            var bytes = _legacy.Migrate(_storage, _name);
            if (bytes == null) return ReadResult.Unreadable;

            text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        }
        else return ReadResult.Missing;

        var result = Parse(text, out values);

        // Drop invalid entries, as they would make every save fail. A dropped setting gets its default value.
        foreach (var (key, value) in values ?? [])
        {
            if (IsUsable(value)) continue;
            BaseLibMain.Logger.Warn($"Ignoring the entry {key} in config file {FileName}: its value is invalid.");
            values!.Remove(key);
        }

        _stored = values;
        if (result != ReadResult.Corrupt) return result;

        // Copy, not move: the file must still be there if saving the defaults fails or the game crashes.
        // This also fails if the migration couldn't write the file. The old file is then still there for the next try.
        if (_storage.Copy(_name, BackupNameFor(_name))) return ReadResult.Corrupt;

        BaseLibMain.Logger.Warn($"The config file {FileName} is corrupt, and backing it up to {BrokenFileName} failed.");
        return ReadResult.Unreadable;
    }

    // Retries briefly: antivirus software or sync tools may lock the file for a moment
    private string? ReadTextWithRetry()
    {
        var text = _storage.ReadText(_name);
        for (var retry = 0; retry < 3 && text == null && Exists; retry++)
        {
            Thread.Sleep(100);
            text = _storage.ReadText(_name);
        }

        return text;
    }

    private static ReadResult Parse(string text, out Dictionary<string, JsonElement>? values)
    {
        values = null;
        if (string.IsNullOrWhiteSpace(text)) return ReadResult.Empty;

        try
        {
            values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text);
            return values == null ? ReadResult.Empty : ReadResult.Ok;
        }
        catch (JsonException)
        {
            return ReadResult.Corrupt;
        }
    }

    // JsonElement accepts some invalid values when parsing, and only throws when they are used.
    // Check them immediately to avoid issues later.
    private static bool IsUsable(JsonElement value)
    {
        try
        {
            return JsonElement.DeepEquals(value, value);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>
    /// Writes the values to the file, and keeps its other entries. Does nothing if that wouldn't change the file.
    /// </summary>
    /// <param name="values">The values to store. The file's other entries are added to it.</param>
    /// <returns>False if the write failed; the old file is then intact.</returns>
    public bool Write(Dictionary<string, JsonElement> values)
    {
        foreach (var (key, value) in _stored ?? []) values.TryAdd(key, value);

        // All stored keys are in values now, so if the counts are equal, the keys are too
        if (values.Count == _stored?.Count && values.All(v => JsonElement.DeepEquals(v.Value, _stored[v.Key])) && Exists)
            return true;

        if (!_storage.WriteText(_name, JsonSerializer.Serialize(values, JsonOptions))) return false;

        _stored = values;
        return true;
    }
}