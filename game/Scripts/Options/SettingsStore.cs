using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json.Serialization;
using Godot;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

/// <summary>The settings file <c>user://settings.json</c>. Keeps the older <c>settings.cfg</c> in step.</summary>
public static class SettingsStore
{
    public const string FilePath = "user://settings.json";

    private static GameSettings? _current;
    private static IReadOnlyList<KeyValuePair<string, string>>? _overrides;
    private static bool _overridesReported;

    /// <summary>Raised with the saved settings after <see cref="Save"/>.</summary>
    public static event Action<GameSettings>? Saved;

    /// <summary>Whether the player ever saved. Display settings apply at start only then.</summary>
    public static bool Exists => System.IO.File.Exists(GlobalPath);

    public static string GlobalPath => ProjectSettings.GlobalizePath(FilePath);

    public static GameSettings Current => _current ?? Use(LoadCurrent());

    private static GameSettings Use(GameSettings settings)
    {
        _current = settings;
        AccessibilityView.Apply(settings.Accessibility);
        return settings;
    }

    /// <summary>True in smoke runs: always the defaults. <see cref="Save"/> writes no file.</summary>
    public static bool Isolated { get; set; }

    /// <summary>The <c>--svm-setting=key=value</c> overrides. With any <see cref="Save"/> writes no file.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Overrides =>
        _overrides ??= LaunchOptions.Parse(OS.GetCmdlineUserArgs()).SettingOverrides;

    private static GameSettings LoadCurrent()
    {
        if (Isolated)
        {
            var defaults = new GameSettings();
            defaults.Clamp();
            ApplyOverrides(defaults);
            return defaults;
        }

        bool existed = Exists;
        GameSettings s = GameSettings.Load(GlobalPath);
        if (!existed)
        {
            UiSettings ui = UiSettings.Current;
            s.PlayerName = ui.PlayerName;
            s.InvertY = ui.InvertMouse;
            s.Clamp();
        }

        ApplyOverrides(s);
        return s;
    }

    /// <summary>Applies the overrides to <paramref name="settings"/> in place. The first call prints them.</summary>
    private static void ApplyOverrides(GameSettings settings)
    {
        if (Overrides.Count == 0) return;
        bool report = !_overridesReported;
        _overridesReported = true;
        GameSettings result = settings;
        foreach ((string key, string value) in Overrides)
        {
            if (SettingsConsole.Set(result, key, value, out string problem) is { } next)
            {
                result = next;
                if (report) GD.Print($"Setting override for this run only: {key} = {SettingsConsole.Get(next, key)}");
            }
            else if (report)
            {
                GD.PushError($"--svm-setting={key}={value} ignored: {problem}");
            }
        }

        if (ReferenceEquals(result, settings)) return;
        foreach (PropertyInfo property in typeof(GameSettings).GetProperties())
        {
            if (property.SetMethod is not null && property.IsDefined(typeof(JsonPropertyNameAttribute), false))
                property.SetValue(settings, property.GetValue(result));
        }
    }

    /// <summary>Makes <paramref name="settings"/> current, writes the file and raises <see cref="Saved"/>.</summary>
    public static Error Save(GameSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ApplyOverrides(settings);
        settings.Clamp();
        // Launch overrides are for this run only. Leave the player's file alone.
        if (Isolated || Overrides.Count > 0)
        {
            Use(settings);
            Saved?.Invoke(settings);
            return Error.Ok;
        }

        Error result = Error.Ok;
        try
        {
            settings.Save(GlobalPath);
        }
        catch (System.IO.IOException e)
        {
            GD.PushWarning($"Could not save {FilePath}: {e.Message}");
            result = Error.FileCantWrite;
        }
        catch (UnauthorizedAccessException e)
        {
            GD.PushWarning($"Could not save {FilePath}: {e.Message}");
            result = Error.FileNoPermission;
        }

        if (result != Error.Ok) return result;
        Use(settings);
        SettingsApplier.WriteStartOverrides(settings);
        UiSettings ui = UiSettings.Current;
        ui.PlayerName = settings.PlayerName;
        ui.InvertMouse = settings.InvertY;
        ui.Save();
        Saved?.Invoke(settings);
        return result;
    }

    /// <summary>Saves one toggled value without <see cref="Saved"/>, which would undo other toggles.</summary>
    public static void Persist()
    {
        if (Isolated || Overrides.Count > 0 || _current is null) return;
        try
        {
            _current.Save(GlobalPath);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Could not save {FilePath}: {e.Message}");
        }
    }

    /// <summary>Forgets the loaded settings (tests).</summary>
    public static void Reset(GameSettings? settings = null)
    {
        _current = null;
        if (settings is not null) Use(settings);
        else AccessibilityView.Apply(new AccessibilitySettings());
    }
}
