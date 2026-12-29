using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;

namespace OpenScct.TestBots;

/// <summary>
/// One line for each life of a spy bot: how and where a merc first noticed him, the first hit, how near he came to an
/// objective, the hacks, and what ended it. It looks into both sides' heads, so it belongs to the test matches and
/// never to the bots (docs/AI.md, "Goal endings").
/// </summary>
public sealed class AiLifeTrace
{
    /// <summary>A merc this sure of a spy has noticed him.</summary>
    private const float Noticed = 0.5f;

    private sealed class Life
    {
        public SBasePawn Pawn = null!;
        public int Number;
        public float From;
        public string Spot = "-";
        public string Hit = "-";
        public float SpotAt = -1f;
        public float HitAt = -1f;
        public int Health;
        public int Hits;
        public string LastHitBy = "nothing";
        public float Nearest = float.MaxValue;
        public float HackSeconds;
        public int Hacks;
        public bool Hacking;
        public int HackedBefore;
        public bool WasNoticed;
        public int Notices;
        public FVector Last;
    }

    private readonly AiBotMatch _match;
    private readonly Dictionary<AiController, Life> _lives = new();
    private readonly Dictionary<AiController, int> _numbers = new();

    public AiLifeTrace(AiBotMatch match) => _match = match ?? throw new ArgumentNullException(nameof(match));

    /// <summary>The lives that are over, in the order they ended.</summary>
    public List<string> Lines { get; } = new();

    /// <summary>After each tick of the match.</summary>
    public void Step()
    {
        if (_match.Bots.World is not { } world) return;
        float now = world.Now;
        foreach (AiController bot in _match.Bots.Bots)
        {
            if (bot.Brain is not SpyAi spy) continue;
            var pawn = bot.Controller.Pawn as SBasePawn;
            bool alive = pawn is { Health: > 0, bDeleteMe: false };
            if (_lives.TryGetValue(bot, out Life? life) && (!alive || !ReferenceEquals(pawn, life.Pawn)))
            {
                End(bot, spy, life, now, "died after " + life.LastHitBy);
                _lives.Remove(bot);
                life = null;
            }

            if (!alive) continue;
            if (life is null)
            {
                int number = _numbers[bot] = _numbers.GetValueOrDefault(bot) + 1;
                _lives[bot] = life = new Life { Pawn = pawn!, Number = number, From = now, Health = pawn!.Health, HackedBefore = spy.Hacked };
            }

            Look(world, bot, spy, life, now);
        }
    }

    /// <summary>The round is over: the lives still going are written too.</summary>
    public void Finish()
    {
        foreach ((AiController bot, Life life) in _lives) End(bot, (SpyAi)bot.Brain!, life, _match.Bots.World!.Now, "alive");
        _lives.Clear();
    }

    private void Look(AiWorld world, AiController bot, SpyAi spy, Life life, float now)
    {
        SBasePawn pawn = life.Pawn;
        life.Last = pawn.Location;
        AiController? by = null;
        AiContact? contact = null;
        float distance = float.MaxValue;
        foreach (AiController other in _match.Bots.Bots)
        {
            if (other.Brain is not MercAi || other.Controller.Pawn is not SBasePawn { Health: > 0 } merc) continue;
            if (other.Memory.Find(pawn) is not { Confidence: >= Noticed } c) continue;
            float d = (merc.Location - pawn.Location).Size();
            if (d >= distance) continue;
            (by, contact, distance) = (other, c, d);
        }

        if (by is not null && !life.WasNoticed)
        {
            life.Notices++;
            if (life.SpotAt < 0f)
            {
                life.SpotAt = now;
                life.Spot = Scene(world, bot, spy, pawn, by, contact!, distance, now);
            }
        }

        life.WasNoticed = by is not null;
        if (pawn.Health < life.Health)
        {
            life.Hits++;
            // The dead state clears the list, so what hit him last is remembered here.
            life.LastHitBy = $"{bot.Controller.LastDamages[0].DamageType}";
            if (life.HitAt < 0f)
            {
                life.HitAt = now;
                life.Hit = by is null ? $"unnoticed {bot.Controller.LastDamages[0].DamageType} goal={SpyAi.GoalName(spy.Goal)}" : Scene(world, bot, spy, pawn, by, contact!, distance, now);
            }
        }

        life.Health = pawn.Health;
        foreach (SObjectiveTrigger t in world.Level.AllActors<SObjectiveTrigger>())
            if (t.bActive && !t.bDeleteMe) life.Nearest = MathF.Min(life.Nearest, (t.Location - pawn.Location).Size());
        bool hacking = spy.Goal == SpyAi.GHack && spy.Objective is SComputerObjectiveTrigger { bTriggering: true } && spy.AtTerminal;
        if (hacking)
        {
            life.HackSeconds += Sim.DeltaTime;
            if (!life.Hacking) life.Hacks++;
        }

        life.Hacking = hacking;
    }

    private static string Scene(AiWorld world, AiController bot, SpyAi spy, SBasePawn pawn, AiController by, AiContact contact, float distance, float now)
    {
        AiContact? mine = bot.Memory.Find(by.Controller.Pawn!);
        float objective = spy.Objective is { } o ? (o.Location - pawn.Location).Size() : -1f;
        return string.Create(CultureInfo.InvariantCulture,
            $"by={contact.Source} merc={MercAi.GoalName(by.Brain!.Goal).Replace(' ', '_')} d={distance:F0} light={world.LightAround(pawn.Location - new FVector(0f, 0f, pawn.CollisionHeight)):F2} v={pawn.Velocity.Size():F0} cr={(pawn.bIsCrouched ? 1 : 0)} phys={pawn.Physics} goal={SpyAi.GoalName(spy.Goal)} objective={objective:F0} sound={Sound(world, pawn, by)} knew={(mine is { Confidence: > 0.3f } ? mine.Visible ? "sees" : "believes" : "no")} at=({pawn.Location.X:F0},{pawn.Location.Y:F0},{pawn.Location.Z:F0})");
    }

    /// <summary>The loudest noise of the spy that merc hears this tick.</summary>
    private static string Sound(AiWorld world, SBasePawn pawn, AiController by)
    {
        string what = "-";
        float loudest = 0f;
        foreach (AiNoise noise in world.Noise.Noises)
        {
            if (!ReferenceEquals(noise.Instigator, pawn)) continue;
            float heard = AiNoiseBoard.Heard(world, noise, AiSight.Eye(by.Controller.SBPawn!), by.Difficulty);
            if (heard <= loudest) continue;
            loudest = heard;
            what = noise.FromMakeNoise ? "MakeNoise" : noise.What.ToString().Split('.')[^1];
        }

        return what;
    }

    private void End(AiController bot, SpyAi spy, Life life, float now, string end) => Lines.Add(string.Create(CultureInfo.InvariantCulture,
        $"LIFE {_match.Settings.Map} {_match.Settings.Seed} {bot.Controller.PlayerReplicationInfo?.PlayerName} #{life.Number} len={now - life.From:F0} end={end.Replace(' ', '_')} last=({life.Last.X:F0},{life.Last.Y:F0},{life.Last.Z:F0}) nearest={life.Nearest:F0} hacks={life.Hacks} hacksecs={life.HackSeconds:F1} hacked={spy.Hacked - life.HackedBefore} notices={life.Notices} hits={life.Hits} spot={(life.SpotAt < 0f ? -1f : life.SpotAt - life.From):F1} hit={(life.HitAt < 0f ? -1f : life.HitAt - life.From):F1} dead={now - (life.HitAt < 0f ? now : life.HitAt):F1} | SPOT {life.Spot} | HIT {life.Hit}"));
}
