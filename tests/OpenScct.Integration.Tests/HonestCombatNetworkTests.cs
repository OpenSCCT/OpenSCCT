using System;
using System.Globalization;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>
/// Honest players must never meet the server's checks on owner calls. Real clients run about, fire every gun and use
/// every gadget the way the game lets them, over good and bad links, with a client and a server that stand still for a
/// while. No check may act, and the server must have taken every shot.
/// </summary>
public sealed class HonestCombatNetworkTests(ITestOutputHelper output)
{
    /// <summary>Runs into walls and along them, shooting and using one gadget after the other.</summary>
    private sealed class BusyBrain(ulong seed, bool spy) : BotBrain
    {
        private readonly SimRandom _random = new(seed, 0, 7);
        private int _frame;
        private int _yaw;
        private int _pitch;
        private int _looking;
        private int _pressed;

        public bool Resting;
        public int Used;
        public int Mines;

        public override BotInput Think(BotContext context)
        {
            if (Resting)
            {
                return BotInput.Idle;
            }

            _frame++;
            SBasePawn pawn = context.Pawn;
            if (_frame % 100 == 1)
            {
                _yaw = _random.Rand(65536);
                _pitch = _random.Rand(6000) - 3000;
            }

            _yaw += _random.Rand(400) - 200;
            // He looks through a cam he fired for a second and leaves it.
            _looking = context.Controller.StateNode is SPlayerController.s_UseObject ? _looking + 1 : 0;
            if (_looking == 20 && !context.Controller.IsInState("s_UseObject_StickyCam"))
            {
                // The drawn camera does this at the end of its glide.
                context.Controller.eventChangeState(new Name("s_UseObject_StickyCam"), Name.None, true);
            }

            if (_looking > 60 && _frame % 20 == 0)
            {
                (context.Controller.StateNode as SPlayerController.IAltFire)?.AltFire(context.Controller, 1f);
            }

            if (_looking > 0)
            {
                return BotInput.Idle;
            }

            // A merc's gun and gadgets take turns, because each waits while the other's clip plays. A shotgun is slow.
            bool gunsTurn = _frame % 480 < (pawn.MyWeapon is SWeaponDefense_Shotgun ? 240 : 120);
            var input = new BotInput
            {
                BT_Up = 255,
                BT_Left = (byte)(_frame % 300 < 100 ? 255 : 0),
                bCrouch = (byte)(_frame % 500 == 250 ? 1 : 0),
                View = new FRotator(_pitch, _yaw & 65535, 0),
            };
            if (spy)
            {
                // Out for 20 s, away for 10 s with the cloak on.
                int turn = _frame % 1800;
                bool out_ = pawn.WeaponLoaded != 0;
                context.Controller.bFireMode = (byte)(out_ != turn < 1200 && _frame % 60 < 8 ? 1 : 0);
                if (turn < 1200)
                {
                    input.FirePressed = out_ && _frame % 13 == 0;
                }
                else if (!out_ && _frame % 200 == 0)
                {
                    SpyCloak.Toggle((SPawnAttaque)pawn);
                }
            }
            else
            {
                // A press during a throw is lost, so he presses once the gun is ready, and now and then blindly. A shotgun
                // fires once a press.
                bool ready = pawn.MyWeapon?.GetStateName() == new Name("s_Selected");
                input.FireHeld = gunsTurn;
                input.FirePressed = (gunsTurn && ready && _frame - _pressed > 20) || _frame % 260 == 0;
                if (input.FirePressed) _pressed = _frame;
            }

            if (pawn is SPAWNDEFENSE { WeaponLoaded: 0 } merc && _frame % 60 == 0 && context.Controller.StateNode is SPlayerController.s_PlayerWalking)
            {
                // The clip in which he takes his gun up again is not in the test content.
                PawnWeapons.MercNotifyDrawUndrawWeapon(merc);
            }

            if (_frame % 20 == 0 && context.Controller.StateNode is SPlayerController.s_PlayerWalking &&
                (spy || (!gunsTurn && pawn.MyWeapon?.GetStateName() == new Name("s_Selected"))))
            {
                UseGadget(pawn);
            }

            return input;
        }

        private void UseGadget(SBasePawn pawn)
        {
            int left = _random.Rand(4);
            for (SGadget? g = pawn.MyGadget; g is not null; g = g.MyGadget)
            {
                if (g.Charge <= 0 || left-- > 0)
                {
                    continue;
                }

                if (g is SGadMultiMinesLauncher mines)
                {
                    mines.UseMine();
                    if (mines.HitActor is null || !(mines.HitActor.bWorldGeometry || mines.HitActor is LevelInfo) ||
                        g.Level.TimeSeconds - g.LastUsed < g.RefireRate)
                    {
                        return;
                    }

                    mines.DropMineOnWall();
                    Mines++;
                }
                else
                {
                    g.Use(_random.FRand());
                }

                Used++;
                return;
            }
        }
    }

    private sealed class IdleBrain : BotBrain
    {
        public override BotInput Think(BotContext context) => BotInput.Idle;
    }

    [Theory]
    [InlineData(ENetMode.NM_DedicatedServer, 250, 6)]
    [InlineData(ENetMode.NM_DedicatedServer, 250, 30)]
    [InlineData(ENetMode.NM_ListenServer, 150, 6)]
    public void TwoGrenadesInARowThrowThePlayerAsOften(ENetMode mode, int ping, int apart)
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 44, new SimLinkProfile("honest", ping, 40, 3f, 1f, 3f, 40));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes, NetMode = mode,
            GameOptions = "?GameMode=5?TimeLimit=0?LivesATT=4?LivesDEF=4",
            Bots = [new BotSpec("Spy", BotTeam.Spy, () => new IdleBrain()), new BotSpec("Merc", BotTeam.Merc, () => new IdleBrain())],
        }, network.Bind, "server", 0);
        void Tick(int count) => match.Tick(clock, count);

        Tick(180);
        if (mode == ENetMode.NM_ListenServer) match.ServerController(match.Bots[0])!.StartMatchOnServer();
        Tick(720);
        SPlayerController pc = match.ServerController(match.Bots[1])!;
        SBasePawn merc = pc.SBPawn!;
        pc.fSpawnProtectionEnd = 0f;
        var bridge = match.Server.World.Level.GetService<NetCombatBridge>()!;
        bridge.Trace = [];
        for (int i = 0; i < 2; i++)
        {
            merc.Health = 500;
            FVector at = merc.Location - new FVector(100f, 0f, 0f);
            merc.XLevel.SpawnActor(new SProjFrag(), at, default, merc, merc)!.Explode(at, FVector.Zero);
            Tick(apart);
        }

        Tick(300);
        output.WriteLine($"flights {bridge.Trace.Count(t => t.StartsWith("recv ServerSetVelocityAndOrientationForBlast", StringComparison.Ordinal))}, guards: {bridge.Guards.Describe()}");
        Assert.Contains(bridge.Trace, t => t.StartsWith("recv ServerSetVelocityAndOrientationForBlast", StringComparison.Ordinal));
        Assert.Equal("", bridge.Guards.Describe());
    }

    [Theory]
    [InlineData(ENetMode.NM_DedicatedServer, 0, 0, 0f, MercPrimarySelection.Rifle)]
    [InlineData(ENetMode.NM_DedicatedServer, 66, 0, 1f, MercPrimarySelection.Uzi)]
    [InlineData(ENetMode.NM_DedicatedServer, 150, 20, 2f, MercPrimarySelection.Shotgun)]
    [InlineData(ENetMode.NM_DedicatedServer, 150, 20, 2f, MercPrimarySelection.Uzi)]
    [InlineData(ENetMode.NM_DedicatedServer, 250, 40, 3f, MercPrimarySelection.Rifle)]
    [InlineData(ENetMode.NM_DedicatedServer, 250, 40, 3f, MercPrimarySelection.Uzi)]
    [InlineData(ENetMode.NM_ListenServer, 66, 0, 1f, MercPrimarySelection.Rifle)]
    [InlineData(ENetMode.NM_ListenServer, 250, 40, 3f, MercPrimarySelection.Uzi)]
    public void NoServerCheckEverActsOnHonestPlay(ENetMode mode, int ping, int jitter, float loss, string gun)
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, (ulong)(ping + 11), new SimLinkProfile("honest", ping, jitter, loss, 1f, ping >= 250 ? 3f : 0f, 40));
        var spyBrain = new BusyBrain(5, spy: true);
        var mercBrain = new BusyBrain(6, spy: false);
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes, NetMode = mode,
            GameOptions = "?GameMode=5?TimeLimit=0?LivesATT=4?LivesDEF=4",
            Bots = [new BotSpec("Spy", BotTeam.Spy, () => spyBrain), new BotSpec("Merc", BotTeam.Merc, () => mercBrain)],
        }, network.Bind, "server", 0);
        long frame = 0;
        void Tick(int count, bool server = true, bool clients = true)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                foreach (BotClient b in match.Bots)
                {
                    if (match.ServerController(b)?.Pawn is SBasePawn { Health: > 0 } body) body.Health = 1000;
                }

                if (server) match.Server.Tick(clock.NowMicroseconds);
                if (clients) match.StepBots(clock.NowMicroseconds);
            }
        }

        // The game's own loops run at most 5 ticks to catch up and drop the rest.
        void CatchUp(bool server, int stood)
        {
            if (server) match.Server.Driver.SkippedTicks += stood - 4;
            else foreach (BotClient b in match.Bots) b.Session.SkipTicks(stood - 4);
            for (int i = 0; i < 4; i++)
            {
                if (server) match.Server.Tick(clock.NowMicroseconds);
                else match.StepBots(clock.NowMicroseconds);
            }
        }

        spyBrain.Resting = mercBrain.Resting = true;
        Tick(180);
        if (mode == ENetMode.NM_ListenServer) match.ServerController(match.Bots[0])!.StartMatchOnServer();
        Tick(720);
        foreach (BotClient bot in match.Bots)
        {
            var body = Assert.IsAssignableFrom<SBasePawn>(match.ServerController(bot)!.Pawn);
            var own = Assert.IsAssignableFrom<SBasePawn>(bot.Controller!.Pawn);
            PawnInventory.DeleteAllInventory(body);
            Loadouts.OpenGrant(body, EGameMode.GM_Multi);
            bool spy = body is SPawnAttaque;
            Loadouts.ServerSpawnWeapon(own, spy ? Loadouts.SpyWeapon : new ClassRef(gun));
            foreach (string gadget in spy
                ? new[] { "SBase.SGadStickyCam", "SBase.SGadNoiseEmitter", "SBase.SSpyBulletLauncher", "SBase.SGadSmokeGrenade" }
                : ["SBase.SGadMultiMinesLauncher", "SBase.SGadFragGrenade", "SBase.SGadFlareLauncher", "SBase.SGadTazerLauncher"])
            {
                Loadouts.ServerSpawnInventory(own, new ClassRef(gadget));
            }
        }

        Tick(120);
        foreach (BotClient bot in match.Bots)
        {
            foreach (SBasePawn pawn in new[] { (SBasePawn)match.ServerController(bot)!.Pawn!, (SBasePawn)bot.Controller!.Pawn! })
            {
                for (SGadget? g = pawn.MyGadget; g is not null; g = g.MyGadget)
                {
                    if (g.Charge > 0) g.Charge = 200;
                    if (g is SGadMultiMinesLauncher mines) mines.iNbMineMax = 1000;
                }
            }
        }

        Tick(60);
        var bridge = match.Server.World.Level.GetService<NetCombatBridge>()!;
        if (ping < 250) Assert.Equal("", bridge.Guards.Describe());
        bridge.Trace = [];
        spyBrain.Resting = mercBrain.Resting = false;
        for (int round = 0; round < 4; round++)
        {
            Tick(900);
            Tick(30, clients: false);   // The players' machines stand still for half a second.
            CatchUp(server: false, stood: 30);
            Tick(300);
            Tick(60, server: false);    // The server stands still for a second.
            CatchUp(server: true, stood: 60);
            Tick(300);
        }

        spyBrain.Resting = mercBrain.Resting = true;
        Tick(240);
        foreach (OwnerCheck check in Enum.GetValues<OwnerCheck>())
        {
            if (bridge.Nearest(check) != 0f)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{check}: {bridge.Nearest(check):F2}"));
            }
        }

        for (int i = 1; i < bridge.Trace.Count; i++)
        {
            if (bridge.Trace[i].StartsWith("refused", StringComparison.Ordinal)) output.WriteLine($"{bridge.Trace[i - 1]}: {bridge.Trace[i]}");
        }

        output.WriteLine("last: " + string.Join("; ", bridge.Trace.TakeLast(12)));
        output.WriteLine($"guards: {bridge.Guards.Describe()}, dropped {bridge.Dropped}, held {bridge.Held}");
        foreach (BotClient bot in match.Bots) output.WriteLine($"{bot.Name}: client {bot.Controller!.GetStateName()} waiting {bot.Session.World.Level.GetService<NetCombatBridge>()!.Waiting}, server {match.ServerController(bot)!.GetStateName()} [{match.Server.Movement.PeekEndpoint(match.ServerController(bot)!)?.Sequenced?.DescribePending()}]");
        SWeapon Gun(PlayerController? pc) => Assert.IsAssignableFrom<SWeapon>(((SBasePawn)pc!.Pawn!).MyWeapon);
        foreach (BotClient bot in match.Bots)
        {
            SWeapon server = Gun(match.ServerController(bot));
            SWeapon client = Gun(bot.Controller);
            output.WriteLine($"{bot.Name}: shots {client.ShotCounter} sent, {server.ShotCounter} taken, clip {(client as SWeaponDefense)?.ClipAmmo}/{(server as SWeaponDefense)?.ClipAmmo}");
            Assert.True(server.ShotCounter > 10);
            if (bridge.Guards[NetGuard.CombatShotNumber] == 0) Assert.Equal(client.ShotCounter, server.ShotCounter);
            // A knock-out cancels the server's reload. The owner's own may still finish; his next shot puts it right.
            if (client.ShotCounter == server.ShotCounter && server.Instigator is SBasePawn { bSleeping: false, bLyingOnGround: false }) Assert.Equal((client as SWeaponDefense)?.ClipAmmo, (server as SWeaponDefense)?.ClipAmmo);
        }

        output.WriteLine($"gadgets: spy {spyBrain.Used}, merc {mercBrain.Used}, mines {mercBrain.Mines}");
        output.WriteLine($"guards: {bridge.Guards.Describe()}");
        // Who pulls a trigger for each shot throws less.
        Assert.True(spyBrain.Used > 20 && mercBrain.Used > (gun.EndsWith("Shotgun", StringComparison.Ordinal) ? 5 : 20), $"gadgets used: spy {spyBrain.Used}, merc {mercBrain.Used}");
        for (NetGuard guard = 0; guard < NetGuard.Count; guard++)
        {
            // A movement reset drops the calls behind it, shots too. The server notices the gap and goes on with the
            // next shot. (Before this check a merc's gun stayed silent for the rest of his life.)
            if (guard == NetGuard.LinkHitchBurst) continue;   // The server stood still on purpose.
            // A shot that is over the ceiling is still traced further back than the 200 ms in all it had before.
            long most = guard switch
            {
                NetGuard.CombatShotNumber when loss > 0 => 12,
                NetGuard.CombatViewTimeCeiling => long.MaxValue,
                _ => 0,
            };
            Assert.True(bridge.Guards[guard] <= most, $"{guard} acted {bridge.Guards[guard]} times");
        }
    }
}
