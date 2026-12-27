using System;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.Combat;

/// <summary>The shotgun on a spy's real hit zones: what a shot does by distance and by how far off his middle it is aimed.</summary>
public sealed class ShotgunConsistencyTests(ITestOutputHelper output)
{
    /// <summary>Up close a shot at the middle of a healthy spy kills him whichever way he faces, on the first try.</summary>
    [Theory]
    [InlineData(100, 0)]
    [InlineData(200, 0)]
    [InlineData(300, 10)]
    [InlineData(450, 10)]
    public void AShotAtTheMiddleKillsUpClose(int distance, int aside) => Assert.All(Shots(distance, aside, 40), d => Assert.InRange(d, 100, 180));

    /// <summary>Further out the same aim keeps doing about the same.</summary>
    [Theory]
    [InlineData(600)]
    [InlineData(750)]
    public void FurtherOutTheSameAimDoesAboutTheSame(int distance)
    {
        int[] hurt = Shots(distance, 10, 40);
        Assert.InRange(hurt.Min(), 1, 99);
        Assert.True(hurt.Max() < hurt.Min() * 2, $"{hurt.Min()} to {hurt.Max()}");
    }

    /// <summary>A merc at a full run has to come closer: one shot kills at 200 uu and never at 450.</summary>
    [Fact]
    public void RunningCostsRange()
    {
        Assert.All(Shots(200, 0, 40, ShotgunDamage.WorstAccuracy), d => Assert.InRange(d, 100, 180));
        Assert.All(Shots(450, 0, 40, ShotgunDamage.WorstAccuracy), d => Assert.InRange(d, 40, 99));
    }

    [Fact]
    public void Survey()
    {
        output.WriteLine("dist: mean / min..max damage of 40 shots at the chest, off by 0, 10, 20, 30, 40 uu sideways");
        foreach ((string how, float accuracy) in ((string, float)[])[("still", .25f), ("walking", .58f), ("running", .7f)])
        foreach (int distance in (int[])[100, 200, 300, 450, 600, 750, 950, 1300])
            output.WriteLine($"{how,8} {distance,5}: " + string.Join("   ", ((int[])[0, 10, 20, 30, 40]).Select(off =>
            {
                int[] hurt = Shots(distance, off, 40, accuracy);
                return $"{hurt.Average(),5:F0} {hurt.Min(),3}..{hurt.Max(),-3}";
            })));
    }

    private static int[] Shots(int distance, int aside, int count, float accuracy = .25f)
    {
        var scene = new CombatScene(ENetMode.NM_Standalone);
        var (_, merc) = scene.Player(false, new FVector(0, 0, 100));
        var (_, spy) = scene.Player(true, new FVector(distance, 0, 100));
        var gun = scene.Give(new SWeaponDefense_Shotgun(), merc);
        gun.GiveTo(merc);
        scene.Run(1);
        var hurt = new int[count];
        FVector eye = merc.Location + new FVector(0, 0, merc.EyeHeight);
        for (int i = 0; i < count; i++)
        {
            // Turned a little further for each shot, as people meet each other from every side.
            spy.Rotation = new FRotator(0, i * 65536 / count, 0);
            spy.Health = 100000;
            gun.AccurateRotation = (spy.Location + new FVector(0, aside, 25) - eye).Rotation();
            gun.TraceFire(accuracy, 0, 0);
            hurt[i] = 100000 - spy.Health;
        }

        return hurt;
    }
}
