namespace OpenScct.Game.SBase;

public partial class STeamDefenseur
{
    /// <summary>
    /// OpenSCCT: the guns mercs cannot use (Alternate Mode), one bit for each of
    /// <see cref="Equipment.MercPrimarySelection.Guns"/>. Replicated to every client.
    /// </summary>
    public byte WeaponsOff;

    /// <summary>Takes the host's added rules.</summary>
    public void TakeRules(USPersistentData pd)
    {
        System.ArgumentNullException.ThrowIfNull(pd);
        WeaponsOff = Equipment.MercPrimarySelection.KeepOne(pd.MercWeaponsOff);
    }
}
