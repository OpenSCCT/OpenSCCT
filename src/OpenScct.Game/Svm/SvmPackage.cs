using OpenScct.Core.Uc;

namespace OpenScct.Game.Svm;

/// <summary>
/// The Svm package: OpenSCCT's own map classes (spec/additions), <c>Svm.&lt;Class&gt;</c> in sim/gameplay.json.
/// </summary>
public static class SvmPackage
{
    public static readonly UcPackageInfo Gadgets = new("Svm", [CloneGadget.ClassInfo, MineHackGadget.ClassInfo,
        // Older servers and replays need these in this order (RetiredGunActors.cs).
        M4A1S.ClassInfo, AK47.ClassInfo, Galil.ClassInfo, Famas.ClassInfo,
        M4A1SDummy.ClassInfo, AK47Dummy.ClassInfo, GalilDummy.ClassInfo, FamasDummy.ClassInfo,
        CompactSMG.ClassInfo, PumpShotgun.ClassInfo, BoltRifle.ClassInfo, DesignatedMarksman.ClassInfo,
        CompactSMGDummy.ClassInfo, PumpShotgunDummy.ClassInfo, BoltRifleDummy.ClassInfo, DesignatedMarksmanDummy.ClassInfo]);

    public static readonly UcPackageInfo Info = new("Svm", [Conveyor.UcMeta.Class, CrawlSpace.UcMeta.Class, HackPanel.UcMeta.Class]);
}
