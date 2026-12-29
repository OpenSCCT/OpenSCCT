using System;
using System.Globalization;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=play-climb --svm-play=&lt;map&gt; --start-at=x,y,z,yaw</c>: a spy placed before a pipe holds forward,
/// climbs it and goes on over its end. It passes when he leaves the pipe for a ledge or a floor. With SVM_PLAY_SHOTS it
/// saves the window on the way.
/// </summary>
public sealed class PlayClimbSmoke : PlaySmoke
{
    public const string TestName = "play-climb";

    private const float StuckSeconds = 4f;

    private bool _hooked, _climbed;
    private int _ticks, _still, _after;
    private float _start, _best = float.MinValue;
    private string _state = "", _seen = "";

    public override string Name => TestName;

    protected override int MaxTicks => 6000;

    protected override string MapFor(SmokeContext context) => context.App.Options.PlayMap ?? Map;

    protected override (FVector Location, FRotator Rotation)? StartAtFor(SmokeContext context) => context.App.Options.PlayStartAt;

    protected override (FVector Spot, FVector Face)? Target(SPlayerController pc) => null;

    protected override SmokeResult? Check(PlayRoot root, ScriptedPilot pilot)
    {
        PlaySession session = root.Session!;
        if (session.LocalPawn is not { } pawn || session.LocalController is not { } pc)
        {
            return null;
        }

        if (!_hooked)
        {
            _hooked = true;
            _start = pawn.Location.Z;
            session.BeforeClientTick = (s, _) => s.Input.Set("BT_Up", _after < 40);
        }

        _ticks++;
        string state = pc.GetStateName().ToString();
        if (state != _state)
        {
            _state = state;
            _seen += ">" + state;
            SaveShot(string.Create(CultureInfo.InvariantCulture, $"-{_ticks:D4}-{state}"));
        }
        else if (_ticks % 60 == 0 || (_climbed && _ticks % 8 == 0))
        {
            SaveShot(string.Create(CultureInfo.InvariantCulture, $"-{_ticks:D4}"));
        }

        bool on = state == "s_OnPipe";
        if (on)
        {
            _still = pawn.Location.Z > _best + 0.5f ? 0 : _still + 1;
            _best = MathF.Max(_best, pawn.Location.Z);
            if (_still > StuckSeconds * 60f && _best > _start + 200f)
            {
                return SmokeResult.Fail($"stuck at {pawn.Location} after {_best - _start:F0} up: {_seen}");
            }
        }

        _climbed |= !on && _best > float.MinValue;
        return _climbed && ++_after > 200
            ? SmokeResult.Pass(string.Create(CultureInfo.InvariantCulture, $"climbed {_best - _start:F0}, now {state} at {pawn.Location}: {_seen}"))
            : null;
    }
}
