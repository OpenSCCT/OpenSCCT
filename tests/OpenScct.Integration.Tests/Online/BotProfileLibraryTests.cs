using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenScct.Game.AI;
using OpenScct.Net.Cosmetics;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>The saved bot profiles: the library's rules, the code to share them and the file (docs/MENUS.md, "Bot profiles").</summary>
public sealed class BotProfileLibraryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("svm-bot-profiles-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static SavedBotProfile Longest(int n) => new(new string('\u4e00', 28) + n, new BotProfile((byte)(n & 1), 7)
    {
        Name = new string('\u4e01', BotProfile.MaxNameLength), Skill = AiSkill.Expert, Style = AiStyle.Scout,
        Look = CosmeticLook.FromIds((CosmeticSide)(n & 1), CosmeticCatalog.SlotsOf((CosmeticSide)(n & 1))
            .Select(slot => CosmeticCatalog.For((CosmeticSide)(n & 1), slot).ToArray() is { Length: > 0 } items ? items[n % items.Length].Id : string.Empty)),
        Weapon = BotProfile.WeaponOptions.MaxBy(w => w.Length)!,
        GadgetText = string.Join('+', BotProfile.GadgetOptions((byte)(n & 1)).OrderByDescending(g => g.Length).Take(BotProfile.GadgetSlots)),
    });

    /// <summary>A code around any text, as another program could make it.</summary>
    private static string Forge(string text, int version = 1)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        using var packed = new MemoryStream();
        packed.Write(SHA256.HashData(bytes)[..4]);
        using (var deflate = new DeflateStream(packed, CompressionLevel.SmallestSize, leaveOpen: true)) deflate.Write(bytes);
        return $"SCCTBOT{version}-{Convert.ToBase64String(packed.ToArray()).TrimEnd('=')}.";
    }

    [Fact]
    public void The_examples_are_good_as_they_stand()
    {
        Assert.Equal(["Shadow", "Runner", "Trapper", "Breacher"], BotProfileLibrary.Examples.Profiles.Select(p => p.Title));
        Assert.All(BotProfileLibrary.Examples.Profiles, p =>
        {
            Assert.Equal(p.Bot, p.Bot.Checked());
            Assert.Equal(4, p.Bot.Gadgets.Count);
            Assert.NotNull(p.Bot.Look[CosmeticSlot.Body]);
            Assert.NotNull(p.Bot.Look[CosmeticSlot.Light]);
        });
    }

    [Fact]
    public void Titles_are_unique_and_a_profile_has_no_slot()
    {
        var bot = new BotProfile(1, 9) { Name = "Slate" };
        BotProfileLibrary library = BotProfileLibrary.Empty.Add(new("Guard", bot), out string first).Add(new("guard", bot with { Name = "" }), out string second);
        Assert.Equal(("Guard", "guard 2"), (first, second));
        Assert.Equal(1, library.Find("GUARD")!.Bot.Number);
        Assert.Equal(bot, library.Find("Guard")!.For(9));
        Assert.Equal("Guard", library.Matching(bot)?.Title);
        Assert.Null(library.Matching(bot with { Skill = AiSkill.Easy }));
        Assert.Null(library.Matching(new BotProfile(1, 2)));
        Assert.Same(library, library.Replace("Guard", new("guard 2", bot)));
        Assert.Equal("Slate", new SavedBotProfile("?", bot).Title);
        string longTitle = new('x', 40);
        BotProfileLibrary twice = BotProfileLibrary.From([new(longTitle, bot), new(longTitle, bot)]);
        Assert.Equal(SavedBotProfile.MaxTitleLength, twice.Profiles[1].Title.Length);
        Assert.EndsWith(" 2", twice.Profiles[1].Title, StringComparison.Ordinal);
    }

    [Fact]
    public void An_import_never_changes_the_players_profiles()
    {
        BotProfileLibrary full = BotProfileLibrary.From(Enumerable.Range(0, BotProfileLibrary.MaxProfiles - 1).Select(n => new SavedBotProfile("P" + n, new BotProfile(0, 1))));
        BotLibraryImport import = full.Import([full.Profiles[0], new("P1", new BotProfile(0, 1) { Name = "New" }), new("Late", new BotProfile(0, 1))]);
        Assert.Equal((1, 1, 1), (import.Known, import.Renamed, import.NoRoom));
        Assert.Equal(["P1 2"], import.Added);
        Assert.Equal(full.Profiles, import.Library.Profiles.SkipLast(1));
        Assert.True(import.Library.IsFull);
    }

    [Fact]
    public void Codes_carry_profiles_whole()
    {
        SavedBotProfile[] all = [.. BotProfileLibrary.Examples.Profiles, new("Ünï O'Neil", new BotProfile(1, 1) { Name = "Ünï_2" })];
        string code = BotProfileCode.Encode(all);
        Assert.Equal(all, BotProfileCode.Decode(code).Profiles);
        Assert.True(BotProfileCode.Encode(all.Take(1)).Length < 220, BotProfileCode.Encode(all.Take(1)));

        // As a chat may hand it over: words around it, broken lines.
        string quoted = "try my bots: " + code.Insert(30, "\r\n").Insert(60, " ") + " have fun. bots.scctbots";
        Assert.Equal(all, BotProfileCode.Decode(quoted).Profiles);
        Assert.Equal(6, BotProfileCode.Decode(code + " and " + BotProfileCode.Encode(all.Take(1))).Profiles.Count);

        SavedBotProfile[] most = Enumerable.Range(0, BotProfileLibrary.MaxProfiles).Select(Longest).ToArray();
        string longest = BotProfileCode.Encode(most);
        Assert.InRange(longest.Length, 1, BotProfileCode.MaxLength);
        Assert.Equal(most, BotProfileCode.Decode(longest).Profiles);
        Assert.Empty(BotProfileCode.Decode(longest).Notes);
    }

    [Fact]
    public void A_bad_code_is_refused_with_a_reason()
    {
        string code = BotProfileCode.Encode(BotProfileLibrary.Examples.Profiles);
        static string Why(string? text)
        {
            BotProfileCodeResult result = BotProfileCode.Decode(text);
            Assert.Empty(result.Profiles);
            return result.Problem!;
        }

        Assert.Contains("no bot profile code", Why(null), StringComparison.Ordinal);
        Assert.Contains("no bot profile code", Why("C:/Windows/system32/cmd.exe scctbots"), StringComparison.Ordinal);
        Assert.Contains("missing", Why(code[..^1]), StringComparison.Ordinal);
        Assert.Contains("newer version", Why(Forge("x", version: 2)), StringComparison.Ordinal);
        Assert.Contains("newer version", Why("SCCTBOT99999999999999999999-AAAA."), StringComparison.Ordinal);
        Assert.Contains("too long", Why(new string('a', BotProfileCode.MaxLength + 1)), StringComparison.Ordinal);
        Assert.Contains("no profiles", Why(Forge("nonsense")), StringComparison.Ordinal);
        Assert.Contains("more than", Why(Forge(new string('\n', BotProfileLibrary.MaxProfiles))), StringComparison.Ordinal);
        Assert.Contains("damaged", Why(Forge(new string('a', 8 * 1024 * 1024))), StringComparison.Ordinal); // Small as a code, large once inflated.
        foreach (string damaged in new[] { "SCCTBOT1-.", "SCCTBOT1-AAAA.", "SCCTBOT1-AAAAAAAAAAAA.", "SCCTBOT1-*?/../x." })
            Assert.Contains("damaged", Why(damaged), StringComparison.Ordinal);

        // Any single changed character is noticed, and nothing makes the reader throw.
        for (int i = "SCCTBOT1-".Length; i < code.Length - 2; i++)
            Assert.NotNull(Why(code[..i] + (code[i] == 'A' ? 'B' : 'A') + code[(i + 1)..]));
        var random = new Random(5);
        for (int n = 0; n < 500; n++)
        {
            byte[] junk = new byte[random.Next(200)];
            random.NextBytes(junk);
            Why("SCCTBOT1-" + Convert.ToBase64String(junk).TrimEnd('=') + ".");
        }
    }

    [Fact]
    public void What_a_version_does_not_know_falls_back_with_a_note()
    {
        const string gadget = "SBase.SGadFragGrenade";
        BotProfileCodeResult result = BotProfileCode.Decode(Forge(string.Join('\n',
            $"Tomorrow|1,1,9,8,ff00000000000000000000000000ffff,Svm.RailGun,{gadget}+Svm.Portal,Nova,a40z99,extra",
            "Plain|0,3,2,-,0,,,Vesper",
            "Broken|7,1,-,-,0,,,X",
            $"../../evil.exe|1,1,-,-,0,C:/evil.dll,{gadget},..")));
        Assert.Null(result.Problem);
        Assert.Equal(3, result.Profiles.Count);
        Assert.Equal(new BotProfile(1, 1) { Name = "Nova", GadgetText = gadget, Traits = AiTraits.None.With(AiTrait.Aim, 64) }, result.Profiles[0].Bot);
        Assert.Equal(new BotProfile(0, 1) { Name = "Vesper", Skill = AiSkill.Hard }, result.Profiles[1].Bot);
        Assert.Equal("....evil.exe", result.Profiles[2].Title);
        Assert.Equal(string.Empty, result.Profiles[2].Bot.Weapon);
        Assert.Equal("Tomorrow: this version does not know its skill, play style, cosmetics, weapon, gadgets, traits and newer settings. The usual ones are used.", result.Notes[0]);
        Assert.Equal(3, result.Notes.Count);
        Assert.DoesNotContain(result.Notes, n => n.Contains("RailGun", StringComparison.Ordinal) || n.Contains("dll", StringComparison.Ordinal));
        Assert.Equal("One profile could not be read.", result.Notes[^1]);
    }

    [Fact]
    public void The_file_keeps_the_library_and_a_damaged_one_is_set_aside()
    {
        string path = Path.Combine(_folder, "deep", "bot-profiles.json");
        var file = new BotProfileFile(path);
        Assert.Null(file.Load(out string? problem));
        Assert.Null(problem);
        file.Save(BotProfileLibrary.Examples);
        Assert.Equal(BotProfileLibrary.Examples, file.Load(out problem));
        Assert.Null(problem);
        file.Save(BotProfileLibrary.Empty);
        Assert.Equal(BotProfileLibrary.Empty, file.Load(out _)); // Deleting everything is a choice too: no examples come back.
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));

        foreach (string damaged in new[] { "{ \"version\": 1, \"profi", "[]", "null", "", "{\"version\":2,\"profiles\":[]}", "{\"version\":1}" })
        {
            File.WriteAllText(path, damaged);
            Assert.Null(file.Load(out problem));
            Assert.NotNull(problem);
            Assert.False(File.Exists(path));
            string copy = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
            Assert.Contains(Path.GetFileName(copy), problem, StringComparison.Ordinal);
            Assert.Equal(damaged, File.ReadAllText(copy));
            File.Delete(copy);
        }
    }

    [Fact]
    public void A_saved_file_keeps_its_bytes()
    {
        string path = Path.Combine(_folder, "bot-profiles.json");
        byte[] saved = Encoding.UTF8.GetBytes("""
            {
              "version": 1,
              "profiles": [
                {
                  "title": "A",
                  "bot": "1,1,-,1,221f,SBase.SWeaponDefense_Shotgun,SBase.SGadFragGrenade\u002BSBase.SGadGasMask\u002BSBase.SGadMultiMinesLauncher\u002BSBase.SGadMultiPresDetectorLauncher,"
                }
              ]
            }
            """.ReplaceLineEndings());
        File.WriteAllBytes(path, saved);
        var file = new BotProfileFile(path);
        BotProfileLibrary library = file.Load(out string? problem)!;
        Assert.Null(problem);
        file.Save(library);
        Assert.Equal(saved, File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_file_with_things_this_version_lacks_is_copied_once()
    {
        string path = Path.Combine(_folder, "bot-profiles.json");
        const string text = "{\"version\":1,\"profiles\":[{\"title\":\"A\",\"bot\":\"1,1,-,-,0,Svm.RailGun,,Nova\"},null,{\"title\":\"B\",\"bot\":\"what\"}]}";
        File.WriteAllText(path, text);
        var file = new BotProfileFile(path);
        BotProfileLibrary library = file.Load(out string? problem)!;
        Assert.Equal("A", Assert.Single(library.Profiles).Title);
        Assert.NotNull(problem);
        string copy = Assert.Single(Directory.GetFiles(_folder), f => f != path);
        Assert.Equal(text, File.ReadAllText(copy));
        Assert.Equal(library, file.Load(out problem));
        Assert.Null(problem);
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }
}
