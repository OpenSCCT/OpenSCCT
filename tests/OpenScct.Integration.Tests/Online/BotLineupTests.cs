using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>The host's customized bots: what the server accepts, who sees it, and that it lasts from map to map.</summary>
public sealed class BotLineupTests
{
    private const string Smoke = "SBase.SGadSmokeGrenade", Flash = "SBase.SGadFlashBang", Mines = "SBase.SGadMultiMinesLauncher",
        Mask = "SBase.SGadGasMask", Flare = "SBase.SGadFlareLauncher";

    private static readonly CosmeticLook SpySuit = CosmeticLook.Default.With(CosmeticSlot.Body, CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Body).First());

    private static readonly CosmeticLook MercSuit = CosmeticLook.Default.With(CosmeticSlot.Body, CosmeticCatalog.For(CosmeticSide.Merc, CosmeticSlot.Body).First());

    private static BotProfile Spy => new(0, 1)
    {
        Name = "Shadow", Skill = AiSkill.Expert, Style = AiStyle.Scout, Look = SpySuit, GadgetText = Smoke + "+" + Flash,
    };

    private static BotProfile Merc => new(1, 1)
    {
        Name = "Big Red", Style = AiStyle.Support, Look = MercSuit, Weapon = MercPrimarySelection.Shotgun, GadgetText = Mines + "+" + Mask,
    };

    [Fact]
    public void A_lineup_is_the_same_after_the_settings_file()
    {
        BotLineup lineup = BotLineup.Empty.With(Spy).With(Merc).With(new BotProfile(1, 24) { Name = "Ünï O'Neil_2" });
        Assert.Equal(lineup, BotLineup.FromText(lineup.ToText()));
        Assert.Equal(3, lineup.Customized.Count);
        Assert.Equal(Spy, lineup[0, 1]);
        Assert.True(lineup[0, 2].IsDefault);
        Assert.Equal(BotLineup.Empty.With(Merc).Customized, lineup.With(new BotProfile(0, 1)).With(new BotProfile(1, 24)).Customized);
        Assert.Equal([new BotProfile(0, 1)], BotLineup.Empty.With(Merc).ChangesFrom(BotLineup.Empty.With(Spy).With(Merc)));
        Assert.Equal(BotLineup.Empty, BotLineup.FromText(null));
        Assert.Equal(BotLineup.Empty, BotLineup.FromText("junk;1,2;9,9,9,9,9,9,9,9;0,25,-,-,0,,,Name"));
    }

    [Fact]
    public void Whatever_comes_in_is_made_safe()
    {
        Assert.Equal("Admin3Team1", BotProfile.CleanName(" Admin#3?Team=1\n"));
        Assert.Equal("a b", BotProfile.CleanName("  a \t\r\n b  "));
        Assert.Equal(BotProfile.MaxNameLength, BotProfile.CleanName(new string('x', 500)).Length);
        Assert.Equal(string.Empty, BotProfile.CleanName("?#=<>;,\u202e\0"));

        BotProfile bad = BotProfile.Parse($"0,1,77,200,{MercSuit.ToHex()},{MercPrimarySelection.Shotgun}," +
            $"{Smoke}+{Smoke}+{Mines}+SBase.SGadCloak+Svm.Nothing+{Flash},%3FName%3Dx%0A")!;
        Assert.Equal(new BotProfile(0, 1) { Name = "Namex", GadgetText = Smoke + "+" + Flash }, bad);

        // Traits: out of range, unknown and of the other side. Without any the text is what older versions know.
        BotProfile traits = BotProfile.Parse(bad.ToText() + ",affz10q20,later")!;
        Assert.Equal(bad with { Traits = AiTraits.None.With(AiTrait.Aim, 100) }, traits);
        Assert.Equal(8, bad.ToText().Split(',').Length);
        Assert.Equal(traits, BotProfile.Parse(traits.ToText()));

        // The longest line there can be fits the control message.
        BotProfile longest = new BotProfile(1, 24)
        {
            Name = new string('\u4e00', BotProfile.MaxNameLength), Skill = AiSkill.Expert, Style = AiStyle.Scout,
            Look = new CosmeticLook(-1, -1), Weapon = BotProfile.WeaponOptions.MaxBy(w => w.Length)!,
            GadgetText = string.Join('+', BotProfile.GadgetOptions(1).OrderByDescending(g => g.Length).Take(BotProfile.GadgetSlots)),
        };
        longest = longest with { Traits = Enum.GetValues<AiTrait>().Aggregate(AiTraits.None, (t, trait) => t.With(trait, 100)) };
        string line = SessionProtocol.Line("botcfg", longest.ToText());
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(line), 1, ControlMessage.MaxTextBytes);
        Assert.Equal(BotProfile.GadgetSlots, longest.Checked().Gadgets.Count);
    }

    private static OnlineServerSettings Hosted(OnlineBotFactory bots, LobbySetup? setup = null)
    {
        OnlineServerSettings s = OnlineRig.Settings(MapCatalog.TestBox, timeLimit: 1) with { Dedicated = false, HostKey = "k", MaxPlayers = 4, Bots = bots };
        return s with { Setup = setup ?? s.Setup with { Bots = BotFill.Fill } };
    }

    private static OnlineBotFactory LobbyOnly => (_, _, _) => throw new InvalidOperationException("This test stays in the lobby.");

    [Fact]
    public void Only_the_host_changes_bots_and_everyone_sees_them()
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 5, SimLinkProfile.A);
        using var rig = new OnlineRig(new OnlineServer(network.Bind("server"), Hosted(LobbyOnly), clock.NowMicroseconds), clock);
        OnlineClient Join(string name, int team, string? key = null) => rig.Add(new OnlineClient(
            JoinTarget.Custom("Bots", () => network.Bind(name), "server"), OnlineRig.ClientSettings(name, team) with { HostKey = key }, rig.Now));
        OnlineClient host = Join("Host", 0, "k");
        Assert.True(rig.RunUntil(() => host.State == OnlineClientState.Lobby && host.Lobby.Players.Count == 4, 10));
        OnlineClient guest = Join("Guest", 1);
        Assert.True(rig.RunUntil(() => guest.State == OnlineClientState.Lobby && guest.Lobby.Players.Count(p => p.IsBot) == 2, 10));
        Assert.Equal(BotLineup.Empty, guest.Lobby.BotLineup);

        host.SetBotLineup(BotLineup.Empty.With(Spy).With(Merc));
        Assert.True(rig.RunUntil(() => guest.Lobby.Players.Any(p => p.Name == "Shadow") && guest.Lobby.Players.Any(p => p.Name == "Big Red"), 5));
        Assert.Equal(rig.Server.BotLineup, guest.Lobby.BotLineup);
        Assert.True(guest.Lobby.Players.Where(p => p.IsBot).All(p => p.Flags.HasFlag(SessionPlayerFlags.Ready)));

        guest.SetBotLineup(BotLineup.Empty.With(Spy with { Name = "Mine" }));
        rig.RunUntil(() => false, 1);
        Assert.Equal("Shadow", rig.Server.BotLineup[0, 1].Name);

        // Changing the match keeps them, and a client that knows no bots cannot erase them with its setup line.
        host.SetSetup(LobbySetup.ForMap(MapCatalog.TestBox, EGameMode.GM_DeathMatch, null, 4) with { Bots = BotFill.Fill });
        Assert.True(rig.RunUntil(() => guest.Lobby.Setup.Mode == EGameMode.GM_DeathMatch, 5));
        Assert.Contains(guest.Lobby.Players, p => p.Name == "Shadow");
        Assert.Equal(BotLineup.Empty.With(Spy).With(Merc), rig.Server.BotLineup);

        // Two bots, and a bot and a person, never share a name. The person keeps his.
        host.SetBotLineup(rig.Server.BotLineup.With(Spy with { Name = "Guest" }).With(Merc with { Name = "guest" }));
        Assert.True(rig.RunUntil(() => host.Lobby.Players.Any(p => p.IsBot && p.Name == "Guest(2)"), 5));
        Assert.Equal(4, host.Lobby.Players.Select(p => p.Name.ToUpperInvariant()).Distinct().Count());
        Assert.Contains(host.Lobby.Players, p => !p.IsBot && p.Name == "Guest");

        host.SetBotLineup(BotLineup.Empty);
        Assert.True(rig.RunUntil(() => guest.Lobby.BotLineup!.Equals(BotLineup.Empty) && guest.Lobby.Players.Any(p => p.Name == "SpyBot1"), 5));
    }

    [Fact]
    public void A_person_takes_his_name_back_from_a_bot_in_the_lobby()
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 5, SimLinkProfile.A);
        OnlineServerSettings settings = Hosted(LobbyOnly) with { BotLineup = BotLineup.Empty.With(Spy with { Name = "Ryan" }) };
        using var rig = new OnlineRig(new OnlineServer(network.Bind("server"), settings, clock.NowMicroseconds), clock);
        OnlineClient Join(string name, int team) => rig.Add(new OnlineClient(JoinTarget.Custom("Bots", () => network.Bind(name), "server"),
            OnlineRig.ClientSettings(name, team), rig.Now));
        OnlineClient first = Join("First", 1);
        Assert.True(rig.RunUntil(() => first.State == OnlineClientState.Lobby && first.Lobby.Players.Any(p => p.IsBot && p.Name == "Ryan"), 10));
        OnlineClient ryan = Join("Ryan", 1);
        Assert.True(rig.RunUntil(() => ryan.State == OnlineClientState.Lobby && first.Lobby.Players.Any(p => p.IsBot && p.Name == "Ryan(2)"), 10));
        Assert.Equal("Ryan", ryan.Lobby.Local!.Name);
    }

    [Fact]
    public void Bots_play_as_the_host_made_them_through_a_revenge_pair()
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "The TestBox fixture is not in this checkout.");
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 5, SimLinkProfile.A);
        OnlineServerSettings settings = Hosted(OnlineServerBots.Factory(new AiNavCache(string.Empty)));
        settings = settings with
        {
            Setup = settings.Setup with { Revenge = true, BotSkill = AiSkill.Easy, Bots = BotFill.Custom, SpyBots = 1, MercBots = 1 },
            BotLineup = BotLineup.Empty.With(Spy with { Traits = AiTraits.None.With(AiTrait.Stealth, 10) }).With(Merc),
        };
        using var rig = new OnlineRig(new OnlineServer(network.Bind("server"), settings, clock.NowMicroseconds), clock);
        OnlineClient client = rig.Add(new OnlineClient(JoinTarget.Custom("Bots", () => network.Bind("client"), "server"),
            OnlineRig.ClientSettings("Host", 0) with { HostKey = "k" }, rig.Now));
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Lobby && client.Lobby.Local?.Map == MapState.Ok && client.Lobby.Players.Count == 3, 10));
        client.Launch();
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Match && Seen(client, "Shadow") is { } s && s.SvmLook != 0 && Bot(rig, "Big Red").Pawn is SBasePawn { MyWeapon: not null }, 40));

        SPlayerController shadow = Bot(rig, "Shadow"), red = Bot(rig, "Big Red");
        Assert.Equal([Smoke, Flash], GadgetsOf(shadow));
        Assert.Equal([Mask, Mines], GadgetsOf(red));
        Assert.Equal(MercPrimarySelection.Shotgun, ((SBasePawn)red.Pawn!).MyWeapon!.GetUcClass().Path, ignoreCase: true);
        Assert.Equal(SpySuit.Packed, Seen(client, "Shadow")!.SvmLook);
        Assert.Equal(MercSuit.Packed, Seen(client, "Big Red")!.SvmLook);
        // The bots' AI is the game's own business: only this check looks inside.
        var ai = (IEnumerable<AiController>)typeof(AiWorld).GetProperty("Bots", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(AiWorld.Of(rig.Server.Host.World.Level))!;
        AiController scout = ai.Single(b => ReferenceEquals(b.Controller, shadow)), support = ai.Single(b => ReferenceEquals(b.Controller, red));
        Assert.Equal((AiSkill.Expert, AiStyle.Scout), (scout.Difficulty.Skill, scout.Personality.Style));
        Assert.Equal((10, AiTraits.None), (scout.Traits[AiTrait.Stealth], support.Traits));
        Assert.True(scout.Difficulty.Stealth < AiDifficulty.For(AiSkill.Easy).Stealth);
        Assert.Equal((AiSkill.Easy, AiStyle.Support), (support.Difficulty.Skill, support.Personality.Style));

        // The second game swaps the sides. Each keeps its name and takes the kit and look made for the side it plays.
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Results, 120));
        client.Launch();
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Match && Bots(rig).Any(b => b.PlayerReplicationInfo!.PlayerName == "Shadow" &&
            b.Pawn is SPAWNDEFENSE { MyWeapon: not null }), 60));
        shadow = Bot(rig, "Shadow");
        Assert.Equal([Mask, Mines], GadgetsOf(shadow));
        Assert.Equal(MercSuit.Packed, shadow.PlayerReplicationInfo!.SvmLook);
        Assert.Equal(BotLineup.Empty.With(Spy with { Traits = AiTraits.None.With(AiTrait.Stealth, 10) }).With(Merc), rig.Server.BotLineup);
    }

    [Fact]
    public void The_rounds_rules_beat_the_hosts_kit()
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "The TestBox fixture is not in this checkout.");
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 5, SimLinkProfile.A);
        OnlineServerSettings settings = Hosted(OnlineServerBots.Factory(new AiNavCache(string.Empty)));
        // One merc gadget, no mines, and a saved gun that left the game.
        AlternateRules rules = AlternateRules.Default with { On = true, MercGadgetCount = 1 };
        int mines = new STeamDefenseur().ClassInventory.FindIndex(c => c.Path == Mines);
        settings = settings with
        {
            Setup = settings.Setup with { Bots = BotFill.Custom, MercBots = 1, Alternate = rules.WithGadget(1, mines, false) },
            BotLineup = BotLineup.Empty.With(Merc with { Weapon = "Svm.AK47", GadgetText = Mines + "+" + Flare }),
        };
        using var rig = new OnlineRig(new OnlineServer(network.Bind("server"), settings, clock.NowMicroseconds), clock);
        OnlineClient client = rig.Add(new OnlineClient(JoinTarget.Custom("Bots", () => network.Bind("client"), "server"),
            OnlineRig.ClientSettings("Host", 0) with { HostKey = "k" }, rig.Now));
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Lobby && client.Lobby.Local?.Map == MapState.Ok && client.Lobby.Players.Count == 2, 10));
        client.Launch();
        Assert.True(rig.RunUntil(() => client.State == OnlineClientState.Match && Bots(rig).Any(b => b.Pawn is SBasePawn { MyWeapon: not null }), 40));
        SPlayerController red = Bot(rig, "Big Red");
        string carried = Assert.Single(GadgetsOf(red));
        Assert.NotEqual(Mines, carried);
        Assert.Equal(MercPrimarySelection.Rifle, ((SBasePawn)red.Pawn!).MyWeapon!.GetUcClass().Path);
    }

    private static List<SPlayerController> Bots(OnlineRig rig)
    {
        var bots = new List<SPlayerController>();
        foreach (SPlayerController c in rig.Server.Host.World.Level.AllActors<SPlayerController>())
        {
            if (c.Player is AiViewport && !c.bDeleteMe) bots.Add(c);
        }

        return bots;
    }

    private static SPlayerController Bot(OnlineRig rig, string name) => Bots(rig).Single(c => c.PlayerReplicationInfo?.PlayerName == name);

    private static PlayerReplicationInfo? Seen(OnlineClient client, string name)
    {
        if (client.Session?.World.Level is not { } level) return null;
        foreach (PlayerReplicationInfo p in level.AllActors<PlayerReplicationInfo>())
        {
            if (p.PlayerName == name) return p;
        }

        return null;
    }

    private static string[] GadgetsOf(SPlayerController bot)
    {
        var held = new List<string>();
        for (SGadget? g = ((SBasePawn)bot.Pawn!).MyGadget; g is not null; g = g.MyGadget)
        {
            string path = g.GetUcClass().Path;
            if (BotProfile.GadgetOptions(0).Concat(BotProfile.GadgetOptions(1)).Contains(path, StringComparer.OrdinalIgnoreCase)) held.Add(path);
        }

        return held.OrderBy(p => bot.Pawn is SPAWNDEFENSE ? p : p == Smoke ? "0" : p, StringComparer.Ordinal).ToArray();
    }
}
