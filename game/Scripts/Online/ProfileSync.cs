using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using OpenScctGame.Options;

namespace OpenScctGame.Online;

/// <summary>
/// The settings record that follows a signed-in player between PCs: <c>{"version":1, "settings": {...}, "keys_spy":
/// "...", "keys_merc": "..."}</c>. Fields that belong to one PC are left out (<see cref="LocalKeys"/>). The key fields
/// are the texts of the key files, or null.
/// <see cref="AccountService"/> decides when to send and take it. Main thread only.
/// </summary>
public static class ProfileSync
{
    public const int Version = 1;

    public const string SpyKeysFile = "user://svm_keys_spy.ini";

    public const string MercKeysFile = "user://svm_keys_merc.ini";

    /// <summary>The settings keys each PC keeps for itself (GameSettings' JSON names).</summary>
    public static readonly string[] LocalKeys =
    [
        "display_mode", "display_monitor", "resolution", "fullscreen_resolution", "aspect_ratio", "picture_fit", "ultrawide", "resolution_scale", "auto_scale_fps", "graphics_driver", "responsive_smoke_quality", "vsync", "max_fps", "fps_spy", "fps_merc", "voice_input_device",
        "audio_output_mode", "audio_output_device", "menu_music_file",
    ];

    /// <summary>This PC's record, from the current settings and the key files.</summary>
    public static string Build(bool separateAppearance = false)
    {
        JsonObject settings = JsonNode.Parse(SettingsStore.Current.ToJson())?.AsObject() ?? new JsonObject();
        foreach (string key in LocalKeys)
        {
            settings.Remove(key);
        }

        if (separateAppearance)
        {
            foreach (string key in AppearanceKeys) settings.Remove(key);
        }

        var record = new JsonObject
        {
            ["version"] = Version,
            ["settings"] = settings,
            ["keys_spy"] = ReadText(SpyKeysFile),
            ["keys_merc"] = ReadText(MercKeysFile),
        };
        return record.ToJsonString();
    }

    /// <summary>
    /// Applies and saves a record from the master, keeping this PC's own fields. A missing key layout leaves this PC's
    /// file as it is. False when the record cannot be read.
    /// </summary>
    public static bool Apply(string data, bool separateAppearance = false)
    {
        JsonObject record;
        try
        {
            record = JsonNode.Parse(data)?.AsObject() ?? throw new JsonException("empty record");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            GD.PushWarning("Profile sync: the account's settings could not be read: " + e.Message);
            return false;
        }

        if (record["version"] is not JsonValue v || !v.TryGetValue(out int version) || version > Version)
        {
            GD.PushWarning("Profile sync: the account's settings come from a newer build; left alone.");
            return false;
        }

        if (record["settings"] is JsonObject remote)
        {
            JsonObject local = JsonNode.Parse(SettingsStore.Current.ToJson())?.AsObject() ?? new JsonObject();
            foreach (string key in LocalKeys)
            {
                remote.Remove(key);
                if (local[key] is { } value)
                {
                    remote[key] = value.DeepClone();
                }
            }

            // Revision-managed appearance belongs to another stream; an older settings document must not reset it.
            if (separateAppearance)
            {
                foreach (string key in AppearanceKeys) remote[key] = local[key]?.DeepClone();
            }

            try
            {
                GameSettings merged = GameSettings.FromJson(remote.ToJsonString());
                SettingsStore.Save(merged);
                SettingsApplier.ApplyAudio(merged);
            }
            catch (JsonException e)
            {
                GD.PushWarning("Profile sync: the account's settings could not be read: " + e.Message);
            }
        }

        WriteText(SpyKeysFile, record["keys_spy"]);
        WriteText(MercKeysFile, record["keys_merc"]);
        return true;
    }

    private static readonly string[] AppearanceKeys = ["cosmetics_spy", "cosmetics_merc", "title"];

    private static string? ReadText(string file)
    {
        string path = ProjectSettings.GlobalizePath(file);
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Profile sync: could not read {file}: {e.Message}");
            return null;
        }
    }

    private static void WriteText(string file, JsonNode? value)
    {
        if (value is not JsonValue text || !text.TryGetValue(out string? contents) || contents is null)
        {
            return;
        }

        string path = ProjectSettings.GlobalizePath(file);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, contents);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Profile sync: could not write {file}: {e.Message}");
        }
    }
}
