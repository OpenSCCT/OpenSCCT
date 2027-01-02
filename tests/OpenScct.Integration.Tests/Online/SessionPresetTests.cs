using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>Session presets: the library's rules, the code to share them and the file (docs/MENUS.md, "Session presets").</summary>
public sealed class SessionPresetTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("svm-session-presets-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static SessionPreset Full(string title = "Friday night") => new(title, new LobbySetup
    {
        Map = "Double Agent Map", Mode = EGameMode.GM_DiskHunt, TimeLimit = 18, SpyLives = 6, MercLives = 2, RespawnSeconds = 3, Disks = 18, DisksToWin = 9, DisksMax = 30,
        MaxPlayers = 8, VoiceMode = EVoiceChatMode.VCM_Team, VoiceInLobby = false, AutoBalance = false, Revenge = true, GamesInARow = 2,
        Alternate = AlternateRules.Default with { On = true, SpyGadgetCount = 2, MercGadgetCount = 3 },
    }, new SessionPlan(false, new HostPlaylist(true, false, [new("AquaE", EGameMode.GM_Multi), new("Double Agent Map", EGameMode.GM_DiskHunt)])),
        BotLineup.Empty.With(new BotProfile(1, 1) { Name = "Slate", Skill = AiSkill.Hard }));

    /// <summary>A code around any text, as another program could make it.</summary>
    private static string Forge(string text, int version = 1)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        using var packed = new MemoryStream();
        packed.Write(SHA256.HashData(bytes)[..4]);
        using (var deflate = new DeflateStream(packed, CompressionLevel.SmallestSize, leaveOpen: true)) deflate.Write(bytes);
        return $"SCCTRECIPE{version}-{Convert.ToBase64String(packed.ToArray()).TrimEnd('=')}.";
    }

    [Fact]
    public void A_code_brings_back_all_of_a_preset()
    {
        SessionPreset[] presets = [Full(), .. SessionPresetLibrary.Examples.Presets];
        string code = SessionPresetCode.Encode(presets);
        SessionPresetCodeResult back = SessionPresetCode.Decode("Try this one:\n" + string.Join('\n', code.Chunk(60).Select(c => new string(c))) + "\nHave fun.");
        Assert.Null(back.Problem);
        Assert.Empty(back.Notes);
        Assert.Equal(presets, back.Presets);
        Assert.Equal(("Double Agent Map", 18, 18, "Slate"), (back.Presets[0].Setup.Map, back.Presets[0].Setup.TimeLimit, back.Presets[0].Setup.Disks,
            back.Presets[0].Bots.Customized.Single().Name));
    }

    [Fact]
    public void Damaged_and_foreign_codes_are_refused()
    {
        string code = SessionPresetCode.Encode([Full()]);
        Assert.Contains("missing", SessionPresetCode.Decode(code[..^5]).Problem, StringComparison.Ordinal);
        for (int at = 12; at < code.Length - 1; at += 7)
        {
            char[] changed = code.ToCharArray();
            changed[at] = changed[at] == 'A' ? 'B' : 'A';
            SessionPresetCodeResult result = SessionPresetCode.Decode(new string(changed));
            Assert.True(result.Problem is not null || result.Presets.Single() == Full(), "a damaged code gave another preset");
        }

        Assert.NotNull(SessionPresetCode.Decode(null).Problem);
        Assert.NotNull(SessionPresetCode.Decode("see friday.scctrecipe").Problem);
        Assert.NotNull(SessionPresetCode.Decode("SCCTBOT1-AAAA.").Problem);
        Assert.Contains("newer", SessionPresetCode.Decode(Forge("title a", 2)).Problem, StringComparison.Ordinal);
        Assert.NotNull(SessionPresetCode.Decode(new string('A', SessionPresetCode.MaxLength + 1)).Problem);
        Assert.NotNull(SessionPresetCode.Decode(Forge(new string('a', 2_000_000))).Problem);
        Assert.NotNull(SessionPresetCode.Decode(Forge(string.Join('\n', Enumerable.Repeat("title a\nsetup ?MapName=A", SessionPresetLibrary.MaxPresets + 1)))).Problem);
        Assert.NotNull(SessionPresetCode.Decode(Forge("title only a title")).Problem);
    }

    [Fact]
    public void Hostile_values_are_brought_into_range()
    {
        SessionPresetCodeResult back = SessionPresetCode.Decode(Forge(
            "title %0A%1B" + new string('x', 200) + "\n" +
            "setup ?MapName=..\\..\\secret?GameMode=200?LivesATT=99999?TimesRespawnsATT=-4?GamesInARow=400?MaxPlayers=9000?TimeLimit=99999999999999\n" +
            "plan 111;..%2F..%2Fetc:5;AquaE:5;AquaE:99;AquaE:x;:5;C%3A%5Cwin:5\n" +
            "bots nonsense|||"));
        Assert.Null(back.Problem);
        Assert.NotEmpty(back.Notes);
        SessionPreset preset = Assert.Single(back.Presets);
        Assert.True(preset.Title.Length <= SessionPreset.MaxTitleLength);
        Assert.DoesNotContain(preset.Title, char.IsControl);
        Assert.Equal((string.Empty, EGameMode.GM_Multi), (preset.Setup.Map, preset.Setup.Mode));
        Assert.InRange(preset.Setup.MaxPlayers, LobbySetup.MinMaxPlayers, LobbySetup.MaxMaxPlayers);
        Assert.Equal(preset.Setup.Clamped(), preset.Setup);
        Assert.Equal([new PlaylistEntry("AquaE", EGameMode.GM_Multi)], preset.Plan.Playlist.Entries);
        // What came out of it is stable.
        Assert.Equal(preset, SessionPreset.Parse(preset.ToText()));
    }

    [Fact]
    public void Newer_fields_are_skipped_with_a_note()
    {
        SessionPresetCodeResult back = SessionPresetCode.Decode(Forge(Full().ToText().Replace("\nplan", "?SvmFuture=3\nplan", StringComparison.Ordinal) + "\nweather rain"));
        Assert.Equal(Full(), Assert.Single(back.Presets));
        Assert.Contains("does not know", Assert.Single(back.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public void A_preset_holds_nothing_about_the_server_or_the_player()
    {
        string text = Full().ToText();
        foreach (string word in new[] { "password", "port", "server", "master", "token", "key", "account", "address" })
            Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_import_never_replaces_a_preset()
    {
        SessionPresetLibrary mine = SessionPresetLibrary.Empty.Add(Full(), out _);
        SessionPreset other = new("friday NIGHT", Full().Setup with { TimeLimit = 5 }, Full().Plan, Full().Bots);
        PresetImport result = mine.Import([Full(), other, Full("New")]);
        Assert.Equal((1, 1, 0), (result.Known, result.Renamed, result.NoRoom));
        Assert.Equal(["friday NIGHT 2", "New"], result.Added);
        Assert.Equal(Full(), result.Library.Presets[0]);

        SessionPresetLibrary full = SessionPresetLibrary.From(Enumerable.Range(0, SessionPresetLibrary.MaxPresets).Select(n => Full("P" + n)));
        Assert.True(full.IsFull);
        Assert.Equal((full, 1), (full.Import([Full("One more")]).Library, full.Import([Full("One more")]).NoRoom));
        Assert.Equal(full, full.Replace("P1", Full("P2")));
    }

    [Fact]
    public void The_file_keeps_the_presets_and_sets_a_damaged_one_aside()
    {
        var file = new SessionPresetFile(Path.Combine(_folder, "session-presets.json"));
        Assert.Null(file.Load(out string? problem));
        Assert.Null(problem);
        SessionPresetLibrary library = SessionPresetLibrary.Examples.Add(Full(), out _);
        file.Save(library);
        Assert.Equal(library, file.Load(out problem));
        Assert.Null(problem);
        File.WriteAllText(file.FilePath, "{ not json");
        Assert.Null(file.Load(out problem));
        Assert.Contains("unreadable", problem, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_saved_file_keeps_its_bytes()
    {
        var file = new SessionPresetFile(Path.Combine(_folder, "session-presets.json"));
        byte[] saved = Encoding.UTF8.GetBytes("""
            {
              "version": 1,
              "presets": [
                "title Standard\nsetup ?MapName=?MaxPlayers=24?TimeLimit=10?ScoreLimit=0?GameMode=5?LivesATT=4?TimesRespawnsATT=10?LivesDEF=3?BalanceTeams=False?Revenge=False?GamesInARow=1?TimesReinitFlag=0?TimeToExplode=0?GameWithRanking=False?LevelGap=0?SvmDisks=0?SvmDisksToWin=0?SvmDisksMax=0?SvmVoice=0?SvmVoiceLobby=1?SvmRandomMap=0?SvmBots=0?SvmBotsPerSide=1?SvmBotSkill=1?SvmBal=0?SvmPr=0?SvmSpyBots=0?SvmMercBots=0?SvmSidearms=0?SvmRifles=0?SvmResponsiveSmoke=0?SvmAlt=01EEFFF4FF43\nplan 101\nbots \nslots 0"
              ]
            }
            """.ReplaceLineEndings());
        File.WriteAllBytes(file.FilePath, saved);
        SessionPresetLibrary library = file.Load(out string? problem)!;
        Assert.Null(problem);
        file.Save(library);
        Assert.Equal(saved, File.ReadAllBytes(file.FilePath));
        Assert.Equal([file.FilePath], Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_plan_survives_its_text_and_its_lines()
    {
        var plan = new SessionPlan(true, new HostPlaylist(true, true, Enumerable.Range(0, HostPlaylist.MaxEntries).Select(n => new PlaylistEntry("Community Map " + n + " é", EGameMode.GM_Multi))));
        Assert.Equal(plan, SessionPlan.Parse(plan.ToText()));
        Assert.Null(SessionPlan.Parse("12"));
        Assert.Null(SessionPlan.Parse("1x1;AquaE:5"));
        Assert.All(plan.ToLines(HostPlaylist.MaxEntries), line => Assert.True(Encoding.UTF8.GetByteCount(line) < 512, line));
    }

    [Fact]
    public void The_playlist_steps_over_what_cannot_be_played()
    {
        var list = new HostPlaylist(true, true, "ABCD".Select(c => new PlaylistEntry(c.ToString(), EGameMode.GM_Multi)));
        var skipped = new System.Collections.Generic.List<PlaylistEntry>();
        Assert.Equal(3, list.Step(0, 1, e => e.Map is "A" or "D", skipped));
        Assert.Equal(["B", "C"], skipped.Select(e => e.Map));
        Assert.Equal(0, list.Step(3, 1));
        Assert.Equal(3, list.Step(0, -1));
        Assert.Equal(-1, list.Repeating(false).Step(3, 1));
        Assert.Equal(-1, list.Step(0, 1, _ => false));
        Assert.Equal(-1, HostPlaylist.Empty.Step(-1, 1));
        Assert.False(new HostPlaylist(true, true, []).On);
    }
}
