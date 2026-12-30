using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Maps;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Hud;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// The "In the light" windows over Create a session, the Lobby Room and the main menu, and the offline lobby, from 800×600
/// to 5120×1440: the random map, the alternate rules, Customize bots and Bot profiles with their choices, questions and
/// empty states. Then the keys and the mouse: what each window does, that the page behind takes nothing, and that the focus
/// comes back.
/// </summary>
public sealed partial class PopupsLightSmoke : SmokeTest
{
    public const string TestName = "popups-light";

    /// <summary>The bot windows. On their own, because all of it takes longer than a check may.</summary>
    public const string BotsTestName = "popups-light-bots";

    /// <summary>All of the windows in use.</summary>
    public const string UseTestName = "popups-light-use";

    private const int SettleFrames = 10;

    private static readonly Vector2I[] Sizes = LightSizes.All;

    /// <summary>The sizes to look at. A picture of each would take longer than the check.</summary>
    private static readonly Vector2I[] s_pictured =
        [new(800, 600), new(1280, 720), new(1280, 1024), new(1920, 1080), new(2560, 1080), new(3440, 1440), new(5120, 1440)];

    private static readonly string[] s_windows = ["random", "drawn", "alternate", "alternate-read", "offline", "ready", "navigation"];
    private static readonly string[] s_bots = ["lineup", "traits", "traits-merc", "gadgets", "weapon", "look", "question", "library", "empty", "import", "share", "name"];

    private readonly List<string> _problems = [];
    private readonly List<Action> _steps = [];
    private string _hostBots = string.Empty, _clipboard = string.Empty;
    private BotProfileLibrary _library = BotProfileLibrary.Empty;
    private Action<string>? _copy;
    private Func<string>? _paste;
    private FixtureLobby _lobby = null!;
    private LocalLobby? _offline;
    private MapCatalog _maps = null!;
    private string _map = string.Empty;
    private int _state, _size, _frames, _stage, _step;

    private readonly string _name;

    public PopupsLightSmoke(string name = TestName) => _name = name;

    public override string Name => _name;

    private string[] States => _name switch { BotsTestName => s_bots, PresetsTestName => s_presets, _ => s_windows };

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SceneTree tree = context.Tree;
        _frames++;
        switch (_stage)
        {
            case 0:
                if (!AccountSettings.Isolated || !SettingsStore.Isolated) return SmokeResult.Fail("this check needs isolated settings");
                _hostBots = OnlineSettings.Current.HostBots;
                _library = BotProfileStore.Current;
                _hostPlan = OnlineSettings.Current.HostPlan;
                _presets = SessionPresetStore.Current;
                (_copy, _paste) = (BotShareDialog.Copy, BotShareDialog.Paste);
                BotShareDialog.Copy = text => _clipboard = text;
                BotShareDialog.Paste = () => _clipboard;
                _maps = OnlineService.Get(tree).Catalog.Maps;
                _map = new[] { "AquaE", "Aquarius" }.FirstOrDefault(m => _maps.FindMap(m) is not null) ?? _maps.RotationMaps().First();
                return Go(_name == UseTestName ? 3 : 1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                if (_frames == 4) Enter(tree, States[_state]);
                if (_frames < SettleFrames + 2) return SmokeResult.Running;
                // The room's own page may cut a long line: lobby-pages-light checks it.
                if (States[_state] is not ("rules-lobby" or "rules-guest")) CheckPage(tree, States[_state], $"{Sizes[_size].X}x{Sizes[_size].Y} {States[_state]}: ", Sizes[_size]);
                if (s_pictured.Contains(Sizes[_size])) MenuPage.Shot(tree.Root, $"popups-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                // Open windows follow the window to a narrow one and back.
                return LiveResize(tree);
            default:
                if (_frames < 4) return SmokeResult.Running;
                _frames = 0;
                if (_steps.Count == 0 && _name == PresetsTestName) PlanPresets(tree);
                else if (_steps.Count == 0) Plan(tree);
                try
                {
                    _steps[_step]();
                }
                catch (InvalidOperationException e)
                {
                    _problems.Add($"step {_step} in {tree.CurrentScene?.Name}: {e.Message}");
                    return Finish();
                }

                return ++_step < _steps.Count ? SmokeResult.Running : Finish();
        }
    }

    private SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        return SmokeResult.Running;
    }

    private SmokeResult Finish()
    {
        (BotShareDialog.Copy, BotShareDialog.Paste) = (_copy!, _paste!);
        BotProfileStore.Save(_library);
        SessionPresetStore.Save(_presets);
        HostScreen.ForgetDraft();
        OnlineSettings.Current.HostPlan = _hostPlan;
        OnlineSettings.Current.HostBots = _hostBots;
        OnlineSettings.Current.Save();
        return _problems.Count == 0
            ? SmokeResult.Pass(_name == UseTestName ? $"{_steps.Count} steps with keys and mouse" : $"{States.Length} pages at {Sizes.Length} window sizes and a live resize" + (_steps.Count > 0 ? $", {_steps.Count} steps with keys" : ""))
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(24)));
    }

    private SmokeResult LiveResize(SceneTree tree)
    {
        string[] states = _name switch
        {
            BotsTestName => ["gadgets", "library"], PresetsTestName => ["presets", "playlist"], _ => ["alternate", "drawn", "offline"],
        };
        Vector2I wide = new(3440, 1440), narrow = new(1280, 1024);
        string state = states[_state];
        if (_frames == 1) Open(tree, state, wide);
        if (_frames == 4) Enter(tree, state);
        if (_frames == 16) Resize(tree, narrow);
        if (_frames == 28)
        {
            CheckPage(tree, state, $"made smaller, {state}: ", narrow);
            Resize(tree, wide);
        }

        if (_frames < 40) return SmokeResult.Running;
        CheckPage(tree, state, $"made larger again, {state}: ", wide);
        if (++_state < states.Length) return Go(2);
        return _name == PresetsTestName ? Go(3) : Finish();
    }

    // ---- opening ----------------------------------------------------------------------------------------------------

    private static readonly SavedBotProfile[] s_profiles =
    [
        new("Quiet one", new BotProfile(0, 1) { Name = "Quill", Style = OpenScct.Game.AI.AiStyle.Patient, Skill = OpenScct.Game.AI.AiSkill.Expert }),
        new("Runner", new BotProfile(0, 1) { Name = "Wren" }),
        new("A profile with a name of 32 cha", new BotProfile(1, 1) { Name = "Harrowgate the Third" }),
        new("Watchman", new BotProfile(1, 1) { Name = "Slate", Style = OpenScct.Game.AI.AiStyle.Support }),
    ];

    private void Open(SceneTree tree, string state, Vector2I size)
    {
        Resize(tree, size);
        MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
        _clipboard = string.Empty;
        if (_name == PresetsTestName)
        {
            OpenPresets(tree, state);
            return;
        }

        BotProfileStore.Save(state == "empty" ? BotProfileLibrary.Empty : BotProfileLibrary.From(s_profiles));
        OnlineSettings.Current.HostBots = BotLineup.Empty.With(new BotProfile(1, 1) { Name = "Harrowgate the Third" }).With(new BotProfile(0, 1) { Name = "Quill" }).ToText();
        switch (state)
        {
            case "random" or "drawn" or "alternate-read":
                OpenRoom(tree, guest: state == "alternate-read");
                break;
            case "library" or "empty" or "import" or "share":
                FrontEnd.ShowMainMenu(tree);
                break;
            case "offline" or "ready" or "navigation":
                _offline = new LocalLobby(new PlayRequest { Map = _map, PlayerName = "Kestrel", Bots = 3 });
                FrontEnd.ShowLobby(tree, _offline);
                break;
            default:
                HostScreen host = FrontEnd.ShowHost(tree);
                host.Model!.Load(host.Model.Setup with
                {
                    Bots = BotFill.Custom, SpyBots = 3, MercBots = 4, MaxPlayers = 12, Alternate = host.Model.Setup.Alternate with { On = true },
                });
                break;
        }
    }

    private void OpenRoom(SceneTree tree, bool guest = false)
    {
        LobbySetup setup = LobbySetup.ForMap(_map, EGameMode.GM_Multi, _maps.GetMapSettings(_map), 8) with { Bots = BotFill.Fill };
        _lobby = new FixtureLobby
        {
            CanControl = !guest, Setup = setup with { Alternate = setup.Alternate with { On = true } }, Settings = _maps.GetMapSettings(_map),
            Maps = [.. _maps.RotationMaps().Select(m => (m, MapTitles.Of(_maps, m)))],
        };
        _lobby.Load(new(1, "Kestrel", HudSide.Spy, false, true, !guest, 0, ""), new(2, "Marlow", HudSide.Merc, true, false, guest, 24, ""));
        FrontEnd.ShowLobby(tree, _lobby);
    }

    private void Enter(SceneTree tree, string state)
    {
        Control scene = (Control)tree.CurrentScene!;
        if (_name == PresetsTestName)
        {
            EnterPresets(tree, scene, state);
            return;
        }

        switch (state)
        {
            case "random" or "drawn":
                Take(scene, "RandomMap");
                if (state == "random") break;
                Take(Top(tree)!, "SpinMap");
                ((RandomMapDialog)Top(tree)!).FinishSpin();
                break;
            case "alternate":
                Take(scene, "MoreRules");
                Take(scene, "AlternateMode");
                break;
            case "alternate-read":
                Take(scene, "MatchSettings");
                Take(scene, "ReadAlternate");
                break;
            case "library" or "empty" or "import" or "share":
                Take(scene, "BotProfiles");
                if (state == "import")
                {
                    _clipboard = BotProfileCode.Encode([.. s_profiles.Select(p => new SavedBotProfile("New " + p.Title[..Math.Min(20, p.Title.Length)], p.Bot))]);
                    Take(Top(tree)!, "ImportProfiles");
                }
                else if (state == "share") Take(Top(tree)!, "ShareProfiles");
                break;
            case "offline":
                break;
            case "ready":
                Take(scene, "Main");
                break;
            case "navigation":
                string folder = _maps.FindFolder(_map)!;
                SvMapManifest manifest = SvMapManifest.Load(System.IO.Path.Combine(folder, SvMapHash.ManifestFile));
                BotNavigationPrompt.Open(scene, folder, manifest, MapTitles.Of(_maps, _map),
                    new ContentBotNavigation(manifest.SimHash, 1, 1, new ContentDownload("https://example.invalid/routes.zip", 9_437_184, new string('0', 64))), static () => { }, static () => true);
                break;
            default:
                if (!Shown(scene, "CustomizeBots")) Take(scene, "MoreRules");
                Take(scene, "CustomizeBots");
                Control panel = Top(tree)!;
                if (state is "weapon" or "gadgets" or "name" or "traits-merc") Take(panel, "Bot1_1");
                if (state is "traits" or "traits-merc") Take(panel, "BotTraits");
                if (state == "traits-merc")
                {
                    ((HSlider)Named(panel, "TraitAggression")).Value = 80;
                    Named(panel, "TraitBlindFire").GrabFocus();
                }

                if (state == "weapon") Take(panel, "BotWeapon");
                if (state == "gadgets")
                {
                    Take(panel, "VariedGadgets");
                    Take(panel, "BotGadget1");
                }

                if (state == "look")
                {
                    Take(panel, "BotLook1");
                    Named(panel, "Choice2").GrabFocus();
                }

                if (state == "name") Take(panel, "SaveAsProfile");
                if (state == "question")
                {
                    Take(panel, "RandomizeAll");
                    Press(tree, Key.Escape);
                }

                break;
        }
    }

    // ---- looks ------------------------------------------------------------------------------------------------------

    private void CheckPage(SceneTree tree, string state, string where, Vector2I size)
    {
        var scene = (Control)tree.CurrentScene!;
        Control? page = state is "offline" or "ready" || state.StartsWith("rules", StringComparison.Ordinal) ? scene : Top(tree);
        if (page is null)
        {
            _problems.Add(where + "the window is not open");
            return;
        }

        string[] told = [.. page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree() && Told(l)).Select(l => l.Text)];
        // The reel runs past the edges of its frame.
        var reel = page.FindChild("ReelTrack", true, false) as Control;
        if (reel is not null) reel.Visible = false;
        foreach (string problem in LayoutCheck.BoundsProblems(page, size).Concat(LayoutCheck.Problems(state == "question" ? Question(tree)! : page, size.X)).Where(p => !told.Any(t => p.StartsWith($"'{t}' (", StringComparison.Ordinal))).Concat(Cut(page)).Concat(MenuReach.Problems(Question(tree) ?? page))) _problems.Add(where + problem);
        if (reel is not null) reel.Visible = true;
        Expect(Lit(scene) == 1, $"{where}{Lit(scene)} lit items");
        Control? focus = tree.Root.GuiGetFocusOwner();
        Expect(focus is not null && page.IsAncestorOf(focus), where + "the focus is on " + Focus(tree));
        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree()))
        {
            if (label.Text.Contains('·') || label.Text.Contains('→')) _problems.Add($"{where}'{label.Text}' has a dot or an arrow");
            float line = label.Size.X / label.GetThemeFont("font").GetStringSize("n", HorizontalAlignment.Left, -1f, label.GetThemeFontSize("font_size")).X;
            if (label.AutowrapMode != TextServer.AutowrapMode.Off && label.GetLineCount() > 1 && line > 100f) _problems.Add($"{where}'{label.Text}' has lines of {line:0} characters");
        }

        // The panel stands in the middle.
        if (page.FindChild("LightWindow", true, false) is LightWindow window && window.FindChild("Panel", true, false) is Control panel)
        {
            Rect2 at = panel.GetGlobalRect();
            Expect(Math.Abs(at.GetCenter().X - (size.X * 0.5f)) < 4f && Math.Abs(at.GetCenter().Y - (size.Y * 0.5f)) < 4f, $"{where}the panel is at {at}");
        }
    }

    // ---- use --------------------------------------------------------------------------------------------------------

    /// <summary>One thing in each step, with a few frames after it.</summary>
    private void Plan(SceneTree tree)
    {
        void Do(Action step) => _steps.Add(step);
        Control Scene() => (Control)tree.CurrentScene!;
        var full = new Vector2I(1600, 900);

        // Alternate rules over Create a session.
        AlternateRules start = AlternateRules.Default;
        Do(() => Open(tree, "alternate", full));
        Do(() => Enter(tree, "alternate"));
        Do(() =>
        {
            var panel = (AlternateModePanel)Top(tree)!;
            start = panel.Rules;
            var first = (LightOptionRow)tree.Root.GuiGetFocusOwner()!;
            Press(tree, Key.Enter);
            Expect(panel.Rules != start && first.Value == "Off" && first.HasFocus(), "Enter did not turn an ability off");
            // Q and E turn the pages of Create a session. Not now.
            string behind = Scene().FindChildren("*", nameof(Label), true, false).OfType<Label>().First(l => l.IsVisibleInTree()).Text;
            Press(tree, Key.E);
            Press(tree, Key.Q);
            Expect(first.HasFocus() && Top(tree) == panel && behind == Scene().FindChildren("*", nameof(Label), true, false).OfType<Label>().First(l => l.IsVisibleInTree()).Text, "Q or E went to the page behind");
            Press(tree, Key.Tab);
            Expect(panel.FindChild("Mercenaries", true, false).IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "Tab did not go to the mercenaries: " + Focus(tree));
            Press(tree, Key.Tab);
            Expect(Focus(tree) == "CinematicCamera", "Tab did not go to what holds for both sides: " + Focus(tree));
            Take(panel, "HackTimeMore");
            Take(panel, "HackTimeMore");
            Take(panel, "SpySlotsLess");
            Take(panel, "SpyCloak");
            Expect(panel.Rules.CloakDisabled, "the cloak did not turn off");
            Take(panel, "RemoteHacking");
            Expect(panel.Rules.RemoteHacking, "remote hacking did not turn on");
            MenuPage.Shot(tree.Root, "popups-remote-hacking");
            Take(panel, "MercGun1");
            Take(panel, "MercGun3");
            Take(panel, "MercGun2");
            Expect(panel.Rules.MercWeaponsOff == 0b101 && Named(panel, "MercGun2") is LightOptionRow { Value: "On", Note.Length: > 0 }, "the last gun turned off or does not say why it stays");
            Expect(panel.Rules.ExtraHackSeconds == start.ExtraHackSeconds + 2 && panel.Rules.SpyGadgetCount == start.SpyGadgetCount - 1, "the numbers did not change");
            Press(tree, Key.Tab);
            Press(tree, Key.Tab);
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Question(tree) is not null && Lit(Scene()) == 1, "leaving the changed rules did not ask");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Top(tree) is AlternateModePanel panel && panel.IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "Keep editing left the focus on " + Focus(tree));
            MenuPage.Shot(tree.Root, "popups-last-gun");
            Take(Top(tree)!, "AlternateOk");
        });
        Do(() =>
        {
            Expect(((HostScreen)Scene()).Model!.Setup.Alternate.ExtraHackSeconds == start.ExtraHackSeconds + 2 && ((HostScreen)Scene()).Model!.Setup.Alternate is { CloakDisabled: true, RemoteHacking: true, MercWeaponsOff: 0b101 }, "Save rules did not");
            Expect(Top(tree) is null && Focus(tree) == "AlternateMode", "saving the rules left the focus on " + Focus(tree));
            Take(Scene(), "CustomizeBots");
        });

        // Customize bots.
        BotLineupPanel Lineup() => (BotLineupPanel)Scene().FindChild("BotLineup", false, false);
        Do(() =>
        {
            BotLineupPanel panel = Lineup();
            Expect(panel.Model.Slots.Count == 7 && Focus(tree) == "Bot0_1", "the bots do not start on the first: " + Focus(tree));
            Control third = Named(panel, "Bot0_3");
            Move(tree, third);
            Expect(third.HasFocus() && panel.Model.Selected == (0, 1), "a hover chose a bot or did not light it");
            Click(tree, third);
            Expect(panel.Model.Selected == (0, 3), "a click did not choose a bot");
            Press(tree, Key.Enter);
            Expect(Focus(tree) == "BotProfile", "a second press did not go on to the bot's settings: " + Focus(tree));
            Press(tree, Key.Enter);
            Expect(Named(panel, "Choice0") is LightOptionRow { Caption: "Quiet one" } && Focus(tree) == "Choice0", "the profiles are not offered: " + Focus(tree));
        });
        Do(() =>
        {
            Press(tree, Key.Down);
            Expect(Lineup().Model.Bot.Name.Length == 0, "looking at a profile used it");
            Press(tree, Key.Enter);
            Expect(Lineup().Model.Bot.Name == "Wren" && Focus(tree) == "BotProfile", "the profile was not used: " + Focus(tree));
            Take(Lineup(), "BotSkill");
        });
        Do(() =>
        {
            Expect(Focus(tree) == "Choice0", "the choices do not start on the one in use: " + Focus(tree));
            Press(tree, Key.Escape);
            Expect(Focus(tree) == "BotSkill" && Question(tree) is null && !Shown(Lineup(), "Choice0"), "Escape did not close only the choices");
            Take(Lineup(), "BotSkill");
            Take(Lineup(), "Choice4");
            Expect(Lineup().Model.Bot.Skill == OpenScct.Game.AI.AiSkill.Expert && ((LightOptionRow)Named(Lineup(), "BotSkill")).Value == OnlineBotRoster.SkillNames[3], "the skill did not change");
            Take(Lineup(), "BotTraits");
            var aim = (HSlider)Named(Lineup(), "TraitAim");
            Expect(aim.HasFocus() && aim.Value == 100 && Lineup().Model.Bot.Traits.IsEmpty, "the traits do not start on the first one, where the skill puts it: " + Focus(tree));
            Expect(!Shown(Lineup(), "TraitBlindFire") && Shown(Lineup(), "TraitStealth"), "a spy does not have its own traits");
            Press(tree, Key.Left);
            Press(tree, Key.Left);
            Expect(Lineup().Model.Bot.Traits[OpenScct.Game.AI.AiTrait.Aim] == 90 && ((LightOptionRow)Named(Lineup(), "BotTraits")).Value == "1 set by hand", "Left did not lower the aim");
            Press(tree, Key.Down);
            Expect(Focus(tree) == "TraitReaction", "Down did not go to the next trait: " + Focus(tree));
            Press(tree, Key.Right);
            Press(tree, Key.Left);
            Press(tree, Key.Up);
            Press(tree, Key.Enter);
            Expect(Lineup().Model.Bot.Traits[OpenScct.Game.AI.AiTrait.Aim] is null && aim.Value == 100 && aim.HasFocus(), "Enter did not put the aim back");
            // L locks what is lit. The padlocks stand under the one in the heading.
            BotLocks locks = Lineup().Model.Locks;
            BotLockButton Lock(string name) => (BotLockButton)Named(Lineup(), name);
            Expect(locks[BotLock.Skill] && Lock("LockSkill").Held == true && Lock("LockTraits").Held == false, "the skill alone does not start locked");
            Press(tree, Key.L);
            Expect(locks[OpenScct.Game.AI.AiTrait.Aim] && Lock("LockTraitAim").Held == true && Lock("LockTraits").Held is null && aim.HasFocus(), "L did not lock the aim");
            Lock("LockAllTraits").GrabFocus();
            Press(tree, Key.Down);
            Press(tree, Key.Down);
            Expect(Focus(tree) == "LockTraitReaction", "Down did not go from padlock to padlock: " + Focus(tree));
            Press(tree, Key.Enter);
            Expect(locks[OpenScct.Game.AI.AiTrait.Reaction], "Enter did not lock the reaction");
            Press(tree, Key.Left);
            Expect(Focus(tree) == "TraitReaction", "Left did not go from the padlock to its trait: " + Focus(tree));
            Take(Lineup(), "LockAllTraits");
            Expect(Lock("LockTraits").Held == true && Lock("LockTraitStealth").Held == true, "the heading did not lock every trait");
            Named(Lineup(), "BotStyle").GrabFocus();
            Press(tree, Key.Right);
            Expect(Focus(tree) == "LockStyle", "Right did not go to the padlock: " + Focus(tree));
            using (var pad = new InputEventJoypadButton { ButtonIndex = JoyButton.X, Pressed = true })
            {
                Press(tree, Key.Left);
                tree.Root.PushInput(pad);
            }

            Expect(locks[BotLock.Style] && Focus(tree) == "BotStyle", "X on a controller did not lock the play style: " + Focus(tree));
            BotProfile held = Lineup().Model.Bot;
            Take(Lineup(), "RandomizeBot");
            Expect(Lineup().Model.Bot is var drawn && drawn.Skill == held.Skill && drawn.Style == held.Style && drawn.Traits.Equals(held.Traits) && drawn.Name != held.Name, "Randomize changed what is locked, or nothing");
            Take(Lineup(), "UnlockBot");
            Expect(!locks.Any && Lock("LockSkill").Held == false && Focus(tree) == "RandomizeAll", "Unlock all left a lock, or the focus went to " + Focus(tree));
            Take(Lineup(), "ResetBot");
            Lineup().Model.ChooseSkill(OpenScct.Game.AI.AiSkill.Expert);
            aim.Value = 90;
            Take(Lineup(), "ResetTraits");
            Expect(Lineup().Model.Bot.Traits.IsEmpty && Lineup().IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "Reset did not put the traits back: " + Focus(tree));
            Press(tree, Key.Escape);
            Expect(Focus(tree) == "BotTraits" && Question(tree) is null, "Escape did not close only the traits: " + Focus(tree));
            Expect(!Shown(Lineup(), "BotGadget1"), "varied gadgets show a kit");
            Take(Lineup(), "VariedGadgets");
            Take(Lineup(), "BotGadget2");
            Take(Lineup(), "Choice3");
            Expect(Lineup().Model.Bot.Gadgets.Count == 4 && ((LightOptionRow)Named(Lineup(), "VariedGadgets")).Value == "Off", "a gadget of its own did not end the varied ones");
            Take(Lineup(), "VariedGadgets");
            Expect(Lineup().Model.Bot.Gadgets.Count == 0, "the varied gadgets did not come back");
            Take(Lineup(), "BotLook1");
            Named(Lineup(), "Choice2").GrabFocus();
            Expect(Lineup().Model.Bot.Look.Equals(new BotProfile(0, 3).Look), "looking at a finish wore it");
            Take(Lineup(), "Choice2");
            Expect(((LightOptionRow)Named(Lineup(), "BotLook1")).Value != "Standard", "the finish was not worn");
            Type(Lineup(), "BotName", "Marlin");
            Expect(((LightOptionRow)Named(Lineup(), "Bot0_3")).Caption == "Marlin", "the list does not have the new name");
            Named(Lineup(), "BotSkill").GrabFocus();
            Take(Lineup(), "SaveAsProfile");
        });
        Do(() =>
        {
            Expect(Top(tree) is BotProfileNameDialog && Focus(tree) == "ProfileName" && Lit(Scene()) == 1, "Save as profile does not start on the name: " + Focus(tree));
            Type(Top(tree)!, "ProfileName", "Runner");
            Take(Top(tree)!, "SaveProfileOk");
        });
        Do(() =>
        {
            Expect(Question(tree) is not null, "an existing name was not asked about");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Top(tree) is BotProfileNameDialog dialog && dialog.IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "the question left the focus on " + Focus(tree));
            Type(Top(tree)!, "ProfileName", "Marlin");
            Take(Top(tree)!, "SaveProfileOk");
        });
        Do(() =>
        {
            Expect(BotProfileStore.Current.Find("Marlin") is not null && Top(tree) is BotLineupPanel && Lineup().IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "the profile was not saved: " + Focus(tree));
            Expect(((LightOptionRow)Named(Lineup(), "BotProfile")).Value == "Marlin", "the row does not show the new profile");
            Take(Lineup(), "BotProfiles");
        });

        // Bot profiles over Customize bots.
        BotLibraryPanel Library() => (BotLibraryPanel)Scene().FindChild("BotLibrary", true, false);
        Do(() =>
        {
            Expect(Top(tree) is BotLibraryPanel panel && panel.IsAncestorOf(tree.Root.GuiGetFocusOwner()!) && Lit(Scene()) == 1, "the profiles do not have the focus: " + Focus(tree));
            Expect(((LightButton)Named(Library(), "UseProfile")).Text == "Use for Marlin", "the profile is not offered to the bot");
            Take(Library(), "NewMerc");
            Type(Library(), "ProfileName", "Rifleman");
            Expect(Library().Model.Selected is { Title: "Rifleman", Bot.Team: 1 }, "the new profile is not as named");
            Type(Library(), "ProfileName", "Watchman");
            Expect(Shown(Library(), "ProfileNameProblem"), "a name in use is not told");
            Take(Library(), "ProfileSide_0");
            Expect(Library().Model.Selected!.Bot.Team == 0, "the side did not change");
            Take(Library(), "DuplicateProfile");
            Expect(Library().Model.Library.Profiles.Count == 7, "Duplicate did not");
            Take(Library(), "DeleteProfile");
        });
        Do(() =>
        {
            Expect(Question(tree) is not null && Lit(Scene()) == 1, "Delete did not ask");
            Take(Question(tree)!, "Yes");
        });
        Do(() =>
        {
            Expect(Library().Model.Library.Profiles.Count == 6 && Library().IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "deleting left the focus on " + Focus(tree));
            Take(Library(), "ShareProfiles");
        });
        Do(() =>
        {
            var share = (BotShareDialog)Top(tree)!;
            Expect(Focus(tree) == "ShareCopy", "Share does not start on Copy code: " + Focus(tree));
            Press(tree, Key.Enter);
            Expect(BotProfileCode.Decode(_clipboard).Profiles.Count() == 1, "Copy code did not copy the selected profile");
            Take(share, "ShareAll");
            Take(share, "ShareCopy");
            Expect(BotProfileCode.Decode(_clipboard).Profiles.Count() == 6, "Select all did not");
            Take(share, "Share0");
            Take(share, "ShareCopy");
            Expect(BotProfileCode.Decode(_clipboard).Profiles.Count() == 5, "leaving a profile out did not");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Top(tree) is BotLibraryPanel && Focus(tree) == "ShareProfiles", "closing Share left the focus on " + Focus(tree));
            _clipboard = BotProfileCode.Encode([new("Newcomer", new BotProfile(1, 1) { Name = "Vane" })]);
            Take(Library(), "ImportProfiles");
        });
        Do(() =>
        {
            Expect(Focus(tree) == "ImportAdd", "the code on the clipboard is not ready to add: " + Focus(tree));
            Type(Top(tree)!, "ImportCode", _clipboard[..^2]);
            Expect(((Button)Named(Top(tree)!, "ImportAdd")).Disabled && Shown(Top(tree)!, "ImportStatus"), "a cut code can be added");
            Take(Top(tree)!, "ImportPaste");
            Take(Top(tree)!, "ImportAdd");
        });
        Do(() =>
        {
            Expect(Library().Model.Library.Find("Newcomer") is not null && Library().Model.Selected?.Title == "Newcomer", "the import did not add the profile");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Question(tree) is not null, "leaving with changed profiles did not ask");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Top(tree) is BotLibraryPanel && Library().IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "Keep editing left the focus on " + Focus(tree));
            Take(Library(), "ProfilesSave");
        });
        Do(() =>
        {
            Expect(BotProfileStore.Current.Find("Newcomer") is not null && Top(tree) is BotLineupPanel && Lineup().IsAncestorOf(tree.Root.GuiGetFocusOwner()!), "saving the profiles left the focus on " + Focus(tree));
            Take(Lineup(), "BotsSave");
        });
        Do(() =>
        {
            Expect(BotLineup.FromText(OnlineSettings.Current.HostBots)[0, 3].Name == "Marlin", "Save bots did not");
            Expect(Top(tree) is null && Focus(tree) == "CustomizeBots" && Lit(Scene()) == 1, "saving the bots left the focus on " + Focus(tree));
            OpenRoom(tree);
        });

        // The random map over the Lobby Room.
        Do(() => { });
        Do(() => Take(Scene(), "RandomMap"));
        Do(() =>
        {
            Expect(Focus(tree) == "SpinMap", "the random map does not start on Spin: " + Focus(tree));
            // G opens the loadout and T the chat in the room.
            Press(tree, Key.G);
            Press(tree, Key.T);
            Expect(Scene().FindChild("GearMenu", false, false) is null && Focus(tree) == "SpinMap", "the room behind took a key");
            Press(tree, Key.Enter);
            Expect(Focus(tree) == "CloseRandomMap" && ((Button)Named(Top(tree)!, "UseRandomMap")).Disabled && _lobby.Setup.Map == _map, "the draw did not start");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Top(tree) is null && Focus(tree) == "RandomMap" && Scene().FindChildren("*", string.Empty, false, false).All(c => c is not ConfirmBox) && _lobby.Setup.Map == _map, "Escape did not only stop the draw: " + Focus(tree));
            Take(Scene(), "RandomMap");
        });
        Do(() =>
        {
            Take(Top(tree)!, "SpinMap");
            ((RandomMapDialog)Top(tree)!).FinishSpin();
        });
        Do(() =>
        {
            Expect(Focus(tree) == "UseRandomMap" && Named(Top(tree)!, "WinningMapCard").IsVisibleInTree() && _lobby.Setup.Map == _map, "the drawn map is not offered: " + Focus(tree));
            Take(Top(tree)!, "UseRandomMap");
        });
        Do(() =>
        {
            // The button takes no press in the moment it changes: what was meant for Close must not take the map.
            if (Top(tree) is not null) System.Threading.Thread.Sleep(700);
            if (Top(tree) is { } open) Take(open, "UseRandomMap");
        });
        Do(() =>
        {
            Expect(Top(tree) is null && _lobby.Setup.Map != _map && Focus(tree) == "RandomMap", "Use map did not: " + Focus(tree));
            Take(Scene(), "MatchSettings");
            Take(((LobbyRoomScreen)Scene()).MatchSettingsPanel!, "MoreRules");
            Take(((LobbyRoomScreen)Scene()).MatchSettingsPanel!, "AlternateMode");
        });

        // Over Match rules: Escape closes one page at a time.
        Do(() =>
        {
            Expect(Top(tree) is AlternateModePanel panel && panel.IsAncestorOf(tree.Root.GuiGetFocusOwner()!) && MenuReach.Problems(panel).Count == 0, "the alternate rules over Match rules: " + Focus(tree));
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Top(tree) is null && ((LobbyRoomScreen)Scene()).MatchSettingsPanel!.Visible && Focus(tree) == "AlternateMode", "Escape closed more than the alternate rules: " + Focus(tree));
            Open(tree, "alternate-read", new Vector2I(800, 600));
        });
        Do(() => Enter(tree, "alternate-read"));
        Do(() =>
        {
            var scroll = (ScrollContainer)Named(Top(tree)!, "RulesScroll");
            AlternateRules rules = ((AlternateModePanel)Top(tree)!).Rules;
            Click(tree, Named(Top(tree)!, "SpyGadget1"));
            Expect(((AlternateModePanel)Top(tree)!).Rules == rules && Focus(tree) == "AlternateClose", "a guest changed a rule");
            Press(tree, Key.Down);
            Expect(scroll.ScrollVertical > 0, "a guest cannot scroll the rules with the keys");
            Press(tree, Key.Pagedown);
            Press(tree, Key.Enter);
        });

        // The offline lobby.
        Do(() =>
        {
            Expect(Top(tree) is null, "Close did not close the rules for a guest");
            Open(tree, "offline", full);
        });
        Do(() =>
        {
            var page = (LobbyScreen)Scene();
            Expect(Focus(tree) == "Main" && ((LightButton)page.StartButton!).Text == "Ready", "the offline lobby does not start on Ready: " + Focus(tree));
            Take(page, "JoinMercs");
            Expect(_offline!.Local.Side == HudSide.Merc && Focus(tree) == "Main" && Shown(page, "JoinSpies") && !Shown(page, "JoinMercs"), "the side did not change");
            Take(page, "JoinSpies");
            Press(tree, Key.Enter);
        });
        Do(() =>
        {
            if (!_offline!.Local.Ready) System.Threading.Thread.Sleep(700);
            if (!_offline.Local.Ready) Press(tree, Key.Enter);
            Expect(_offline.Local.Ready && ((LobbyScreen)Scene()).StartButton is { Text: "Start match", Disabled: false }, "Ready did not");
            Take(Scene(), "CancelReady");
            Expect(!_offline.Local.Ready && Focus(tree) == "Main" && !Shown(Scene(), "CancelReady"), "Cancel ready did not");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Question(tree) is not null && Lit(Scene()) == 1, "leaving the offline lobby did not ask");
            Press(tree, Key.Escape);
        });
        Do(() =>
        {
            Expect(Focus(tree) == "Main" && Scene() is LobbyScreen, "staying left the focus on " + Focus(tree));
            Press(tree, Key.Escape);
        });
        Do(() => Take(Question(tree)!, "Yes"));
        Do(() => { });
        Do(() => Expect(Scene() is MainMenu, "leaving did not go to the main menu"));
    }

    // ---- helpers ----------------------------------------------------------------------------------------------------

    /// <summary>The window on top, or null when none is open.</summary>
    private static Control? Top(SceneTree tree) => tree.CurrentScene!.FindChildren("*", nameof(Control), true, false).OfType<Control>()
        .LastOrDefault(c => c is BotDialog or AlternateModePanel or RandomMapDialog && !c.IsQueuedForDeletion());

    private static ConfirmBox? Question(SceneTree tree) => tree.CurrentScene!.FindChildren("*", nameof(Control), true, false).OfType<ConfirmBox>().LastOrDefault(c => !c.IsQueuedForDeletion());

    private static Control Named(Node page, string name) => page.FindChildren(name, nameof(Control), true, false).OfType<Control>().FirstOrDefault(c => c.IsVisibleInTree())
        ?? throw new InvalidOperationException("nothing shown is called " + name);

    /// <summary>As a press with the focus on it.</summary>
    private static void Take(Node page, string name)
    {
        Button button = page.FindChildren(name, nameof(Button), true, false).OfType<Button>().FirstOrDefault(b => b.IsVisibleInTree()) ?? throw new InvalidOperationException("no button shown is called " + name);
        button.GrabFocus();
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private static void Type(Node page, string name, string text)
    {
        var field = (LineEdit)Named(page, name);
        field.GrabFocus();
        field.Text = text;
        field.EmitSignal(LineEdit.SignalName.TextChanged, text);
    }

    private static bool Shown(Node page, string name) => page.FindChildren(name, string.Empty, true, false).OfType<Control>().Any(c => c.IsVisibleInTree());

    private static string Focus(SceneTree tree) => tree.Root.GuiGetFocusOwner()?.Name.ToString() ?? "nothing";

    private static int Lit(Node page) => page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>()
        .Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper)
        + page.FindChildren("*", nameof(Control), true, false).OfType<Control>().Count(f => f is LineEdit or Slider && f.IsVisibleInTree() && f.HasFocus());

    /// <summary>A row of a list may shorten what somebody named themselves, and the note under it. The tooltip has it all.</summary>
    private static bool Told(Label label)
    {
        Node? row = label;
        while (row is not null and not LightOptionRow) row = row.GetParent();
        return row is LightOptionRow { TooltipText: var tooltip } && label.Name != "Value" && tooltip.Contains(label.Text, StringComparison.Ordinal);
    }

    private static IEnumerable<string> Cut(Node page)
    {
        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>()
            .Where(l => l.IsVisibleInTree() && l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming && !Told(l) && !l.GetParent().GetParent().Name.ToString().StartsWith("ReelCard", StringComparison.Ordinal)))
        {
            float needs = label.GetThemeFont("font").GetStringSize(label.Text, HorizontalAlignment.Left, -1f, label.GetThemeFontSize("font_size")).X;
            if (needs > label.Size.X + 1f) yield return $"'{label.Text}' is cut ({needs:0} in {label.Size.X:0})";
        }

        foreach (LightButton button in page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>().Where(b => b.IsVisibleInTree() && b.Text.Length > 0))
        {
            float needs = button.GetThemeFont("font").GetStringSize(button.Text, HorizontalAlignment.Left, -1f, button.GetThemeFontSize("font_size")).X;
            if (needs > button.Size.X + 1f) yield return $"'{button.Text}' is cut";
        }
    }

    private static void Press(SceneTree tree, Key key)
    {
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down };
            tree.Root.PushInput(e);
        }
    }

    private static void Move(SceneTree tree, Control to)
    {
        Vector2 at = to.GetGlobalRect().GetCenter();
        using var moved = new InputEventMouseMotion { Relative = Vector2.One, Position = at, GlobalPosition = at };
        tree.Root.PushInput(moved);
    }

    private static void Click(SceneTree tree, Control on)
    {
        Vector2 at = on.GetGlobalRect().GetCenter();
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at };
            tree.Root.PushInput(e);
        }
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

    private void Expect(bool holds, string problem)
    {
        if (!holds) _problems.Add(problem);
    }
}
