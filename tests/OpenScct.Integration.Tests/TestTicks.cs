using OpenScct.Core;
using OpenScct.Net;
using OpenScct.TestBots;
using OpenScctGame.Play.Session;

namespace OpenScct.Integration.Tests;

/// <summary>Runs a session or a bot match some ticks further on the test's clock.</summary>
internal static class TestTicks
{
    public static void Tick(this PlaySession session, StepClock clock, int count = 1)
    {
        for (int i = 0; i < count; i++)
        {
            clock.NowMicroseconds += 1_000_000 / Sim.Hz;
            session.Step(clock.NowMicroseconds);
            session.Input.EndTick();
        }
    }

    public static void Tick(this BotMatch match, VirtualClock clock, int count = 1)
    {
        for (int i = 0; i < count; i++)
        {
            clock.NextTick();
            match.Step(clock.NowMicroseconds);
        }
    }

    /// <summary>Moves the clock to the start of the next simulation tick.</summary>
    public static void NextTick(this VirtualClock clock)
    {
        // A tick starts on a whole microsecond, rounded down.
        long tick = ((clock.NowMicroseconds * Sim.Hz) + 999_999) / 1_000_000;
        clock.AdvanceTo(VirtualClock.TickToMicroseconds(tick + 1, Sim.Hz));
    }
}
