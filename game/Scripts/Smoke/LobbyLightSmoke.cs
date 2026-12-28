using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Hud;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=lobby-light</c>: the Lobby Room in the "In the light" look (docs/MENUS.md) as a guest, as the host with
/// bots, full with a missing map, with a player's actions and while watching, from 800 x 600 to 4K and back. It checks what
/// fits, that the arrow keys reach everything, Tab, the page's keys, the sides, the chat, moderation, the match rules and
/// where the focus goes. With SVM_PLAY_SHOTS and a window it saves every page. <c>create-light</c> opens it for a real session.
/// </summary>
public sealed class LobbyLightSmoke : SmokeTest
{
    public const string TestName = "lobby-light";

    private const int SettleFrames = 10;

    private static readonly Vector2I[] Sizes =
    LightSizes.All;

    private static readonly string[] States = ["guest", "host", "full", "player", "watching"];

    private readonly List<string> _problems = [];
    private FixtureLobby _lobby = null!;
    private MapCatalog _maps = null!;
    private string _map = string.Empty;
    private int _state, _size, _frames, _stage;
    private ulong _since;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SceneTree tree = context.Tree;
        _frames++;
        switch (_stage)
        {
            case 0:
                if (!AccountSettings.Isolated) return SmokeResult.Fail("this check needs isolated settings");
                _maps = OnlineService.Get(tree).Catalog.Maps;
                _map = new[] { "AquaE", "Aquarius" }.FirstOrDefault(m => _maps.FindMap(m) is not null) ?? _maps.RotationMaps().First();
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                if (_frames < SettleFrames) return SmokeResult.Running;
                if (tree.CurrentScene is not LobbyRoomScreen { MainButton: LightButton } page) return Finish("the light Lobby Room did not open");
                CheckPage(tree, page, States[_state], Sizes[_size]);
                MenuPage.Shot(tree.Root, $"lobby-light-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                // The open page follows the window from the largest size to the smallest.
                if (_frames == 1) Open(tree, "full", Sizes[^1]);
                if (_frames == SettleFrames) Resize(tree, Sizes[0]);
                if (_frames < SettleFrames * 2) return SmokeResult.Running;
                CheckPage(tree, (LobbyRoomScreen)tree.CurrentScene!, "full", Sizes[0]);
                return Go(3);
            case 3:
                return Guest(tree);
            default:
                return Host(tree);
        }
    }

    private SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        _since = Time.GetTicksMsec();
        return SmokeResult.Running;
    }

    private SmokeResult Finish(string? failure = null)
    {
        if (failure is not null) _problems.Add(failure);
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {Sizes.Length} window sizes, a live resize, keys, sides, chat, moderation and match rules")
            : SmokeResult.Fail(string.Join("; ", _problems.Take(14)));
    }

    private static void Resize(SceneTree tree, Vector2I size)
    {
        if (DisplayServer.GetName() != "headless")
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            DisplayServer.WindowSetSize(size);
        }

        tree.Root.Size = size;
    }

    private LobbyRoomScreen Open(SceneTree tree, string state, Vector2I size)
    {
        Resize(tree, size);
        int level = RankOf(17);
        bool host = state is "host" or "player";
        _lobby = new FixtureLobby
        {
            CanControl = host,
            Setup = LobbySetup.ForMap(_map, EGameMode.GM_Multi, _maps.GetMapSettings(_map), 8) with { Bots = BotFill.Fill },
            Settings = _maps.GetMapSettings(_map),
            Maps = [.. _maps.RotationMaps().Select(m => (m, MapTitles.Of(_maps, m)))],
            Talking = "Marlow",
            Messages =
            [
                new("Kestrel joined the mercenaries.", null, null, false),
                new("Evening. Best of two, then we swap.", "Marlow", HudSide.Spy, false),
                new("Watch the vents by the tank. [b]Not bold.[/b]", "Oxbow", HudSide.Merc, true),
            ],
        };
        switch (state)
        {
            case "guest":
                _lobby.Load(new(1, "Kestrel", HudSide.Merc, false, true, false, 0, "", Rank: level), new(2, "Marlow", HudSide.Spy, true, false, true, 24, "", IsVerified: true, Rank: RankOf(21)),
                    new(3, "Tern", HudSide.Spy, true, false, false, 38, "", Rank: RankOf(8)), new(4, "Oxbow", HudSide.Merc, false, false, false, 61, "", Rank: level));
                break;
            case "host":
                _lobby.Load(new(1, "Kestrel", HudSide.Spy, false, true, true, 0, "", Rank: level), new(3, "Quiet Otter", HudSide.Merc, true, false, false, 0, "", IsBot: true),
                    new(4, "Night Heron", HudSide.Merc, true, false, false, 0, "", IsBot: true), new(5, "Slow Lamp", HudSide.Spy, true, false, false, 0, "", IsBot: true));
                break;
            case "full":
                var all = new List<OnlineLobbyPlayer>();
                for (int id = 1; id <= 28; id++)
                    all.Add(new(id, id == 2 ? "A player with a deliberately long display name" : "Player " + id, id <= 12 ? HudSide.Spy : id <= 24 ? HudSide.Merc : null, id % 3 == 0,
                        id == 1, false, 42, id == 7 ? "missing map" : id == 1 ? "different map version" : "", Rank: RankOf(id), TeamVoiceOnly: id == 5));
                _lobby.Load([.. all]);
                _lobby.Dedicated = true;
                _lobby.Fetch = new("Your copy differs from the host's for Aquarius. Download the map (184 MB) to play.", false, true, 0.4, false);
                break;
            case "player":
                _lobby.Load(new(1, "Kestrel", HudSide.Spy, false, true, true, 0, ""), new(2, "A player with a deliberately long display name", HudSide.Merc, false, false, false, 61, "", Rank: level));
                break;
            default:
                _lobby.Load(new(1, "Kestrel", null, false, true, false, 0, ""), new(2, "Marlow", HudSide.Merc, true, false, true, 24, ""), new(6, "Pike", null, false, false, false, 12, ""));
                _lobby.Setup = _lobby.Setup with { Mode = EGameMode.GM_MercDeathMatch };
                break;
        }

        var page = (LobbyRoomScreen)FrontEnd.ShowLobby(tree, _lobby);
        if (state == "player") Pressed(page, "Player2");
        return page;

        static int RankOf(int level) => OpenScct.Net.Cosmetics.PlayerRank.FromXp(0, OpenScct.Net.Cosmetics.PlayerRank.XpToReach(level)).Pack();
    }

    private void CheckPage(SceneTree tree, LobbyRoomScreen page, string state, Vector2I size)
    {
        string where = $"{size.X}x{size.Y} {state}: ";
        Expect(Lit(page) == 1, where + $"{Lit(page)} items are lit");
        foreach (string name in new[] { "Heading", "Subtitle", "Briefing", "StrategicMap", "MatchSettings", "Spies", "Mercs", "JobTitle", "Objective", "PreparationStatus", "Leave", "Main", "Options", "Help" })
            Expect(Shown(page, name), where + "missing " + name);
        Expect(Shown(page, "RandomMap") == _lobby.CanControl, where + "Random map is wrong");
        Expect(Shown(page, "MatchConfiguration") == _lobby.CanControl, where + "Match Configuration is wrong");
        Expect(Shown(page, "Equipment") == (state != "watching"), where + "Change loadout is wrong");
        Expect(Shown(page, "ChatLine") == (state != "player") && Shown(page, "Kick") == (state == "player"), where + "the right side shows the wrong page");
        Expect(Shown(page, "StartMatch") == (state == "full") && Shown(page, "MapFetchButton") == (state == "full"), where + "Start match or the download is wrong");
        Expect(Shown(page, "JoinSpies") == (state == "guest"), where + "Join the spies is wrong");
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Where(p => !InList(page, p)).Select(p => where + p));
        // Names and kit may be cut: the row's tooltip says them in full.
        string[] cut = [.. page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming && l.Text.Length > 0).Select(l => "'" + l.Text)];
        _problems.AddRange(LayoutCheck.Problems(page, size.X).Where(p => !cut.Any(t => p.StartsWith(t, StringComparison.Ordinal)) && !InList(page, p)).Select(p => where + p));
        foreach (string part in new[] { "Main", "Footer", "Head", "Middle", "Bottom" })
        {
            Control c = page.FindChildren(part, nameof(Control), true, false).OfType<Control>().First(x => x is not Button);
            Vector2 need = c.GetCombinedMinimumSize();
            Expect(need.X <= c.Size.X + 1f && need.Y <= c.Size.Y + 1f, where + $"{part} needs {need} and has {c.Size}");
        }

        var room = (Control)page.FindChild("Sides", true, false);
        foreach (string side in new[] { "Spies", "Mercs" })
        {
            var column = (Control)page.FindChild(side, true, false);
            Expect(column.GetCombinedMinimumSize().Y <= room.Size.Y + 1f, where + $"{side} needs {column.GetCombinedMinimumSize().Y} and has {room.Size.Y}");
            var scroll = (Control)page.FindChild(side + "Scroll", true, false);
            var rows = scroll.FindChildren("*", nameof(Button), true, false).OfType<LightLobbyRow>().ToArray();
            // Two rows on each side are in view everywhere.
            if (rows.Length > 0) Expect(scroll.Size.Y >= Math.Min(2, rows.Length) * rows[0].Size.Y, where + $"{side} show {scroll.Size.Y} of their rows");
        }

        if (size.X is 800 or 1600) CheckReach(tree, page, where);
    }

    /// <summary>What a scrolled list hides is not out of bounds.</summary>
    private static bool InList(Node page, string problem) => page.FindChildren("*", nameof(ScrollContainer), true, false).OfType<LightScroll>()
        .Any(s => s.FindChildren("*", nameof(Control), true, false).Any(c => problem.Contains(c.GetPath().ToString(), StringComparison.Ordinal)));

    private void CheckReach(SceneTree tree, LobbyRoomScreen page, string where)
    {
        var seen = new HashSet<Control>();
        var open = new Queue<Control>();
        if (tree.Root.GuiGetFocusOwner() is { } start) open.Enqueue(start);
        while (open.TryDequeue(out Control? at))
        {
            if (!seen.Add(at)) continue;
            foreach (Side side in new[] { Side.Left, Side.Top, Side.Right, Side.Bottom })
                if (at.FindValidFocusNeighbor(side) is { } next && !seen.Contains(next)) open.Enqueue(next);
        }

        string[] missed = [.. page.FindChildren("*", nameof(Control), true, false).OfType<Control>()
            .Where(c => c.FocusMode == Control.FocusModeEnum.All && c.IsVisibleInTree() && c is Button or LineEdit && c.IsVisibleInTree() && !seen.Contains(c)).Select(c => c.Name.ToString())];
        Expect(missed.Length == 0, where + "the arrow keys do not reach " + string.Join(", ", missed.Take(6)));
    }

    private SmokeResult Guest(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "guest", new Vector2I(1600, 900));
        var page = tree.CurrentScene as LobbyRoomScreen;
        switch (_frames)
        {
            case SettleFrames:
                Expect(Focus(tree) == "Main" && page!.MainButton!.Text == "Ready", "the page does not start on Ready");
                Expect(Text(page!, "PreparationStatus") == "Waiting for you and Oxbow.", "the line reads " + Text(page!, "PreparationStatus"));
                var walked = new List<string>();
                for (int i = 0; i < 7; i++)
                {
                    Press(tree, Key.Tab);
                    walked.Add(Focus(tree));
                }

                Expect(string.Join(',', walked) == "Player2,Player1,SelectMap,ChatLine,Briefing,Options,Main", "Tab walked " + string.Join(',', walked));
                var marlow = (LightLobbyRow)page!.PlayerLine("Marlow")!;
                Expect(marlow.State == "Host" && marlow.Detail == "24 ms, signed in" && Shown(marlow, "Talking"), $"Marlow reads {marlow.Detail} {marlow.State}");
                Expect(((RichTextLabel)page.FindChild("Messages", true, false)).GetParsedText().Contains("[b]Not bold.[/b]", StringComparison.Ordinal), "a typed bracket changed the chat");

                // Ready, and back. The second press of a double press does not take it back.
                Press(tree, Key.Enter);
                Press(tree, Key.Enter);
                Expect(_lobby.Members[0].Ready && page.MainButton!.Text == "Cancel ready", "Ready did not hold through a double press");
                Expect(page.JoinMercButton!.Disabled && ((Button)page.FindChild("JoinSpies", true, false)).Disabled, "a ready player can still change sides");
                _lobby.SetReady(false);

                // The other side: the own button goes there with the player.
                var join = (Button)page.FindChild("JoinSpies", true, false);
                join.GrabFocus();
                Press(tree, Key.Enter);
                Expect(_lobby.Members[0].Side == HudSide.Spy && Shown(page, "JoinMercs") && !Shown(page, "JoinSpies"), "Join the spies did not");
                Expect(page.FindChild("Spies", true, false).IsAncestorOf(page.EquipmentButton!), "the loadout stayed on the old side");
                return SmokeResult.Running;
            case SettleFrames + 3:
                Expect(Focus(tree) == "Main", "changing sides left the focus on " + Focus(tree));
                // T types a message to the chosen channel. Letters are not keys then.
                Press(tree, Key.T);
                Expect(Focus(tree) == "ChatLine" && ((LineEdit)page!.FindChild("ChatLine", true, false)).Text.Length == 0, "T did not go to an empty message");
                Pressed(page!, "Channel_1");
                var line = (LineEdit)page!.FindChild("ChatLine", true, false);
                line.GrabFocus();
                line.Text = "Going left";
                line.EmitSignal(LineEdit.SignalName.TextSubmitted, line.Text);
                Expect(_lobby is { LastChat: "Going left", LastTeamChat: true } && line.Text.Length == 0, "the side's message was not sent");
                line.Text = "again";
                line.EmitSignal(LineEdit.SignalName.TextSubmitted, line.Text);
                Expect(_lobby.LastChat == "Going left" && line.Text == "again", "two messages in one second were not held back");
                Press(tree, Key.G);
                Expect(page.FindChild("GearMenu", false, false) is null, "G opened the loadout from a message");
                page.MainButton!.GrabFocus();
                Press(tree, Key.G);
                Expect(page.FindChild("GearMenu", false, false) is not null, "G did not open the loadout");
                return SmokeResult.Running;
            case SettleFrames + 6:
                Press(tree, Key.Escape);
                return SmokeResult.Running;
            case SettleFrames + 9:
                Expect(page!.FindChild("GearMenu", false, false) is null && Focus(tree) == "Main", "closing the loadout left the focus on " + Focus(tree));
                Expect(page.FindChild("LeaveLobbyConfirmation", true, false) is null, "one Escape closed the loadout and asked to leave");

                // Somebody whose actions are open leaves.
                Pressed(page, "Player4");
                Expect(Shown(page, "Volume") && !Shown(page, "Kick"), "a guest is offered to kick");
                Pressed(page, "VolumeMore");
                Expect(_lobby.VoiceVolume("Oxbow") == 1.5f, "the volume did not step");
                Pressed(page, "Mute");
                Expect(((LightValueRow)page.FindChild("Mute", true, false)).Value == "On", "Mute did not");
                _lobby.Load([.. _lobby.Members.Where(m => m.Id != 4)]);
                Expect(Shown(page, "ChatLine") && page.PlayerLine("Oxbow") is null, "the actions of a player who left stayed open");
                return SmokeResult.Running;
            case SettleFrames + 12:
                Expect(Lit(page!) == 1, "nothing is lit after a player left");
                Pressed(page!, "Spectate");
                Expect(_lobby.Members[0].Side is null && Text(page!, "WatchList") == "1 watching" && page!.MainButton!.Disabled, "Watch did not");
                Pressed(page!, "WatchList");
                Expect(Shown(page!, "Watchers") && page!.PlayerLine("Kestrel")!.IsVisibleInTree(), "the list of who watches is empty");
                Press(tree, Key.Escape);
                Expect(Shown(page!, "ChatLine") && page!.FindChild("LeaveLobbyConfirmation", true, false) is null, "Escape did not go back to the chat");
                Press(tree, Key.Escape);
                Expect(page!.FindChild("LeaveLobbyConfirmation", true, false) is ConfirmBox, "Escape did not ask to leave");
                ((ConfirmBox)page!.FindChild("LeaveLobbyConfirmation", true, false)).Answer(true);
                Expect(_lobby.Leaves == 1, "Leave did not");
                return Go(4);
            default:
                return SmokeResult.Running;
        }
    }

    private SmokeResult Host(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "player", new Vector2I(1600, 900));
        var page = (LobbyRoomScreen)tree.CurrentScene!;
        switch (_frames)
        {
            case SettleFrames:
                Pressed(page, "Kick");
                Expect(page.FindChild("KickConfirm", true, false) is ConfirmBox && _lobby.Kicks == 0, "Kick did not ask");
                _lobby.CanControl = false;
                _lobby.Notify();
                Expect(_lobby.Kicks == 0 && !Shown(page, "Kick"), "losing the host's rights left the question open");
                _lobby.CanControl = true;
                _lobby.Notify();
                return SmokeResult.Running;
            case SettleFrames + 3:
                Expect(page.FindChild("KickConfirm", true, false) is null, "the question stayed open");
                Pressed(page, "Kick");
                ((ConfirmBox)page.FindChild("KickConfirm", true, false)).Answer(true);
                Expect(_lobby.Kicks == 1, "Kick did not");
                return SmokeResult.Running;
            case SettleFrames + 6:
                Press(tree, Key.Escape);
                Expect(Focus(tree) == "Player2", "going back from a player left the focus on " + Focus(tree));
                Pressed(page, "MatchConfiguration");
                Expect(Shown(page, "RulesColumn") && Text(page, "RulesHeading") == "Match Configuration" && Focus(tree) == "SpyLivesLess", "Match Configuration did not open from the lobby");
                Press(tree, Key.Escape);
                Expect(page.MatchSettingsPanel is { Visible: false } && Focus(tree) == "MatchConfiguration", "Escape from Match Configuration left the focus on " + Focus(tree));
                Pressed(page, "MatchSettings");
                Expect(page.MatchSettingsPanel is { Visible: true } && page.MainButton!.FocusMode == Control.FocusModeEnum.None, "Match rules did not open over the page");
                // Somebody new joins while the rules are open: their row must not take the focus under them.
                _lobby.AddRemotePlayer();
                Expect(((Control)page.PlayerLine("New remote player")!).FocusMode == Control.FocusModeEnum.None, "a new row takes the focus under Match rules");
                page.Parameters!.SetNumber(SessionRow.TimeLimit, 15);
                page.ApplyButton!.EmitSignal(BaseButton.SignalName.Pressed);
                Expect(_lobby.Setup.TimeLimit == 15 && Text(page, "Subtitle").Contains("15 minutes", StringComparison.Ordinal), "the applied minutes read " + Text(page, "Subtitle"));
                return SmokeResult.Running;
            case SettleFrames + 9:
                // The large button just changed what it does and holds presses back for a moment.
                if (Time.GetTicksMsec() - _since < 1500)
                {
                    _frames--;
                    return SmokeResult.Running;
                }

                Expect(Focus(tree) == "MatchSettings" && Lit(page) == 1, "closing Match rules left the focus on " + Focus(tree));
                Expect(((Control)page.PlayerLine("New remote player")!).FocusMode == Control.FocusModeEnum.All, "the new row cannot be reached");
                page.MainButton!.GrabFocus();
                Press(tree, Key.Enter);
                Press(tree, Key.Enter);
                Expect(_lobby.Launching && page.MainButton.Text == "Cancel start" && page.EquipmentButton!.Disabled, "a double press on Start match cancelled it");
                _lobby.Countdown = 3;
                return SmokeResult.Running;
            case SettleFrames + 12:
                Expect(Text(page, "PreparationStatus") == "The match starts in 3 seconds.", "the countdown reads " + Text(page, "PreparationStatus"));
                return Finish();
            default:
                return SmokeResult.Running;
        }
    }

    private static string Focus(SceneTree tree) => tree.Root.GuiGetFocusOwner()?.Name.ToString() ?? "nothing";

    private static string Text(Node page, string name) => page.FindChild(name, true, false) switch { Label l => l.Text, Button b => b.Text, _ => string.Empty };

    private static bool Shown(Node page, string name) => page.FindChildren(name, nameof(Control), true, false).OfType<Control>().Any(c => c.IsVisibleInTree());

    private static void Pressed(Node page, string name) => ((Button)page.FindChild(name, true, false)).EmitSignal(BaseButton.SignalName.Pressed);

    private static int Lit(Node page) => page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>()
        .Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper) +
        page.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().Count(f => f.IsVisibleInTree() && f.HasFocus());

    private static void Press(SceneTree tree, Key key)
    {
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down, Unicode = down && key is >= Key.A and <= Key.Z ? (long)key + 32 : 0 };
            tree.Root.PushInput(e);
        }
    }

    private void Expect(bool holds, string problem)
    {
        if (!holds) _problems.Add(problem);
    }
}
