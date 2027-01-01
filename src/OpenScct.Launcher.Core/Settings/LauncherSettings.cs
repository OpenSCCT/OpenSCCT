using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using OpenScct.Launcher.Install;

namespace OpenScct.Launcher.Settings;

/// <summary>Player preferences in launcher.json; releases come from the built-in official source.</summary>
public sealed class LauncherSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public bool IncludePrereleases { get; set; }

    private Retail.RetailProfiles _retail = new();
    public Retail.RetailProfiles Retail { get => _retail; set => _retail = value ?? new(); }

    /// <summary>A manually located Steam installation used to build Godot's stock content.</summary>
    public string? GodotSteamFolder { get; set; }

    /// <summary>The editor has its own release channel, independent of the game.</summary>
    public bool EditorIncludePrereleases { get; set; }

    /// <summary>Last selected edition or tool: Ps2, Retail, Unreal, Game (Godot), or Editor.</summary>
    public string SelectedProduct { get; set; } = "Game";

    /// <summary>Check for game updates when its launcher tab opens.</summary>
    public bool CheckOnStart { get; set; } = true;

    /// <summary>Check the launcher release feed when opening an original game. Local media setup works offline by default.</summary>
    public bool OriginalCheckOnStart { get; set; }

    /// <summary>Check for editor updates when its launcher tab opens, independent of the game.</summary>
    public bool EditorCheckOnStart { get; set; } = true;

    /// <summary>The Unreal Engine build has its own release channel, independent of the game and the editor.</summary>
    public bool UnrealIncludePrereleases { get; set; }

    /// <summary>Check for Unreal build updates when its launcher tab opens, independent of the other tabs.</summary>
    public bool UnrealCheckOnStart { get; set; } = true;

    /// <summary>
    /// The GitHub repository ("owner/name") the Unreal build's releases come from, or null for the built-in one. An
    /// invalid value is ignored (<see cref="Unreal.UnrealService.IsValidRepository"/>).
    /// </summary>
    public string? UnrealRepository { get; set; }

    /// <summary>A player-selected folder containing compiled SVMap map folders.</summary>
    public string? UnrealMapModRoot { get; set; }

    public bool UnrealMapModsEnabled { get; set; }

    /// <summary>The background video plays on the Play page.</summary>
    public bool FilmPlaying { get; set; } = true;

    /// <summary>Close the launcher when a game starts, instead of minimising it.</summary>
    public bool CloseOnPlay { get; set; }

    /// <summary>The player's switches for the extra games, or null while never touched.</summary>
    public bool? ShowUnreal { get; set; }

    public bool? ShowRetail { get; set; }

    public bool? ShowPs2 { get; set; }

    /// <summary>Settings of old launchers. They go with the next save: one of them was an access token.</summary>
    private static readonly string[] Retired = ["Owner", "Repo", "Token", "OriginalGamePath", "Language"];

    /// <summary>What a newer launcher wrote. It is kept, so that going back and forth loses nothing.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Other { get; set; }

    /// <summary>One switch for every product. Older launchers keep a value for each.</summary>
    public void SetChecks(bool on) => CheckOnStart = EditorCheckOnStart = UnrealCheckOnStart = OriginalCheckOnStart = on;

    /// <inheritdoc cref="SetChecks"/>
    public void SetPreviews(bool on) => IncludePrereleases = EditorIncludePrereleases = UnrealIncludePrereleases = on;

    /// <summary>An independent copy for editing preferences before Save is confirmed.</summary>
    public LauncherSettings Copy()
    {
        var copy = (LauncherSettings)MemberwiseClone();
        copy.Retail = Retail with { };
        return copy;
    }

    /// <summary>There is a file, and it could not be read. These are the standard settings, and a save keeps the file under another name.</summary>
    [JsonIgnore]
    internal bool Unread { get; private set; }

    /// <summary>It was read and makes no sense, so reading it again is of no use.</summary>
    [JsonIgnore]
    internal bool Damaged { get; private set; }

    /// <param name="wait">Give another program, such as a virus scanner, half a second to let go of the file.</param>
    public static LauncherSettings Load(string path, bool wait = true)
    {
        for (int attempt = wait ? 0 : 5; ; attempt++)
        {
            LauncherSettings settings = Read(path);
            if (settings is not { Unread: true, Damaged: false } || attempt >= 5)
            {
                return settings;
            }

            Thread.Sleep(100);
        }
    }

    private static LauncherSettings Read(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                LauncherSettings settings = JsonSerializer.Deserialize<LauncherSettings>(json, Json) ?? throw new JsonException("The file holds no settings.");
                using JsonDocument document = JsonDocument.Parse(json);
                // Older launchers had one startup switch. Keep that choice until each tab is edited independently.
                if (document.RootElement.ValueKind == JsonValueKind.Object && !document.RootElement.TryGetProperty(nameof(EditorCheckOnStart), out _))
                    settings.EditorCheckOnStart = settings.CheckOnStart;
                if (document.RootElement.ValueKind == JsonValueKind.Object && !document.RootElement.TryGetProperty(nameof(UnrealCheckOnStart), out _))
                    settings.UnrealCheckOnStart = settings.CheckOnStart;
                foreach (string name in Retired) settings.Other?.Remove(name);
                return settings;
            }
        }
        catch (JsonException)
        {
            return new LauncherSettings { Unread = true, Damaged = true };
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Gone since the look.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new LauncherSettings { Unread = true };
        }

        return new LauncherSettings();
    }

    public void Save(string path)
    {
        if (Unread && File.Exists(path))
        {
            // Nobody has seen what is in it, so it is not written over.
            string kept = $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            for (int n = 2; File.Exists(kept); n++) kept = $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}-{n}";
            File.Move(path, kept);
        }

        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(this, Json));
        Unread = Damaged = false;
    }
}
