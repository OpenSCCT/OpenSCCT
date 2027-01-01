using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.Combat;
using Xunit;

namespace OpenScct.Game.Tests.Equipment;

/// <summary>The torch and laser click once, for the merc who switches alone (spec/equipment/merc-laser.md rule 4).</summary>
public sealed class LightSwitchSoundTests
{
    private static readonly ClassRef Torch = new("SBase.SGadTorche"), Laser = new("SBase.SGadTorcheLaser");

    [Fact]
    public void EachSwitchOfTorchAndLaserIsOneClickForTheMercAlone() => Clicks(bot: false, 1);

    [Fact]
    public void NobodyHearsABotSwitch() => Clicks(bot: true, 0);

    private static void Clicks(bool bot, int expected)
    {
        var scene = new CombatScene(ENetMode.NM_ListenServer);
        (SPlayerController pc, SBasePawn pawn) = scene.Player(false, new FVector(0f, 0f, 100f));
        if (bot) pc.Player = new OpenScct.Game.AI.AiViewport();
        var merc = (SPAWNDEFENSE)pawn;
        SWeaponDefense rifle = scene.Give(new SWeaponDefense(), merc);
        rifle.GiveTo(merc);
        merc.WeaponLoaded = 2;
        scene.Run(1f);
        SGadTorche torch = merc.Torche ?? scene.Give(new SGadTorche(), merc);
        SGadTorcheLaser laser = merc.TorcheLaser ?? scene.Give(new SGadTorcheLaser(), merc);
        merc.Torche = torch;
        merc.TorcheLaser = laser;

        Assert.Equal(expected, Switch(Torch));
        Assert.True(torch.bInUse);
        Assert.Equal(expected, Switch(Laser));
        Assert.True(laser.bInUse && !torch.bInUse);
        Assert.Equal(expected, Switch(Torch));
        Assert.True(torch.bInUse && !laser.bInUse);
        Assert.Equal(expected, Switch(Torch));
        Assert.False(torch.bInUse || laser.bInUse);

        int Switch(ClassRef light)
        {
            scene.Run(0.5f);
            PawnWeapons.PadUpGadgetSwitch(merc, light);
            int clicks = 0;
            foreach (ref readonly SimEvent e in scene.World.Events.Late)
            {
                if (e.Kind != SimEventKind.PlaySound || e.What != new Name(torch.SndUse.Path)) continue;
                // Played at his controller: the server sends such a sound to nobody else.
                Assert.Equal(pc.ActorId, e.ActorId);
                clicks++;
            }

            return clicks;
        }
    }
}
