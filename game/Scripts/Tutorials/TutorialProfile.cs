using System;
using System.IO;
using System.Text.Json;
using Godot;
using OpenScct.Game.GameFlow;
using OpenScctGame.Options;

namespace OpenScctGame.Tutorials;

/// <summary>
/// The tutorial progress of the player profile (spec/game/tutorials.md), kept in <c>user://tutorials.json</c>. The
/// in-game help flag is never saved.
/// </summary>
public static class TutorialProfile
{
    public const string FilePath = "user://tutorials.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static TutorialProgress? _current;

    /// <summary>The saved progress, loaded once (the defaults in smoke runs, as the settings are).</summary>
    public static TutorialProgress Current => _current ??= Load();

    /// <summary>
    /// SPlayerProfile.bDisplayHelpInGame: shows help paths and help-only hints. Set by Visit a Map, cleared by any
    /// other launch and by the Tutorials page.
    /// </summary>
    public static bool DisplayHelpInGame { get; set; }

    public static string GlobalPath => ProjectSettings.GlobalizePath(FilePath);

    private static TutorialProgress Load()
    {
        if (SettingsStore.Isolated || !File.Exists(GlobalPath))
        {
            return new TutorialProgress();
        }

        try
        {
            return JsonSerializer.Deserialize<TutorialProgress>(File.ReadAllText(GlobalPath), Json) ?? new TutorialProgress();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Could not read {FilePath}: {e.Message}");
            return new TutorialProgress();
        }
    }

    /// <summary>Writes the progress (Controller.RequestWriteProfile); nothing in smoke runs.</summary>
    public static void Save()
    {
        if (SettingsStore.Isolated)
        {
            return;
        }

        try
        {
            File.WriteAllText(GlobalPath, JsonSerializer.Serialize(Current, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Could not save {FilePath}: {e.Message}");
        }
    }
}
