using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using OpenScctGame.Controls;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=last-life-fall</c> and <c>last-life-fall-online</c>: a spy on his last life with half his
/// health walks into the shaft beside the spies' start on River Mall (Map12, a drop of 1,305 units) with the forward key
/// and dies from the landing. The
/// death must play before the round's result: no banner and no end music for 2.5 s, the falling death on the body
/// meanwhile (spec/game/end-of-round.md rules 23 to 25). The online form joins a dedicated server over a simulated link
/// of 100 ms. With a window it saves the fall, the impact, the moments after it and the banner.
/// </summary>
public sealed class LastLifeFallSmoke(bool online) : SmokeTest
{
    public const string TestName = "last-life-fall";
    public const string OnlineName = "last-life-fall-online";

    private const string Map = "Map12";
    private const string LocalName = "Player";
    private const float ResultHold = 2.5f;

    /// <summary>The edge of the shaft (feet), which lies to the east.</summary>
    private static readonly FVector Edge = new(-1720f, 2064f, 385f);
    private const int East = 0;

    /// <summary>Less than the landing takes (78 points).</summary>
    private const int Health = 50;

    private static readonly Name NAME_FallDeath = new("LandStXxBk2");
    private static readonly (float After, string Label)[] Moments =
        [(0f, "impact"), (0.5f, "after 0.5 s"), (1.5f, "after 1.5 s"), (2.3f, "after 2.3 s")];

    private sealed class IdleBrain : BotBrain
    {
        public override BotInput Think(BotContext context) => new();
    }

    private readonly List<string> _log = [];
    private PlayRoot? _root;
    private KeyPilot? _keys;
    private BotMatch? _match;
    private ClientSession? _client;
    private SBasePawn? _body;
    private string _last = "";
    private int _phase;
    private int _shot;
    private int _deathFrames;
    private int _framesBeforeResult;
    private float _died;
    private ulong _since;
    private int _teardown = -1;
    private SmokeResult _result;

    public override string Name => online ? OnlineName : TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        if (_teardown >= 0) return ++_teardown < 8 ? SmokeResult.Running : _result;
        if (_root is null)
        {
            if (!System.IO.Directory.Exists(System.IO.Path.Combine(ContentPaths.SvMap ?? "", Map, "sim")))
                return SmokeResult.Pass("skipped: " + Map + " is not installed");
            Start(context);
            _since = Time.GetTicksMsec();
            return SmokeResult.Running;
        }

        if (_root.LoadError is { } error) return Finish(error);
        if (_root.Session is not { } session || session.LocalController is not { } pc || _root.Hud is null || _root.Controls is not { } input)
            return SmokeResult.Running;
        if (session.ServerFailure is { } failure) return Finish(failure.Message);
        if (Time.GetTicksMsec() - _since > 90_000) return Finish($"phase {_phase} in {pc.GetStateName()} timed out");
        _keys?.Update();
        if (_phase > 1) Trace(pc);
        return Play(session, pc, input);
    }

    private void Start(SmokeContext context)
    {
        PlayConfig launcher = PlayConfig.FromOptions(context.App.Options);
        PlaySettings settings = launcher.Settings with
        {
            Map = Map, Side = PlaySide.Spy, Mode = "Story", Rules = PlayRules.MapSettings, PlayerName = LocalName,
            HostMode = online ? PlayHostMode.Inline : PlayHostMode.Thread, Bots = online ? 0 : 1,
        };
        _root = PlayRoot.Create(launcher with
        {
            Settings = settings, Render = true, Hud = true, TicksPerFrame = 0, Pilot = null,
            CreateSession = online ? clock => Join(settings, clock) : null,
        });
        _root.TreeExiting += () =>
        {
            _match?.Dispose();
            _match = null;
            _client?.Dispose();
            _client = null;
        };
        context.Tree.Root.AddChild(_root);
    }

    /// <summary>A dedicated server with one idle merc, and the rendered player's connection to it.</summary>
    private PlaySession Join(PlaySettings settings, IClock clock)
    {
        const string options = "?GameMode=5?TimeLimit=10?LivesATT=1?LivesDEF=1?TimesRespawnsATT=10";
        var network = new SimLinkNetwork(clock, 1, SimLinkProfile.Ping100);
        _match = new BotMatch(new BotMatchSettings
        {
            Map = Map, GameOptions = options, Maps = MapCatalog.CreateDefault(),
            Bots = [new BotSpec("Merc", BotTeam.Merc, static () => new IdleBrain())],
        }, network.Bind, "server", clock.NowMicroseconds);
        MapCatalog maps = MapCatalog.CreateDefault();
        string folder = maps.FindFolder(Map)!;
        var loader = new PlayMapLoader(SvMap.Load(folder), options, PlayMapLoader.FindCharsDir(folder));
        loader.Register(maps);
        _client = new ClientSession(network.Bind("rendered-player"), "server", clock.NowMicroseconds,
            new ClientSettings { PlayerName = LocalName, LoginOptions = "?Team=0", Maps = maps, Gameplay = true, InstallGameplayServices = false },
            ownsTransport: true);
        return new PlaySession(settings, clock, _client, maps, folder, loader, now => _match?.Step(now));
    }

    private SmokeResult Play(PlaySession session, SPlayerController pc, PlayInput input)
    {
        float now = pc.Level.TimeSeconds;
        switch (_phase)
        {
            case 0 when TestRange.Walking(pc) && pc.GameReplicationInfo?.bMatchHasBegun == true:
                input.RequireCapture = false;
                input.CapturePointer = false;
                if (session.Bots is { } bots) bots.Stopped = true;
                _keys = KeyPilot.Attach(_root!);
                ServerHost server = online ? _match!.Server : session.Host;
                LastLife(server);
                TestRange.Place(server, Local, Edge, East);
                TestRange.Face(pc, East);
                Next();
                break;
            case 1 when _keys!.Ready && Waited(2) && TestRange.Walking(pc):
                if (pc.SBPawn is not { } pawn || (pawn.Location - Edge).Size() > 150f) return Finish("the spy is not at the edge: " + pc.Pawn?.Location);
                if (pc.PlayerReplicationInfo?.NumLives != 1) return Finish("not the last life: " + pc.PlayerReplicationInfo?.NumLives);
                _body = pawn;
                Shot("edge");
                if (!_keys.Press("BT_Up")) return Finish("no key is bound to walk forward");
                Next();
                break;
            case 2 when _body!.Physics == EPhysics.PHYS_Falling:
                _keys!.ReleaseAll();
                Next();
                break;
            case 3 when _body!.Location.Z < Edge.Z - 900f:
                if (_body.Health <= 0) return Finish("the spy died in the air");
                Shot("before impact");
                Next();
                break;
            case 4 when _body!.Health <= 0:
                _died = now;
                Next();
                break;
            case 5:
                bool shown = _root!.Hud!.EndGame?.Shown is not null;
                if (_body!.PawnAnim[0].Sequence == NAME_FallDeath) _deathFrames++;
                if (shown || pc.bLineEffect)
                {
                    float after = now - _died;
                    // A frame may run the tick that is due just before the exact moment.
                    if (after < ResultHold - 0.05f) return Finish(Text($"the result came {after:0.00} s after the death"));
                    if (_shot < Moments.Length) return Finish("the result came before every moment was seen");
                    if (_deathFrames < _framesBeforeResult / 2)
                        return Finish($"the falling death played in {_deathFrames} of {_framesBeforeResult} frames before the result");
                    if (!shown || !pc.bLineEffect) return Finish("the banner and the end music did not start together");
                    if (_root.Hud.EndGame!.Shown != Hud.EndGamePage.YouLose) return Finish("the banner is " + _root.Hud.EndGame.Shown);
                    _log.Add(Text($"result {after:0.00} s after the death, falling death in {_deathFrames} of {_framesBeforeResult} frames"));
                    Next();
                    break;
                }

                _framesBeforeResult++;
                if (now - _died > ResultHold + 1.5f) return Finish("no result came");
                if (_shot < Moments.Length && now - _died >= Moments[_shot].After) Shot(Moments[_shot++].Label);
                break;
            case 6 when Waited(1):
                Shot("banner");
                return Finish(null);
        }

        return SmokeResult.Running;
    }

    /// <summary>On the server: the spy has one life left and is hurt.</summary>
    private static void LastLife(ServerHost server)
    {
        Action<ServerHost>? once = null;
        once = host =>
        {
            host.BeforeWorldTick -= once;
            if (Local(host) is not { PlayerReplicationInfo: { } pri, Level.Game: SGameInfo game }) return;
            pri.NumLives = 1;
            if (Local(host)?.Pawn is { } pawn) pawn.Health = Health;
            game.UpdateTeamNumLives();
        };
        server.BeforeWorldTick += once;
    }

    /// <summary>The server's controller of the rendered player.</summary>
    private static SPlayerController? Local(ServerHost host)
    {
        for (Controller? c = host.World.Level.Info.ControllerList; c is not null; c = c.nextController)
            if (c is SPlayerController { PlayerReplicationInfo.PlayerName: LocalName } pc) return pc;
        return null;
    }

    /// <summary>One line for each change of what the player's machine shows.</summary>
    private void Trace(SPlayerController pc)
    {
        string line = $"{pc.GetStateName()} {_body?.Physics} {_body?.PawnAnim[0].Sequence} health {_body?.Health} behind {pc.bBehindView} " +
            $"ended {pc.bGameEnded} banner {_root!.Hud!.EndGame?.Shown ?? "none"} music {pc.bLineEffect}";
        if (line == _last) return;
        _last = line;
        GD.Print(Text($"SVM_LAST_LIFE {pc.Level.TimeSeconds:0.00} z {_body?.Location.Z:0} ") + line);
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private bool Waited(double seconds) => Time.GetTicksMsec() - _since > seconds * 1000;

    private void Next()
    {
        _phase++;
        _since = Time.GetTicksMsec();
    }

    private void Shot(string label) => TestRange.Shot(_root, Name, _phase, _shot + " " + label);

    private SmokeResult Finish(string? failure)
    {
        if (failure is not null) Shot("failed");
        _result = failure is null ? SmokeResult.Pass(string.Join("; ", _log)) : SmokeResult.Fail($"phase {_phase}: {failure}");
        _teardown = 0;
        _keys?.ReleaseAll();
        _root?.QueueFree();
        return SmokeResult.Running;
    }
}
