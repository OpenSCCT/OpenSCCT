using OpenScct.Core.Uc;
using OpenScct.Game.Svm;

namespace OpenScct.Game.SBase;

public partial class STeamAttaquant
{
    public const int GadgetOptions = 10;
    public const byte AllAdditionalGadgets = 0b11;

    public byte AdditionalGadgets = AllAdditionalGadgets;

    /// <summary>OpenSCCT: seconds a full knock-out lasts for either side (Alternate Mode), replicated to every client.</summary>
    public byte KnockoutSeconds = USPersistentData.DefaultKnockoutSeconds;

    /// <summary>OpenSCCT: a spy's grab knocks out and never kills (Alternate Mode).</summary>
    public bool NonLethalGrabs;

    /// <summary>OpenSCCT: the Shocker can be drawn and aimed but does not fire (Alternate Mode).</summary>
    public bool ShockerDisabled;

    /// <summary>OpenSCCT: spies cannot use the cloak (Alternate Mode).</summary>
    public bool CloakDisabled;

    /// <summary>OpenSCCT: spies hack from a distance as in Double Agent (Alternate Mode, <see cref="Objectives.RemoteHacking"/>).</summary>
    public bool RemoteHacking;

    /// <summary>Takes the host's added rules.</summary>
    public void TakeRules(USPersistentData pd)
    {
        System.ArgumentNullException.ThrowIfNull(pd);
        AdditionalGadgets = pd.AdditionalSpyGadgets;
        KnockoutSeconds = pd.KnockoutSeconds;
        NonLethalGrabs = pd.NonLethalGrabs;
        ShockerDisabled = pd.ShockerDisabled;
        CloakDisabled = pd.CloakDisabled;
        RemoteHacking = pd.RemoteHacking;
    }

    public STeamAttaquant()
    {
        ClassInventory.Add(new ClassRef(CloneGadget.ClassPath));
        ClassInventory.Add(new ClassRef(MineHackGadget.ClassPath));
    }
}
