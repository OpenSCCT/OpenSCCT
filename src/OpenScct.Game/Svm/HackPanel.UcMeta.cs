using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;

namespace OpenScct.Game.Svm;

public sealed partial class HackPanel
{
    public override UcClassInfo GetUcClass() => UcMeta.Class;

    /// <summary>Metadata of Svm.HackPanel, written by hand as Svm.Conveyor's is: the class is OpenSCCT's own.</summary>
    public static new class UcMeta
    {
        public static readonly UcClassInfo Class = new(
            "Svm.HackPanel",
            typeof(HackPanel),
            SInterrupteur.UcMeta.Class,
            (UcClassFlags)0x00000212u,
            null,
            0,
            static () => new HackPanel(),
            [],
            [],
            [],
            null);
    }
}
