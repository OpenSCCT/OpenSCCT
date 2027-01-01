namespace OpenScct.Game.SBase;

public partial class STeamDefenseur
{
    /// <summary>OpenSCCT: one bit per <see cref="Equipment.MercPrimarySelection.Guns"/> mercs cannot use.</summary>
    public byte WeaponsOff;

    /// <summary>Takes the host's added rules.</summary>
    public void TakeRules(USPersistentData pd)
    {
        System.ArgumentNullException.ThrowIfNull(pd);
        WeaponsOff = Equipment.MercPrimarySelection.KeepOne(pd.MercWeaponsOff);
    }
}
