using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScctGame.Controls;
using OpenScctGame.Hud;
using OpenScctGame.Options;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=hud-areas</c>: Options, HUD, "HUD areas" during a match. Every event log style and the Off switches
/// must take effect as soon as the page is applied, and the HUD editor must show the same choice. On River Mall when
/// installed (location name, co-op prompt), else TestRange.
/// </summary>
public sealed class HudAreasSmoke : SmokeTest
{
    public const string TestName = "hud-areas";
    private const string Mall = "Map12";
    private static readonly string[] RoleAreas = ["show_location", "teammate_names", "area_interaction", "area_coop", "area_vision", "area_chat", "area_radar"];
    private PlayRoot? _root;
    private OptionsMenu? _options;
    private bool _mall;
    private int _phase;
    private ulong _since;
    private int _framesSincePing;
    private int _teardown = -1;
    private SmokeResult? _result;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        if (_teardown >= 0) return ++_teardown < 8 ? SmokeResult.Running : _result!.Value;
        if (_root is null)
        {
            if (!SettingsStore.Isolated) return SmokeResult.Fail("hud-areas requires isolated smoke settings");
            var settings = new GameSettings();
            settings.Pad.Enabled = true;
            SettingsStore.Reset(settings);
            _mall = System.IO.Directory.Exists(System.IO.Path.Combine(ContentPaths.SvMap ?? "", Mall, "sim"));
            PlayConfig launcher = PlayConfig.FromOptions(context.App.Options);
            _root = PlayRoot.Create(launcher with
            {
                Settings = launcher.Settings with
                {
                    Map = _mall ? Mall : TestRange.Map, Side = PlaySide.Spy, Mode = "Story", Rules = PlayRules.MapSettings,
                    HostMode = PlayHostMode.Thread, Bots = 3,
                },
                Render = true, Hud = true, TicksPerFrame = 0, Pilot = null,
            });
            context.Tree.Root.AddChild(_root);
            _since = Time.GetTicksMsec();
            return SmokeResult.Running;
        }

        if (_root.LoadError is { } error) return Finish(error);
        if (_framesSincePing >= 0) _framesSincePing++;
        if (_root.Session is not { } session || session.LocalController is not { } pc || _root.Hud is not { } hud || _root.Controls is not { } input)
            return SmokeResult.Running;
        if (session.ServerFailure is { } failure) return Finish(failure.Message);
        if (Waited(120)) return Finish($"phase {_phase} in {pc.GetStateName()} timed out");
        try
        {
            Play(session, pc, hud, input);
        }
        catch (InvalidOperationException problem)
        {
            Shot("failed");
            return Finish($"phase {_phase}: {problem.Message}");
        }

        return SmokeResult.Running;
    }

    private void Play(PlaySession session, SPlayerController pc, HudLayer hud, PlayInput input)
    {
        OptionsRuntime runtime = _root!.FindChildren("*", "", true, false).OfType<OptionsRuntime>().Single();
        switch (_phase)
        {
            case 0 when TestRange.Walking(pc) && pc.GameReplicationInfo?.bMatchHasBegun == true:
                input.RequireCapture = false;
                input.CapturePointer = false;
                // A headless window is 64 pixels wide. The event feed draws nothing where its names cannot be read.
                if (DisplayServer.GetName() == "headless") hud.ScreenSize = new Vector2(1280, 720);
                if (session.Bots is { } bots) bots.Stopped = true;
                session.Client.TeamPingReceived += _ => _framesSincePing = 0;
                if (_mall)
                {
                    // In the upper lobby, a teammate close enough for the radar.
                    TestRange.Place(session, _ => session.ServerController, new FVector(-2704, -480, -230), 0);
                    TestRange.Place(session, _ => session.Bots?.Controllers.OfType<SPlayerController>()
                        .FirstOrDefault(c => c.SBPawn is { SPawnType: not PawnType.SPAWNDEFENSE }), new FVector(-2560, -330, -230), 32768);
                }

                Next();
                break;
            case 1 when Waited(2.5):
                Announce(session, pc);
                Next();
                break;
            case 2 when Announced():
                Require(Feed(hud) > 0 && !Classic(hud, pc), $"Modern shows {Feed(hud)} feed rows and \"{Line(hud)}\"");
                Areas(hud, true);
                if (_mall)
                    Require(hud.Location.DrawList.Items.Any(i => i.Text == "Upper lobby, left wing"),
                        "the River Mall name is \"" + string.Join("|", hud.Location.DrawList.Items.Select(i => i.Text)) + "\"");
                Shot("modern");
                OpenPage(runtime);
                Next();
                break;
            case 3 when Waited(0.4):
                Shot("options");
                Require(Picked("event_log") == HudAreas.Modern && RoleAreas.Where(k => k != "teammate_names").All(k => Picked(k) == HudAreas.Both),
                    "a fresh profile does not show today's HUD");
                Picker("event_log").GrabFocus();
                Pad(JoyButton.A);
                Next();
                break;
            case 4 when Waited(0.3):
                Pad(JoyButton.DpadDown);
                Next();
                break;
            case 5 when Waited(0.3):
                Pad(JoyButton.A);
                Next();
                break;
            case 6 when Waited(0.3):
                Require(Picked("event_log") == HudAreas.Classic, "the controller picked " + Picked("event_log"));
                SaveAndClose();
                Require(hud.ClassicEvents && hud.Activity.Entries.Count == 0, "Classic did not apply at once");
                Announce(session, pc);
                Next();
                break;
            case 7 when Classic(hud, pc) || Waited(20):
                // The mission text may still hold the line: the original queues the kill behind it.
                Require(Feed(hud) == 0 && Classic(hud, pc), $"Classic shows {Feed(hud)} feed rows and \"{Line(hud)}\"");
                GD.Print("SVM_HUD_AREAS classic: " + Line(hud));
                Shot("classic");
                OpenPage(runtime);
                Next();
                break;
            case 8 when Waited(0.4):
                Pick("event_log", HudAreas.Off);
                foreach (string key in RoleAreas) Pick(key, HudAreas.Off);
                foreach (string key in new[] { "show_team_pings", "show_objective_markers" }) ((CheckBox)_options!.Controls[key]).ButtonPressed = false;
                ShowTab("HUD editor");
                Next();
                break;
            case 9 when Waited(0.4):
                Require(!EditorShows("Radar") && !EditorShows("Activity") && !EditorShows("Location"), "the HUD editor still shows a hidden area");
                EditorShow("Radar", true);
                ShowTab("HUD");
                Next();
                break;
            case 10 when Waited(0.4):
                Require(Picked("area_radar") == HudAreas.SpyOnly, "the page missed the editor's change: " + Picked("area_radar"));
                Pick("area_radar", HudAreas.Off);
                Shot("options off");
                SaveAndClose();
                Next();
                break;
            case 11 when Waited(5):
                // The classic line of the last announcement has run out: nothing may replace it.
                Announce(session, pc);
                Next();
                break;
            case 12 when Announced():
                Require(_framesSincePing >= 0, "the ping did not come back");
                Require(Feed(hud) == 0 && !Classic(hud, pc), $"Off shows {Feed(hud)} feed rows and \"{Line(hud)}\"");
                Areas(hud, false);
                Shot("off");
                OpenPage(runtime);
                Next();
                break;
            case 13 when Waited(1):
                // The server takes one ping a second from a player.
                Pick("event_log", HudAreas.Modern);
                foreach (string key in RoleAreas) Pick(key, HudAreas.Both);
                foreach (string key in new[] { "show_team_pings", "show_objective_markers" }) ((CheckBox)_options!.Controls[key]).ButtonPressed = true;
                SaveAndClose();
                Announce(session, pc);
                Next();
                break;
            case 14 when Announced():
                Require(Feed(hud) >= 1, "the feed did not come back");
                Areas(hud, true);
                Shot("back on");
                if (!_mall)
                {
                    _ = Finish(null);
                    break;
                }

                // Under a high ledge where a spy can offer a boost, facing the wall.
                TestRange.Place(session, _ => session.ServerController, new FVector(-1561, -1451, -127), 49152);
                TestRange.Face(pc, 49152);
                Next();
                break;
            case 15 when Waited(1.5) && hud.Snapshot.Coop == HudCoopIcon.OfferLadder:
                Require(Coop(hud), "no co-op icon while the prompt is on");
                Shot("co-op on");
                OpenPage(runtime);
                Next();
                break;
            case 16 when Waited(0.4):
                Pick("area_coop", HudAreas.Off);
                SaveAndClose();
                Next();
                break;
            case 17 when Waited(0.7):
                Require(hud.Snapshot.Coop == HudCoopIcon.OfferLadder && !Coop(hud), "the co-op icon shows while the prompt is off");
                Shot("co-op off");
                _ = Finish(null);
                break;
        }
    }

    /// <summary>Announces a kill, sends a chat line, and the player pings the spot ahead.</summary>
    private void Announce(PlaySession session, SPlayerController pc)
    {
        _framesSincePing = -1;
        Action<ServerHost>? once = null;
        once = host =>
        {
            host.BeforeWorldTick -= once;
            if (session.ServerController is not { } own) return;
            for (Controller? c = own.Level.ControllerList; c is not null; c = c.nextController)
            {
                if (ReferenceEquals(c, own) || c.PlayerReplicationInfo is null) continue;
                own.Level.Game?.BroadcastDeathMessage(own, c, SDamageType.SDTBase);
                break;
            }
        };
        session.Host.BeforeWorldTick += once;
        session.Client.SendChat(EChatScope.Say, "At the lifts");
        if (pc.Pawn is { } pawn) session.Client.SendTeamPing(TeamPingKind.Generic, pawn, pawn.Location + new FVector(200, 0, 0));
    }

    /// <summary>
    /// The announcement is on the HUD. The ping makes a round trip to the server, which wall time does not measure:
    /// the frame after the options page opens can take longer than the whole wait.
    /// </summary>
    private bool Announced() => (Waited(0.7) && _framesSincePing >= 3) || Waited(10);

    private void Areas(HudLayer hud, bool shown)
    {
        var items = hud.ActivePage!.DrawList.Items;
        if (_mall) Expect(items.Any(i => i.Path.StartsWith("Radar/", StringComparison.Ordinal)), "radar");
        if (_mall) Expect(hud.Location.DrawList.Items.Count > 0, "location name");
        if (_mall) Expect(hud.Markers.DrawList.Items.Count > 0, "objective markers");
        Expect(_root!.FindChildren("*", "", true, false).OfType<TeamPingOverlay>().Single().Visible, "team pings");
        Expect(_root.FindChildren("*", "", true, false).OfType<OpenScctGame.Chat.ChatPanel>().First().Visible, "chat");
        void Expect(bool drawn, string area) => Require(drawn == shown, area + (drawn ? " drawn while off" : " missing while on"));
    }

    private static bool Coop(HudLayer hud) =>
        hud.ActivePage!.DrawList.Items.Any(i => i.Path.StartsWith("Coop/", StringComparison.Ordinal));

    private static int Feed(HudLayer hud) => hud.ActivityDrawer.DrawList.Items.Count == 0 ? 0 : hud.ActivityDrawer.VisibleCount;

    private static string Line(HudLayer hud) => hud.ActivePage?.DrawList.TextOf("GameMessage/messageGame") ?? "";

    /// <summary>The page's message line tells of the player's kill.</summary>
    private static bool Classic(HudLayer hud, SPlayerController pc) =>
        pc.PlayerReplicationInfo?.PlayerName is { Length: > 0 } name && Line(hud).Contains(name, StringComparison.Ordinal);

    private void OpenPage(OptionsRuntime runtime)
    {
        runtime.OpenOverlay();
        _options = runtime.FindChildren("*", "", true, false).OfType<OptionsMenu>().Single();
        ShowTab("HUD");
        Control page = (Control)_options.Tabs!.GetCurrentTabControl();
        var category = (OptionButton)page.FindChild("SettingsCategory", true, false);
        int index = Enumerable.Range(0, category.ItemCount).First(i => category.GetItemText(i) == "HUD areas");
        category.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
    }

    private void ShowTab(string name)
    {
        TabContainer tabs = _options!.Tabs!;
        tabs.CurrentTab = Enumerable.Range(0, tabs.GetTabCount()).First(i => tabs.GetTabTitle(i) == name);
    }

    private void SaveAndClose() =>
        ((Button)_options!.FindChild("SaveAndClose", true, false)).EmitSignal(BaseButton.SignalName.Pressed);

    private OptionButton Picker(string key) => (OptionButton)_options!.Controls[key];

    private string Picked(string key) => Picker(key).GetItemText(Picker(key).Selected);

    private void Pick(string key, string value)
    {
        OptionButton picker = Picker(key);
        int index = Enumerable.Range(0, picker.ItemCount).First(i => picker.GetItemText(i) == value);
        picker.Select(index);
        picker.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
    }

    private CheckBox EditorSelect(string element)
    {
        HudEditorPanel editor = _options!.FindChildren("*", "", true, false).OfType<HudEditorPanel>().Single();
        var elements = (OptionButton)editor.FindChild("HudEditorElement", true, false);
        int index = Enumerable.Range(0, elements.ItemCount).First(i => elements.GetItemMetadata(i).AsString() == element);
        elements.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
        return (CheckBox)editor.FindChild("HudEditorVisible", true, false);
    }

    private bool EditorShows(string element) => EditorSelect(element).ButtonPressed;

    private void EditorShow(string element, bool visible) => EditorSelect(element).ButtonPressed = visible;

    private static void Pad(JoyButton button)
    {
        BindingInput.Inject(new InputEventJoypadButton { ButtonIndex = button, Pressed = true });
        BindingInput.Inject(new InputEventJoypadButton { ButtonIndex = button });
    }

    private static void Require(bool ok, string problem)
    {
        if (!ok) throw new InvalidOperationException(problem);
    }

    private bool Waited(double seconds) => Time.GetTicksMsec() - _since > seconds * 1000;

    private void Next()
    {
        _phase++;
        _since = Time.GetTicksMsec();
    }

    private void Shot(string label) => TestRange.Shot(_root, TestName, _phase, label);

    private SmokeResult Finish(string? failure)
    {
        _result = failure is null
            ? SmokeResult.Pass("event log Modern, Classic (picked with a controller) and Off, and every other area, apply at once and agree with the HUD editor" + (_mall ? "; River Mall name readable" : ""))
            : SmokeResult.Fail(failure);
        _teardown = 0;
        _root?.QueueFree();
        return SmokeResult.Running;
    }
}
