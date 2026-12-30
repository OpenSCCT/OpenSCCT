using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScctGame.Online;
using OpenScctGame.Play;

namespace OpenScctGame.Options;

/// <summary>What the last round counted on this PC gave, for the results page.</summary>
public sealed record OfflineAward(string RoundId, XpAward Award, IReadOnlyList<string> Achievements);

/// <summary>
/// The offline progress of this PC (<see cref="OfflineProgress"/>), kept in <c>user://offline-progress.json</c>. It is
/// apart from the settings, which follow the account, and from everything the game sends to a master. Smoke runs keep
/// it in memory only (<see cref="SettingsStore.Isolated"/>).
/// </summary>
public static class OfflineProgressStore
{
    public const string FilePath = "user://offline-progress.json";

    private static OfflineProgress? _current;
    private static (CosmeticLook Spy, CosmeticLook Merc)? _looks;

    /// <summary>The file could not be opened (another program holds it), so it must not be replaced in this run.</summary>
    private static bool _keepFile;

    public static event Action? Changed;

    public static OfflineProgress Current => _current ??= Load();

    /// <summary>Why the last read or write failed, or null.</summary>
    public static string? LastError { get; private set; }

    public static OfflineAward? LastCounted { get; private set; }

    private static OfflineProgressFile StoreFile => new(ProjectSettings.GlobalizePath(FilePath));

    /// <summary>The offline record as the stats, achievements and Armoury pages show an account.</summary>
    public static AccountInfo Account => Current.ToAccount(SettingsStore.Current.PlayerName);

    /// <summary>The look chosen for a side in offline sessions, whoever may see it. Read for every frame of the own pawn, so kept.</summary>
    public static CosmeticLook OwnLook(CosmeticSide side) =>
        (_looks ??= (Current.Look(CosmeticSide.Spy), Current.Look(CosmeticSide.Merc))) is var looks && side == CosmeticSide.Spy
            ? looks.Spy : looks.Merc;

    /// <summary>The look a side wears in offline sessions, or retail while the player hides his cosmetics from others.</summary>
    public static CosmeticLook SharedLook(CosmeticSide side) =>
        SettingsStore.Current.CosmeticsHideMine ? CosmeticLook.Default : OwnLook(side);

    /// <summary>
    /// True while the session being played or waited in has no master: its rounds count here and its players wear their
    /// offline looks. A server without a master says so when it opens every item (the <c>sidearms</c> line).
    /// </summary>
    public static bool InOfflineSession
    {
        get
        {
            Window? root = (Engine.GetMainLoop() as SceneTree)?.Root;
            return root?.GetNodeOrNull<OnlineService>(OnlineService.NodeName)?.Client is not { } client ||
                client.Lobby.SidearmsUnrestricted;
        }
    }

    private static OfflineProgress Load()
    {
        var fresh = new OfflineProgress();
        if (SettingsStore.Isolated)
        {
            fresh.HistoryImported = true;
            return fresh;
        }

        try
        {
            if (StoreFile.Load(out string? problem) is { } saved)
            {
                if (saved.RecountPacifist(() => ScoreboardHistory.Store.ReadAll()))
                {
                    StoreFile.Save(saved);
                }

                return saved;
            }

            Report(problem);
            // First start with a separate offline record: the archive holds the rounds played offline until now. The
            // archive and the settings are only read, so they stay as the original copy.
            int counted = fresh.ImportHistory(ScoreboardHistory.Store.ReadAll(), SettingsStore.Current.CosmeticsSpy,
                SettingsStore.Current.CosmeticsBalaclava is { } worn ? [.. SettingsStore.Current.CosmeticsMerc, worn] : SettingsStore.Current.CosmeticsMerc);
            StoreFile.Save(fresh);
            GD.Print($"SVM_PROGRESS offline progress created from {counted} earlier round(s).");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _keepFile = true;
            Report("Offline progress could not be read, so this run's rounds are not saved: " + e.Message);
        }

        return fresh;
    }

    private static void Report(string? problem)
    {
        LastError = problem;
        if (problem is not null)
        {
            GD.PushWarning(problem);
        }
    }

    /// <summary>Saves the record after a change.</summary>
    public static void Save()
    {
        _looks = null;
        if (!SettingsStore.Isolated && !_keepFile)
        {
            try
            {
                StoreFile.Save(Current);
                LastError = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Report("Could not save offline progress: " + e.Message);
            }
        }

        Changed?.Invoke();
    }

    /// <summary>Counts a round just played when it belongs to no account.</summary>
    public static void Count(ArchivedScoreboard entry)
    {
        var before = Current.Earned.Keys.ToHashSet(StringComparer.Ordinal);
        if (!Current.Count(entry) || Current.LastAward is not { } award)
        {
            return;
        }

        LastCounted = new OfflineAward(entry.Scoreboard.RoundId, award, Current.Earned.Keys.Where(id => !before.Contains(id)).ToArray());
        Save();
    }

    /// <summary>
    /// Clears the offline progress, stats, unlocks and looks, after a backup beside the file. False with
    /// <see cref="LastError"/> when the backup could not be written, in which case nothing changed.
    /// </summary>
    public static bool Reset()
    {
        if (SettingsStore.Isolated)
        {
            _current = new OfflineProgress { HistoryImported = true };
        }
        else
        {
            if (_keepFile)
            {
                return false;
            }

            try
            {
                _current = StoreFile.Reset(Current);
                LastError = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Report("Offline progress was not reset: " + e.Message);
                return false;
            }
        }

        LastCounted = null;
        _looks = null;
        Changed?.Invoke();
        return true;
    }
}
