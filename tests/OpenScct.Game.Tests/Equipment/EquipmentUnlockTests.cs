using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.Combat;
using Xunit;

namespace OpenScct.Game.Tests.Equipment;

public sealed class EquipmentUnlockTests
{
    [Theory]
    [InlineData("Svm.MineHackGadget", 5)]
    [InlineData("Svm.CloneGadget", 10)]
    public void AuthorityRejectsLockedGrantsWithoutConsumingTheGrantThenAcceptsAtTheRequiredLevel(string path, int level)
    {
        var scene = new CombatScene(ENetMode.NM_ListenServer);
        var (pc, pawn) = scene.Player(true, FVector.Zero);
        pc.GameReplicationInfo = new GameReplicationInfo();
        pawn.PlayerReplicationInfo!.Team = new STeamAttaquant();
        pawn.PlayerReplicationInfo.SvmRank = level - 1;
        Loadouts.OpenGrant(pawn, EGameMode.GM_Multi);
        Loadouts.ServerSpawnInventory(pawn, new ClassRef(path));
        Assert.Null(pawn.MyGadget);
        Assert.Equal(4, pawn.GearGrantGadgets);
        pawn.PlayerReplicationInfo.SvmRank = level;
        Loadouts.ServerSpawnInventory(pawn, new ClassRef(path));
        Assert.NotNull(pawn.MyGadget);
    }

    [Fact]
    public void AGadgetAboveThePlayersLevelIsReplacedInsteadOfLeavingItsSlotEmpty()
    {
        var scene = new CombatScene(ENetMode.NM_ListenServer);
        var (pc, pawn) = scene.Player(true, FVector.Zero);
        pc.GameReplicationInfo = new GameReplicationInfo();
        pawn.PlayerReplicationInfo!.SvmRank = 9;
        var team = new STeamAttaquant { bDisallowedInv = 0xFF };
        var clone = new ClassRef("Svm.CloneGadget");
        ClassRef[] kit = [team.ClassInventory[1], clone];

        Loadouts.ApplyRestrictions(kit, team, pc);
        Assert.Equal(team.ClassInventory[1], kit[0]);
        Assert.Equal(team.ClassInventory[0], kit[1]);

        pawn.PlayerReplicationInfo.SvmRank = 10;
        kit[1] = clone;
        Loadouts.ApplyRestrictions(kit, team, pc);
        Assert.Equal(clone, kit[1]);
    }

    [Fact]
    public void DeathmatchRespawnChoiceOfARetiredGunBecomesTheRifle()
    {
        var scene = new CombatScene(ENetMode.NM_ListenServer);
        var (pc, pawn) = scene.Player(false, FVector.Zero);
        pc.GameReplicationInfo = new GameReplicationInfo { GameMode = EGameMode.GM_MercDeathMatch };
        pawn.PlayerReplicationInfo!.Team = new STeamDefenseur();
        pc.RespawnWeapon = new ClassRef("Svm.M4A1S");
        Assert.Equal(MercPrimarySelection.Rifle, pc.SpawnWeaponFor(Loadouts.MercWeapon).Path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutomaticMercKitsHoldTheOriginalRifle(bool bot)
    {
        var scene = new CombatScene();
        var (pc, pawn) = scene.Player(false, FVector.Zero);
        pc.GameReplicationInfo = new GameReplicationInfo();
        pawn.PlayerReplicationInfo!.Team = new STeamDefenseur();
        if (bot) pc.Player = new OpenScct.Game.AI.AiViewport();
        Loadouts.UpdateInventory(pawn, EGameMode.GM_Neutralization);
        Assert.Equal(MercPrimarySelection.Rifle, pawn.MyWeapon!.GetUcClass().Path);
    }
}
