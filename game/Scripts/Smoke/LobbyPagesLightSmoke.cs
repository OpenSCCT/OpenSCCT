using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Hud;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=lobby-pages-light</c>: Match rules and Loadout in the "In the light" look (docs/MENUS.md), which open over
/// the Lobby Room, from 800 x 600 to 4K. It checks what fits, that the arrow keys reach everything, the draft of the rules
/// with its questions, what a guest sees, and choosing, swapping, saving and leaving a loadout. With SVM_PLAY_SHOTS and a
/// window it saves every page.
/// </summary>
public sealed class LobbyPagesLightSmoke : SmokeTest
{
    public const string TestName = "lobby-pages-light";

    private const int SettleFrames = 10;

    private static readonly Vector2I[] Sizes =
    LightSizes.All;

    private static readonly string[] States = ["rules", "more", "guest", "spy", "merc", "weapons", "briefing", "map"];

    private readonly List<string> _problems = [];
    private LoadoutSettings _loadout = null!;
    private FixtureLobby _lobby = null!;
    private MapCatalog _maps = null!;
    private string _map = string.Empty, _other = string.Empty;
    private InGameMenu? _menu;
    private (Vector2I Size, string Map, bool Spy)[] _briefings = [];
    private int _state, _size, _frames, _stage, _applied;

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
                _loadout = SettingsStore.Current.Loadout;
                _maps = OnlineService.Get(tree).Catalog.Maps;
                _map = new[] { "AquaE", "Aquarius" }.FirstOrDefault(m => _maps.FindMap(m) is not null) ?? _maps.RotationMaps().First();
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                // Pictures come two a frame: a saved page waits for those in view.
                if (_frames < (DisplayServer.GetName() == "headless" ? SettleFrames : 24)) return SmokeResult.Running;
                CheckPage(tree, States[_state], Sizes[_size]);
                MenuPage.Shot(tree.Root, $"lobby-pages-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                // An open page follows the window from the largest size to the smallest.
                if (_frames == 1) Open(tree, "more", Sizes[^1]);
                if (_frames == SettleFrames) Resize(tree, Sizes[0]);
                if (_frames < SettleFrames * 2) return SmokeResult.Running;
                CheckPage(tree, "more", Sizes[0]);
                _state = _size = 0;
                return Go(3);
            case 3:
                return Items(tree);
            case 4:
                return Rules(tree);
            case 5:
                return Loadout(tree);
            case 6:
                return InRound(tree);
            case 7:
                return Briefings(tree);
            default:
                return MapInRound(tree);
        }
    }

    private SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        return SmokeResult.Running;
    }

    private SmokeResult Finish(string? failure = null)
    {
        SettingsStore.Current.Loadout = _loadout;
        if (failure is not null) _problems.Add(failure);
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} pages at {Sizes.Length} window sizes, a live resize, the rules' draft, a guest, both loadouts and the one in a round, {_briefings.Length} briefings, and the strategic map in a round")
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
        SettingsStore.Current.Loadout = new LoadoutSettings();
        bool guest = state == "guest", spy = state is not ("merc" or "weapons");
        LobbySetup setup = LobbySetup.ForMap(_map, EGameMode.GM_Multi, _maps.GetMapSettings(_map), 8) with { Bots = BotFill.Fill };
        if (state is "more" or "guest")
            setup = setup with { Mode = EGameMode.GM_DiskHunt, Bots = BotFill.Custom, SpyBots = 3, MercBots = 4, MaxPlayers = 12, Alternate = setup.Alternate with { On = true } };
        // One gun is off, as a host can have it.
        if (state == "weapons") setup = setup with { Alternate = (setup.Alternate with { On = true }).WithMercWeapon(2, false) };
        _lobby = new FixtureLobby
        {
            CanControl = !guest,
            Setup = setup,
            Settings = _maps.GetMapSettings(_map),
            Maps = [.. _maps.RotationMaps().Select(m => (m, MapTitles.Of(_maps, m)))],
        };
        _lobby.Load(new(1, "Kestrel", spy ? HudSide.Spy : HudSide.Merc, false, true, !guest, 0, ""), new(2, "Marlow", HudSide.Merc, true, false, guest, 24, ""));
        var page = (LobbyRoomScreen)FrontEnd.ShowLobby(tree, _lobby);
        switch (state)
        {
            case "rules" or "guest":
                Pressed(page, "MatchSettings");
                break;
            case "more":
                Pressed(page, "MatchSettings");
                Pressed(page.MatchSettingsPanel!, "MoreRules");
                break;
            case "briefing":
                Pressed(page, "Briefing");
                break;
            case "map":
                Pressed(page, "StrategicMap");
                break;
            case "none":
                break;
            default:
                // A new player: some equipment is still locked. Remote hacking makes the spies' rule line its longest.
                LobbySetup rules = setup with { Alternate = AlternateRules.Default with { On = true, RemoteHacking = true } };
                var gear = new GearMenu(GearMenuModel.ForLobby(spy ? 0 : 1, rules, new LoadoutSettings(), 1)) { OwnKeys = true, CanSwitchTeam = true };
                page.AddChild(gear);
                if (state == "weapons") Pressed(gear, "Weapon");
                break;
        }

        return page;
    }

    private void CheckPage(SceneTree tree, string state, Vector2I size)
    {
        string where = $"{size.X}x{size.Y} {state}: ";
        if (tree.CurrentScene is not LobbyRoomScreen room) return;
        bool rules = state is "rules" or "more" or "guest";
        bool sheet = state is "briefing" or "map";
        Control? page = rules ? room.MatchSettingsPanel : room.FindChild(state switch { "briefing" => "Briefing", "map" => "StrategicMap", _ => "GearMenu" }, false, false) as Control;
        if (page is not { Visible: true })
        {
            _problems.Add(where + "the page did not open");
            return;
        }

        Expect(Lit(room) == 1, where + $"{Lit(room)} items are lit");
        Control? focus = tree.Root.GuiGetFocusOwner();
        Expect(focus is not null && page.IsAncestorOf(focus), where + "the focus is not on the page but on " + focus?.Name);
        Rect2 area = page.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, page.Size);
        Expect(area.Position.Length() < 1f && (area.Size - size).Length() < 3f, where + "the page covers " + area);
        string[] names = state switch
        {
            "rules" => ["RulesHeading", "MapSearch", "Mode_0", "Places_0", "MaxPlayers", "TimeLimit", "MoreRules", "RulesSummary", "RulesDraft", "Apply", "DiscardSettings"],
            "more" => ["CloseMoreRules", "MapDefaults", "RulesColumn", "SpyBots", "MercBots", "ActiveDisks", "AlternateMode", "CustomizeBots", "SettingsRecordDemos", "Apply", "DiscardSettings"],
            "guest" => ["ReadRules", "ModeIs", "TimeLimitIs", "SpyLivesIs", "DisksToTakeIs", "ReadAlternate", "GuestRecordDemos", "RulesMapName", "DiscardSettings"],
            "briefing" => ["SheetHeading", "SideName", "SheetAbout", "Objective", "Plan", "PlanPicture", "Legend", "Close"],
            "map" => ["SheetHeading", "SheetAbout", "Plan", "PlanPicture", "Legend", "Close"],
            _ => ["LoadoutHeading", "SideName", "SwitchTeam", "Weapon", "Slot1", "Slot4", "Choose", "Option1", "ItemName", "ItemWords", "Reset", "OK", "Cancel"],
        };
        foreach (string name in names) Expect(Shown(page, name), where + "missing " + name);
        if (state == "guest") Expect(!Shown(page, "Apply") && !Shown(page, "Mode_0") && !Shown(page, "MapSearch"), where + "a guest is offered to change the rules");
        if (state == "spy") Expect(LabelText(page, "LoadoutRule").StartsWith(GearMenuModel.RemoteHackingRule, StringComparison.Ordinal), where + "remote hacking is not explained");
        if (state is "spy" or "merc" or "weapons") Expect(Shown(page, "Cloak") == (state == "spy"), where + "the cloak is on the wrong side");

        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Where(p => !InList(page, p)).Select(p => where + p));
        // Names may be cut: the tooltip says them in full.
        string[] cut = [.. page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming && l.Text.Length > 0).Select(l => "'" + l.Text)];
        _problems.AddRange(LayoutCheck.Problems(page, size.X).Where(p => !cut.Any(t => p.StartsWith(t, StringComparison.Ordinal)) && !InList(page, p)).Select(p => where + p));
        foreach (string part in sheet ? new[] { "SheetMain", "SheetHead", "SheetFooter" } : rules ? ["RulesMain", "RulesHead", "RulesFooter"] : ["LoadoutMain", "LoadoutHead", "Carried", "LoadoutFooter"])
        {
            var c = (Control)page.FindChild(part, true, false);
            Vector2 need = c.GetCombinedMinimumSize();
            Expect(need.X <= c.Size.X + 1f && need.Y <= c.Size.Y + 1f, where + $"{part} needs {need} and has {c.Size}");
        }

        if (sheet)
        {
            Vector2 plan = ((Control)page.FindChild("PlanPicture", true, false)).Size;
            Expect(Math.Min(plan.X, plan.Y) >= 280f, where + $"the plan is only {plan}");
            string about = LabelText(page, "SheetAbout");
            Expect(about.StartsWith(LabelText(room, "Heading"), StringComparison.Ordinal), where + $"the map is called {about}, not as in the lobby");
            if (size.X is 800 or 1600) CheckReach(tree, page, where);
            return;
        }

        string list = state switch { "rules" => "SettingsScroll", "more" => "RulesScroll", "guest" => "ReadScroll", _ => "ItemScroll" };
        Expect(((Control)page.FindChild(list, true, false)).Size.Y >= 110f, where + $"{list} has {((Control)page.FindChild(list, true, false)).Size.Y} in height");
        // A guest has nothing in the list to move to, so it may not need scrolling.
        if (state == "guest")
        {
            var scroll = (ScrollContainer)page.FindChild("ReadScroll", true, false);
            float need = scroll.GetChild<Control>(0).Size.Y;
            Expect(need <= scroll.Size.Y + 1f, where + $"the rules need {need} and have {scroll.Size.Y}");
        }

        if (size.X is 800 or 1600) CheckReach(tree, page, where);
    }

    /// <summary>What a scrolled list hides is not out of bounds.</summary>
    private static bool InList(Node page, string problem) => page.FindChildren("*", nameof(ScrollContainer), true, false).OfType<ScrollContainer>()
        .Any(s => s.FindChildren("*", nameof(Control), true, false).Any(c => problem.Contains(c.GetPath().ToString(), StringComparison.Ordinal)));

    /// <summary>Everything that takes the focus is reached by the arrow keys, and nothing behind the page is.</summary>
    private void CheckReach(SceneTree tree, Control page, string where)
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
        string[] behind = [.. seen.Where(c => !page.IsAncestorOf(c)).Select(c => c.Name.ToString())];
        Expect(behind.Length == 0, where + "the arrow keys reach behind the page: " + string.Join(", ", behind.Take(6)));
    }

    /// <summary>What each item does fits beside the list: the arrow keys do not scroll it.</summary>
    private SmokeResult Items(SceneTree tree)
    {
        Vector2I[] sizes = [new(800, 600), new(1280, 720), new(1600, 900)];
        string[] states = ["weapons", "merc", "spy"];
        if (_frames == 1) Open(tree, states[_state], sizes[_size]);
        if (_frames < SettleFrames) return SmokeResult.Running;
        Node page = tree.CurrentScene!.FindChild("GearMenu", false, false);
        LightGearCard[] tiles = [.. Tiles(page)];
        (int at, int wait) = Math.DivRem(_frames - SettleFrames, 4);
        if (wait == 0 && at < tiles.Length) tiles[at].GrabFocus();
        if (wait == 3)
        {
            var scroll = (ScrollContainer)page.FindChild("ItemScroll", true, false);
            float need = scroll.GetChild<Control>(0).Size.Y;
            Expect(need <= scroll.Size.Y + 1f, $"{sizes[_size]} {tiles[at].Title}: the text needs {need} and has {scroll.Size.Y}");
        }

        if (at < tiles.Length) return SmokeResult.Running;
        if (++_state < states.Length) return Go(3);
        _state = 0;
        return ++_size < sizes.Length ? Go(3) : Go(4);
    }

    private SmokeResult Rules(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "rules", new Vector2I(1600, 900));
        var room = (LobbyRoomScreen)tree.CurrentScene!;
        Control page = room.MatchSettingsPanel!;
        CreateSessionModel model = room.Parameters!;
        switch (_frames)
        {
            case SettleFrames:
                Expect(Focus(tree) == "Map_" + _map && room.ApplyButton!.Disabled && ButtonText(page, "DiscardSettings") == "Close", "the rules do not open on the session's map without changes");
                var walked = new List<string>();
                for (int i = 0; i < 8; i++)
                {
                    Press(tree, Key.Tab);
                    walked.Add(Focus(tree));
                }

                string walk = string.Join(',', walked);
                Expect(walk.StartsWith("Mode_0,Places_0,MaxPlayersLess,MoreRules,DiscardSettings,MapSearch,", StringComparison.Ordinal), "Tab walked " + walk);

                // Another map is only a draft until it is applied. A second press goes on to Apply.
                LightMapTile tile = room.RuleTiles.First(t => t.Map != _map);
                _other = tile.Map;
                tile.GrabFocus();
                Press(tree, Key.Enter);
                Expect(model.Setup.Map == _other && _lobby.Setup.Map == _map && !room.ApplyButton!.Disabled, "a chosen map is not a draft");
                Press(tree, Key.Enter);
                Expect(Focus(tree) == "Apply" && _lobby.Setup.Map == _map, "a second Enter did not go on to Apply changes");

                // Match Configuration, and one Escape for each page. The changes ask first.
                Pressed(page, "MoreRules");
                Expect(Shown(page, "RulesColumn") && Focus(tree) == "SpyLivesLess", "Match Configuration did not open");
                Press(tree, Key.Escape);
                Expect(Shown(page, "MapSearch") && page.Visible && Focus(tree) == "MoreRules", "Escape did not go back to the maps");
                Press(tree, Key.Escape);
                Expect(room.FindChild("DiscardMatchSettings", true, false) is ConfirmBox { NoButton: LightButton } && page.Visible, "leaving with changes did not ask");
                Expect(Lit(room) == 1 && Focus(tree) == "No", "the question is not the only thing lit: " + Focus(tree));
                Press(tree, Key.Escape);
                return SmokeResult.Running;
            case SettleFrames + 3:
                Expect(page.Visible && page.IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "Keep editing left the focus on " + Focus(tree));
                // The match changes under the draft: both are kept and the line says so.
                _lobby.Setup = _lobby.Setup with { TimeLimit = 7 };
                _lobby.Notify();
                Expect(model.Setup.Map == _other && LabelText(page, "RulesDraft").StartsWith("The match changed", StringComparison.Ordinal), "a change of the match is not told: " + LabelText(page, "RulesDraft"));
                // The own recording holds at once.
                Pressed(page, "MoreRules");
                Pressed(page, "SettingsRecordDemos");
                Expect(_lobby.RecordDemos && ((LightValueRow)page.FindChild("SettingsRecordDemos", true, false)).Value == "On", "the recording did not change at once");
                Pressed(page, "Alternate");
                Expect(Shown(page, "AlternateMode"), "alternate rules cannot be set");
                Pressed(page, "AlternateMode");
                Expect(room.GetChildren().Any(c => c is AlternateModePanel), "the alternate rules did not open");
                room.GetChildren().First(c => c is AlternateModePanel).QueueFree();
                return SmokeResult.Running;
            case SettleFrames + 6:
                Expect(page.IsAncestorOf(tree.Root.GuiGetFocusOwner()!) && Lit(room) == 1, "closing the alternate rules left the focus on " + Focus(tree));
                Pressed(page, "Apply");
                Expect(_lobby.Setup.Map == _other && !page.Visible, "Apply changes did not");
                return SmokeResult.Running;
            case SettleFrames + 9:
                Expect(Focus(tree) == "MatchSettings" && Lit(room) == 1, "applying left the focus on " + Focus(tree));
                Pressed(room, "MatchSettings");
                Pressed(page, "TimeLimitMore");
                // The host's rights go to somebody else while the page is open.
                _lobby.CanControl = false;
                _lobby.Notify();
                Expect(Shown(page, "ReadRules") && !Shown(page, "Apply") && model.Setup == _lobby.Setup, "a host who lost the rights still edits");
                return SmokeResult.Running;
            case SettleFrames + 12:
                Expect(page.IsAncestorOf(tree.Root.GuiGetFocusOwner()!) && Lit(room) == 1, "losing the rights left the focus on " + Focus(tree));
                Press(tree, Key.Escape);
                Expect(!page.Visible && room.FindChild("DiscardMatchSettings", true, false) is null, "a guest was asked about changes");
                return Go(5);
            default:
                return SmokeResult.Running;
        }
    }

    private SmokeResult Loadout(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "rules", new Vector2I(1600, 900)).MatchSettingsPanel!.Visible = false;
        var room = (LobbyRoomScreen)tree.CurrentScene!;
        var page = room.FindChild("GearMenu", false, false) as GearMenu;
        string[] saved = SettingsStore.Current.Loadout.GadgetsOf(spy: true);
        switch (_frames)
        {
            case SettleFrames - 3:
                room.MainButton!.GrabFocus();
                return SmokeResult.Running;
            case SettleFrames:
                Press(tree, Key.G);
                return SmokeResult.Running;
            case SettleFrames + 3:
                if (page is null) return Finish("G did not open the loadout");
                Expect(Card(page, "Slot1").Title == GearMenuModel.NameOf(saved[0]) && FocusCard(tree)?.Note == "In slot 1", "the page does not start on what Slot 1 holds: " + Focus(tree));
                // 3 goes to the third slot. What another slot holds changes places with it.
                Press(tree, Key.Key3);
                Expect(FocusCard(tree)?.Note == "In slot 3" && LabelText(page, "Choose") == "Choose a gadget for Slot 3", "3 did not choose Slot 3: " + LabelText(page, "Choose"));
                string first = Card(page, "Slot1").Title, third = Card(page, "Slot3").Title;
                LightGearCard held = Tiles(page).First(t => t.Note == "In slot 1");
                held.GrabFocus();
                Expect(LabelText(page, "ItemName") == held.Title && LabelText(page, "ItemWords").Length > 0, "the side does not tell about the lit item");
                Press(tree, Key.Enter);
                Expect(Card(page, "Slot3").Title == first && Card(page, "Slot1").Title == third, "the two slots did not change places");
                Expect(SettingsStore.Current.Loadout.GadgetsOf(spy: true).SequenceEqual(saved), "the draft was saved at once");
                Press(tree, Key.Enter);
                Expect(Focus(tree) == "OK", "a second Enter did not go on to Save loadout");
                Press(tree, Key.Escape);
                Expect(page.FindChild("LeaveLoadout", true, false) is ConfirmBox, "leaving with changes did not ask");
                Press(tree, Key.Escape);
                return SmokeResult.Running;
            case SettleFrames + 6:
                Expect(page is not null && Focus(tree) == "OK", "Keep editing left the focus on " + Focus(tree));
                Pressed(page!, "Reset");
                Pressed(page!, "OK");
                return SmokeResult.Running;
            case SettleFrames + 9:
                Expect(page is null && Focus(tree) == "Main", "saving left the focus on " + Focus(tree));
                Expect(saved.SequenceEqual(LoadoutSettings.DefaultSpy()), "Reset and Save did not save the usual loadout");
                Press(tree, Key.G);
                return SmokeResult.Running;
            case SettleFrames + 12:
                // The other side: the player moves there and the page follows.
                Pressed(page!, "SwitchTeam");
                return SmokeResult.Running;
            case SettleFrames + 15:
                Expect(_lobby.Members[0].Side == HudSide.Merc && LabelText(page!, "SideName") == "Mercenary" && !Shown(page!, "Cloak"), "Join the mercenaries did not");
                Expect(Lit(room) == 1 && page!.IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "changing sides left the focus on " + Focus(tree));
                Pressed(page!, "Weapon");
                LightGearCard other = Tiles(page!).First(t => t.Title != Card(page!, "Weapon").Title && t.Open);
                other.GrabFocus();
                Press(tree, Key.Enter);
                Expect(Card(page!, "Weapon").Title == other.Title && Shown(page!, "Fact"), "the weapon did not change");
                Pressed(page!, "OK");
                Expect(GearMenuModel.NameOf(SettingsStore.Current.Loadout.MercWeapon) == other.Title, "the weapon was not saved");
                return SmokeResult.Running;
            case SettleFrames + 18:
                // A new player cannot take what is locked but can read about it.
                var gear = new GearMenu(GearMenuModel.ForLobby(0, _lobby.Setup, new LoadoutSettings(), 1)) { OwnKeys = true };
                room.AddChild(gear);
                Expect(!Shown(gear, "SwitchTeam"), "a side that cannot be left offers the other");
                if (Tiles(gear).FirstOrDefault(t => !t.Open) is { } locked)
                {
                    string before = Card(gear, "Slot1").Title;
                    locked.GrabFocus();
                    Press(tree, Key.Enter);
                    Expect(Card(gear, "Slot1").Title == before && locked.Note.StartsWith("Level ", StringComparison.Ordinal) && Shown(gear, "ItemLock"), "a locked gadget was equipped or does not say why: " + locked.Note);
                }
                else _problems.Add("nothing is locked for a new player");
                gear.QueueFree();
                // The saved gun is off in this match: another is carried. The saved one cannot be taken.
                AlternateRules rules = (AlternateRules.Default with { On = true }).WithMercWeapon(0, false);
                var guns = new GearMenu(GearMenuModel.ForLobby(1, _lobby.Setup with { Alternate = rules }, new LoadoutSettings(), 1)) { OwnKeys = true };
                room.AddChild(guns);
                Pressed(guns, "Weapon");
                string carried = Card(guns, "Weapon").Title;
                LightGearCard off = Tiles(guns).First();
                off.GrabFocus();
                Press(tree, Key.Enter);
                Pressed(guns, "Option1");
                Expect(carried == Tiles(guns).ElementAt(1).Title && Card(guns, "Weapon").Title == carried && !off.Open && off.Note == "Off in this match" && Shown(guns, "ItemLock"), "a gun that is off was equipped or does not say why: " + off.Note);
                return Go(6);
            default:
                return SmokeResult.Running;
        }
    }

    /// <summary>The In-Game Menu opens the same page. Escape asks about changes there too.</summary>
    private SmokeResult InRound(SceneTree tree)
    {
        if (_frames == 1)
        {
            (tree.CurrentScene as Control)?.Hide();
            _menu = new InGameMenu { Now = () => 2, GearSource = () => GearMenuModel.ForLobby(1, _lobby.Setup, new LoadoutSettings(), 1) };
            _menu.GearApplied += _ => _applied++;
            tree.Root.AddChild(_menu);
            _menu.Model.OpenGear(new InGameMenuContext(true, InGameMenuNet.Lan, MatchBegun: true, Lives: 3), 2);
            _menu.Sync();
            return SmokeResult.Running;
        }

        InGameMenu menu = _menu!;
        Node? page = menu.FindChild("GearMenu", true, false);
        switch (_frames)
        {
            case SettleFrames:
                if (page is null) return Finish("the In-Game Menu did not open the loadout");
                Expect(Shown(page, "OK") && !Shown(page, "SwitchTeam") && Lit(page) == 1 && page.IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "the loadout in a round is not ready: " + Focus(tree));
                MenuPage.Shot(tree.Root, "lobby-pages-round-1600x900");
                Press(tree, Key.Key2);
                Tiles(page).First(t => t.Open && t.Note.Length == 0).GrabFocus();
                Press(tree, Key.Enter);
                Press(tree, Key.Escape);
                Expect(menu.Model.Page == InGameMenuPage.Gear && page.FindChild("LeaveLoadout", true, false) is ConfirmBox, "Escape in a round lost the changes");
                Press(tree, Key.Escape);
                return SmokeResult.Running;
            case SettleFrames + 4:
                Expect(menu.Model.Page == InGameMenuPage.Gear, "Keep editing closed the page in a round");
                Pressed(page!, "OK");
                Expect(_applied == 1 && !menu.Model.IsOpen, "Save loadout in a round did not");
                menu.QueueFree();
                return Go(7);
            default:
                return SmokeResult.Running;
        }
    }

    /// <summary>The words of every map, side and mode can be read at each layout, and the page closes back to the lobby.</summary>
    private SmokeResult Briefings(SceneTree tree)
    {
        Vector2I[] sizes = [new(800, 600), new(1280, 720), new(1600, 900)];
        if (_frames == 1)
        {
            _briefings = [.. from size in sizes from map in _maps.RotationMaps() from spy in new[] { true, false } select (size, map, spy)];
            Open(tree, "none", sizes[0]);
        }

        var room = (LobbyRoomScreen)tree.CurrentScene!;
        (int at, int wait) = Math.DivRem(_frames - 1, 5);
        if (at < _briefings.Length)
        {
            (Vector2I size, string map, bool spy) = _briefings[at];
            string where = $"{size.X}x{size.Y} briefing of {map}, {(spy ? "spy" : "merc")}: ";
            if (wait == 0)
            {
                if (tree.Root.Size != size) Resize(tree, size);
                USMapSettings? settings = _maps.GetMapSettings(map);
                BriefingPages pages = BriefingPages.For(settings, EGameMode.GM_Multi, spy);
                room.AddChild(new LightBriefing(pages, spy ? HudSide.Spy : HudSide.Merc, MapTitles.Of(_maps, map), null, MapImages.Briefing(_maps, map), []));
            }

            if (wait != 4) return SmokeResult.Running;
            var page = (LightBriefing)room.FindChild("Briefing", false, false);
            var scroll = (ScrollContainer)page.FindChild("WordsScroll", true, false);
            // The footer names the arrows only where they do something, and they reach the last line.
            if (size.X >= 1600) Expect(!page.Scrolls, where + "the words do not fit a large window");
            for (int i = 0; i < 40; i++) Press(tree, Key.Down);
            Expect(page.Scrolls == scroll.ScrollVertical > 0, where + "the arrow keys do not scroll the words");
            foreach (string part in new[] { "SheetMain", "Legend" })
            {
                var c = (Control)page.FindChild(part, true, false);
                Expect(!c.Visible || (c.GetCombinedMinimumSize().Y <= c.Size.Y + 1f && page.GetNode<Control>(page.GetPathTo(c)).GetGlobalRect().End.Y <= size.Y), where + part + " does not fit");
            }

            if (at < _briefings.Length - 1)
            {
                page.Name = "Read";
                page.QueueFree();
            }
            else Press(tree, Key.Escape);
            return SmokeResult.Running;
        }

        if (wait < 3) return SmokeResult.Running;
        Expect(room.FindChild("Briefing", false, false) is null && Lit(room) == 1 && Focus(tree) == "Main", "closing the briefing left the focus on " + Focus(tree));
        return Go(8);
    }

    /// <summary>The Strategic map with players on it: whose floor is told, and every floor is one key away.</summary>
    private SmokeResult MapInRound(SceneTree tree)
    {
        if (_frames == 1)
        {
            Resize(tree, new Vector2I(1600, 900));
            (tree.CurrentScene as Control)?.Hide();
            var camera = new StrategicMapCamera(new(0f, 0f, 1000f), new(0f, 0f, -1f), new(1f, 0f, 0f), new(0f, 1f, 0f), 90f);
            string? folder = OpenScctGame.Render.MapBuilder.FindMapFolder(_map);
            string? picture = StrategicMapData.Load(folder).Picture(0);
            var data = new StrategicMapData([new(-500f, "", picture), new(0f, "", picture), new(500f, "", null)], camera, "1. TECH ROOM||2: BUILDING A.", [new(1, 1, 0.3f, 0.3f)]);
            _menu = new InGameMenu
            {
                Now = () => 2,
                StrategicMapSource = () => new StrategicMapScreen(data)
                {
                    Spy = true, Live = () => new(new(new(100f, 100f, 100f), 8192), [new(new(-200f, 50f, 100f), 0), new(new(0f, 0f, -200f), 0), new(new(10f, 0f, -200f), 0)]),
                },
            };
            tree.Root.AddChild(_menu);
            _menu.Model.OpenStrategicMap(new InGameMenuContext(true, InGameMenuNet.Lan, MatchBegun: true, Lives: 3), 2);
            _menu.Sync();
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames) return SmokeResult.Running;
        if (_menu!.FindChild("StrategicMap", true, false) is not StrategicMapScreen page) return Finish("the In-Game Menu did not open the strategic map");
        if (_frames == SettleFrames)
        {
            string floors = string.Join(',', new[] { "Floor3", "Floor2", "Floor1" }.Select(f => ((LightValueRow)page.FindChild(f, true, false)).Value));
            Expect(floors == ",You are here,2 teammates", "the floors say " + floors);
            Expect(Focus(tree) == "Floor2" && page.Model.FloorIndex == 1 && Lit(page) == 1 && Shown(page, "Markers"), "the map does not open on the player's floor but on " + Focus(tree));
            Expect(LabelText(page, "PlaceName") == "Tech room" && LightLegend.Lines("4 :MONOLITH ROOM|2: BUILDING A.")[1] == ("2", "Building A"), "the places are named " + LabelText(page, "PlaceName"));
            MenuPage.Shot(tree.Root, "lobby-pages-round-map-1600x900");
            return SmokeResult.Running;
        }

        Press(tree, Key.Key3);
        Expect(page.Model.FloorIndex == 2 && Focus(tree) == "Floor3" && Shown(page, "NoPlan"), "3 did not show the third floor");
        Press(tree, Key.Down);
        Press(tree, Key.Down);
        Press(tree, Key.Enter);
        Expect(page.Model.FloorIndex == 0 && !Shown(page, "NoPlan"), "the lowest floor did not open from " + Focus(tree));
        Press(tree, Key.Tab);
        Expect(Focus(tree) == "Close", "Tab went to " + Focus(tree));
        Press(tree, Key.Enter);
        Expect(_menu.Model.Page != InGameMenuPage.StrategicMap || !_menu.Model.IsOpen, "Close left the strategic map open");
        _menu.QueueFree();
        return Finish();
    }

    private static LightGearCard Card(Node page, string name) => (LightGearCard)page.FindChild(name, true, false);

    private static IEnumerable<LightGearCard> Tiles(Node page) => page.FindChild("EquipmentGrid", true, false).GetChildren().OfType<LightGearCard>();

    private static LightGearCard? FocusCard(SceneTree tree) => tree.Root.GuiGetFocusOwner() as LightGearCard;

    private static string Focus(SceneTree tree) => tree.Root.GuiGetFocusOwner()?.Name.ToString() ?? "nothing";

    private static string LabelText(Node page, string name) => ((Label)page.FindChild(name, true, false)).Text;

    private static string ButtonText(Node page, string name) => ((Button)page.FindChild(name, true, false)).Text;

    private static bool Shown(Node page, string name) => page.FindChildren(name, nameof(Control), true, false).OfType<Control>().Any(c => c.IsVisibleInTree());

    private static void Pressed(Node page, string name) => ((Button)page.FindChild(name, true, false)).EmitSignal(BaseButton.SignalName.Pressed);

    private static int Lit(Node page) => page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>()
        .Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper) +
        page.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().Count(f => f.IsVisibleInTree() && f.HasFocus());

    private static void Press(SceneTree tree, Key key)
    {
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down };
            tree.Root.PushInput(e);
        }
    }

    private void Expect(bool holds, string problem)
    {
        if (!holds) _problems.Add(problem);
    }
}
