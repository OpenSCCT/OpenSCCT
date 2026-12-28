using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.Combat;
using Xunit;

namespace OpenScct.Game.Tests.Equipment;

/// <summary>What a modified client can ask of its gadgets, through the server's receive path.</summary>
public sealed class OwnerGadgetCallTests
{
    private readonly CombatScene _scene = new(ENetMode.NM_ListenServer);
    private readonly RecordingCombatNet _net = new();
    private SPlayerController _pc = null!;
    private SBasePawn _pawn = null!;

    /// <summary>Counts what the checks refuse.</summary>
    private sealed class Watch(CombatScene scene) : IOwnerCallWatch
    {
        public readonly System.Collections.Generic.List<OwnerCheck> Refusals = new();

        public float Now => scene.World.Level.WorldTimeSeconds;

        public float Stall { get; set; }

        public void Refused(OwnerCheck check) => Refusals.Add(check);

        public void Measured(OwnerCheck check, float value)
        {
        }
    }

    private Watch _watch = null!;

    private T Rig<T>(T gadget)
        where T : SGadget
    {
        // The wall faces the player 40 uu in front of him.
        GadgetKit.Walls(_scene, GadgetKit.WallAt(40f));
        _scene.Level.SetService<ICombatNet>(_net);
        _watch = new Watch(_scene);
        _scene.Level.SetService<IOwnerCallWatch>(_watch);
        bool spy = gadget is SGadNoiseEmitter or SGadStickyCam or SSpyBulletLauncher or SGadSmokeGrenade;
        (_pc, _pawn) = _scene.Player(spy, new FVector(0f, 0f, 100f));
        if (spy)
        {
            GadgetKit.Shocker(_scene, _pawn);
        }

        T g = GadgetKit.Gadget(_scene, _pawn, gadget);
        g.Charge = 3;
        _pc.Player = new SimNetConnection();
        return g;
    }

    private void Send(string function, CombatCall call) => _pc.ReceiveCombatCall(call with { Function = new Name(function) }, true);

    private static readonly FRotator Back = new(0, 32768, 0);

    private void Mine(SGadMultiMinesLauncher g, FVector? at = null, string? path = null, Actor? placer = null) => Send("SpawnMine",
        new CombatCall { Target = g, Name1 = new Name(path ?? g.MineClass[0].Path!), Actor1 = placer ?? _pawn, Vector1 = at ?? new FVector(35f, 0f, 120f), Rotation = Back });

    private void Snare(SGadNoiseEmitter g, FVector? at = null) => Send("SpawnNoiseEmitter",
        new CombatCall { Target = g, Name1 = new Name(g.NoiseEmitterClass.Path!), Actor1 = _pawn, Vector1 = at ?? new FVector(40f, 0f, 120f), Rotation = Back });

    private void Cam(SGadStickyCam g, FVector? at = null, string? path = null, int doses = -1) => Send("ServerSpawnStickyCam",
        new CombatCall { Target = g, Name1 = new Name(path ?? g.StickyCamClass.Path!), Vector1 = at ?? new FVector(37f, 0f, 120f), Rotation = Back, Int1 = doses });

    private int Count<T>()
        where T : Actor => GadgetKit.All<T>(_scene).Count;

    [Fact]
    public void AnHonestMineIsPlacedAndCostsOneCharge()
    {
        var g = Rig(new SGadMultiMinesLauncher());
        Send("ServerDecCharge", new CombatCall { Target = g, Int1 = 1 });
        Mine(g);
        Assert.Equal(1, Count<SMines>());
        Assert.Equal(2, g.Charge);
        Assert.Equal(2, g.ChargeLeft);
    }

    [Fact]
    public void MinesCostChargesThatTheOwnerDoesNotReport()
    {
        var g = Rig(new SGadMultiMinesLauncher());
        g.iNbMineMax = 100;
        for (int i = 0; i < 10; i++)
        {
            Mine(g, new FVector(35f, i * 20f - 60f, 120f));
            _scene.Run(g.RefireRate + 0.1f);
        }

        Assert.Equal(3, Count<SMines>());
    }

    [Fact]
    public void TheMineLimitAndTheRefireTimeAreTheServers()
    {
        var g = Rig(new SGadMultiMinesLauncher());
        g.Charge = 100;
        g.iNbMineMax = 4;
        for (int i = 0; i < 10; i++) Mine(g, new FVector(35f, i * 15f - 60f, 120f));
        Assert.InRange(Count<SMines>(), 1, 3);
        for (int i = 0; i < 10; i++)
        {
            _scene.Run(g.RefireRate + 0.1f);
            Mine(g, new FVector(35f, i * 15f - 60f, 140f));
        }

        Assert.Equal(4, Count<SMines>());
    }

    [Fact]
    public void AMineOnlyGoesOnAWallWithinReach()
    {
        var g = Rig(new SGadMultiMinesLauncher());
        Mine(g, new FVector(35f, 600f, 120f));   // Far along the wall.
        Mine(g, new FVector(85f, 0f, 120f));     // Behind the wall.
        Mine(g, new FVector(-60f, 0f, 120f));    // In the air.
        Assert.Equal(0, Count<SMines>());
    }

    [Fact]
    public void AMineLauncherSpawnsNothingButItsOwnMinesForItsOwnOwner()
    {
        var g = Rig(new SGadMultiMinesLauncher());
        (_, SBasePawn other) = _scene.Player(false, new FVector(0f, 50f, 100f));
        int actors = _scene.Level.AllActors<Actor>().Count();
        Mine(g, path: "SBase.SProjFrag");
        Mine(g, path: "SBase.SPAWNDEFENSE");
        Mine(g, placer: other);
        Assert.Equal(actors, _scene.Level.AllActors<Actor>().Count());
    }

    [Fact]
    public void MinesDoNotPileUpOnOneSpot()
    {
        var g = Rig(new SGadMultiMinesLauncher());
        g.iNbMineMax = 10;
        for (int i = 0; i < 5; i++)
        {
            Mine(g);
            _scene.Run(g.RefireRate + 0.1f);
        }

        // The second can be an honest one, placed before the first was on his screen.
        Assert.Equal(2, Count<SMines>());
    }

    [Fact]
    public void AChargeReportCannotGoBelowZeroAndAGrantCannotBeInvented()
    {
        var g = Rig(new SGadMultiMinesLauncher());
        Send("ServerAddCharge", new CombatCall { Target = g, Int1 = 500 });
        Send("FullReload", new CombatCall { Target = g });
        Assert.Equal(3, g.Charge);
        for (int i = 0; i < 9; i++) Send("ServerDecCharge", new CombatCall { Target = g, Int1 = 1 });
        Assert.Equal(0, g.Charge);
        Send("FullReload", new CombatCall { Target = g });
        Assert.Equal(0, g.Charge);
    }

    [Fact]
    public void APickedUpMineGivesExactlyOneChargeBack()
    {
        var g = Rig(new SGadMultiMinesLauncher());
        g.Charge = 1;
        var mine = _scene.Level.Spawn<SMineProx>()!;
        _pc.ReloadMine(mine);
        Assert.Equal(1, g.Charge);
        Send("ServerAddCharge", new CombatCall { Target = g, Int1 = 1 });
        Send("ServerAddCharge", new CombatCall { Target = g, Int1 = 1 });
        Assert.Equal(2, g.Charge);
    }

    [Fact]
    public void ASnareNeedsAChargeAPistolAndASurface()
    {
        var g = Rig(new SGadNoiseEmitter());
        Snare(g, new FVector(-500f, 0f, 120f));
        Snare(g, new FVector(95f, 0f, 120f));
        Assert.Equal(0, Count<SNoiseEmitter>());
        for (int i = 0; i < 6; i++)
        {
            Snare(g);
            _scene.Run(g.RefireRate + 0.1f);
        }

        Assert.Equal(3, Count<SNoiseEmitter>());
        g.Charge = 50;
        _pawn.WeaponLoaded = 0;
        _scene.Run(2f);
        _pc.GotoState(new Name("s_ZipLine"));
        Snare(g);
        Assert.InRange(Count<SNoiseEmitter>(), 0, 3);
    }

    [Fact]
    public void AStickyCamIsTheGadgetsOwnWithItsOwnGasAndCostsACharge()
    {
        var g = Rig(new SGadStickyCam());
        Cam(g, path: "SBase.SCamNetwork");
        Cam(g, new FVector(95f, 0f, 120f));
        Assert.Equal(0, Count<SStickyCam>());
        Cam(g, doses: 500);
        SStickyCam cam = Assert.Single(GadgetKit.All<SStickyCam>(_scene));
        Assert.Equal(1, cam.Smoke_NbDoses);
        Assert.Equal((3, 2), (g.Charge, g.ChargeLeft));
        for (int i = 0; i < 9; i++)
        {
            _scene.Run(g.RefireRate + 0.1f);
            Cam(g, new FVector(37f, 20f * i - 90f, 120f));
        }

        // A new cam replaces the one in use, so the server's word to the owner counts them.
        Assert.Equal(3, _net.ToClients.Count(c => c.Call.Function == new Name("TellClientToDecCharge")));
        Assert.Equal(OwnerCheck.GadgetCharge, _watch.Refusals[^1]);

        // The honest owner reports the charge after the server's word that the cam was made.
        for (int i = 0; i < 3; i++) Send("ServerDecCharge", new CombatCall { Target = g, Int1 = 1 });
        Assert.Equal(0, g.Charge);
        Assert.Equal(0, g.ChargeLeft);
    }

    [Fact]
    public void ASpyBulletNeedsAChargeAndTheRefireTime()
    {
        var g = Rig(new SSpyBulletLauncher());
        void Shoot() => Send("ThrowBullet", new CombatCall { Target = g, Vector1 = new FVector(30f, 0f, 120f), Vector2 = new FVector(15000f, 0f, 120f) });
        g.Charge = 50;
        for (int i = 0; i < 20; i++) Shoot();
        Assert.InRange(50 - g.Charge, 1, 4);
        g.Charge = 3;
        for (int i = 0; i < 5; i++)
        {
            _scene.Run(g.RefireRate + 0.1f);
            Shoot();
        }

        Assert.Equal(0, g.Charge);
        Assert.InRange(Count<SProjMarqueurSpy>(), 4, 7);
    }

    [Fact]
    public void ASpyBulletFromBehindTheWallStartsAtTheHand()
    {
        var g = Rig(new SSpyBulletLauncher());
        Send("ThrowBullet", new CombatCall { Target = g, Vector1 = new FVector(100f, 0f, 120f), Vector2 = new FVector(15000f, 0f, 120f) });
        Assert.InRange(Assert.Single(GadgetKit.All<SProjMarqueurSpy>(_scene)).Location.X, 30f, 45f);
    }

    [Theory]
    [InlineData(200f, 0f)]    // Beyond the wall.
    [InlineData(-900f, 0f)]   // Far behind.
    public void AGrenadeStartsAtTheThrower(float x, float y)
    {
        var g = Rig(new SGadFragGrenade());
        Send("ThrowGren", new CombatCall { Target = g, Int1 = 1_000_000, Vector1 = new FVector(x, y, 120f), Rotation = new FRotator(0, 32768, 0) });
        SProjFrag frag = Assert.Single(GadgetKit.All<SProjFrag>(_scene));
        Assert.True(FVector.Dist(frag.Location, _pawn.Location) < 120f, $"at {frag.Location}");
        Assert.True(frag.Velocity.Size() < 5000f, $"speed {frag.Velocity.Size()}");
    }

    [Fact]
    public void ARunOfGrenadesKeepsTheRefireTime()
    {
        var g = Rig(new SGadFragGrenade());
        g.Charge = 50;
        for (int i = 0; i < 20; i++)
            Send("ThrowGren", new CombatCall { Target = g, Int1 = 500, Vector1 = new FVector(0f, 0f, 130f), Rotation = new FRotator(0, 32768, 0) });
        Assert.InRange(50 - g.Charge, 1, 4);
    }

    [Fact]
    public void AGiftCostsTheGiverAndNeedsAMateBesideHim()
    {
        var g = Rig(new SGadSmokeGrenade());
        (SPlayerController matePc, SBasePawn mate) = _scene.Player(true, new FVector(0f, 100f, 100f));
        matePc.Player = new SimNetConnection();
        GadgetKit.Gadget(_scene, mate, new SGadSmokeGrenade()).Charge = 0;
        int Gifts() => _net.ToClients.Count(c => c.Call.Function == new Name("TellClientToAddGadgetCharge"));
        for (int i = 0; i < 10; i++) Send("AskServerGiveObjectToPawn", new CombatCall { Target = g, Actor1 = mate, Int1 = 100 });
        Assert.Equal(3, Gifts());
        Assert.All(_net.ToClients.Where(c => c.Call.Function == new Name("TellClientToAddGadgetCharge")), c => Assert.Equal(1, c.Call.Int2));
        for (int i = 0; i < 3; i++) Send("ServerDecCharge", new CombatCall { Target = g, Int1 = 1 });
        g.Charge = 3;
        mate.Location = new FVector(0f, 5000f, 100f);
        _scene.Run(2f);
        Send("AskServerGiveObjectToPawn", new CombatCall { Target = g, Actor1 = mate, Int1 = 1 });
        Assert.Equal(3, Gifts());
    }

    [Fact]
    public void AnEndlessCloakEndsOnTheServer()
    {
        Rig(new SGadSmokeGrenade());
        _pawn.WeaponLoaded = 0;
        Send("SetDesiredGlassValue", new CombatCall { Target = _pawn, Int1 = 255, Float1 = 1f });
        _scene.Run(12.5f);
        Assert.Equal(255, _pawn.DesiredGlassEffect);   // An honest battery lasts this long.
        _scene.Run(8f);
        Assert.Equal(0, _pawn.DesiredGlassEffect);
    }

    [Fact]
    public void AChaffedTorchCannotBeRepairedByItsOwner()
    {
        var torch = Rig(new SGadTorche());
        torch.Malfunction(5f);
        Send("Malfunction", new CombatCall { Target = torch, Float1 = 0.01f });
        _scene.Run(1f);
        Assert.True(torch.IsInState("s_Malfunction"));
        Send("Malfunction", new CombatCall { Target = torch, Float1 = 6f });
        _scene.Run(4.5f);
        Assert.True(torch.IsInState("s_Malfunction"));
    }

    [Fact]
    public void APlayerTurnsOnlyTheCameraHeLooksThrough()
    {
        Rig(new SGadStickyCam());
        var cam = _scene.Level.Spawn<SStickyCam>()!;
        int yaw = cam.iReplicatedYaw;
        Send("ServerUpdateOrientableRotation", new CombatCall { Actor1 = cam, Int1 = 5, Int2 = 77 });
        Assert.Equal(yaw, cam.iReplicatedYaw);
        _pawn.UsedObject = cam;
        Send("ServerUpdateOrientableRotation", new CombatCall { Actor1 = cam, Int1 = 5, Int2 = 77 });
        Assert.Equal(77, cam.iReplicatedYaw);
    }
}
