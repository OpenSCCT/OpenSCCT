using OpenScct.Game.Equipment;
using OpenScct.Game.Objectives;

namespace OpenScct.Game.SBase;

// The Use key at a PS2 bomb target (docs/PS2-OBJECTIVES.md, "Sabotage modem").
public partial class SPlayerController
{
    /// <summary>
    /// What the spy can do next with the modem here. An interaction in reach has the Use key first, so there is nothing
    /// to select then.
    /// </summary>
    public Ps2ModemStep NextModemStep()
    {
        if (Pawn is not SPawnAttaque spy) return Ps2ModemStep.None;
        Ps2ModemStep step = Ps2ModemRules.NextStep(spy);
        return step == Ps2ModemStep.Select && (PawnInventory.SelectionRefused(spy, true) || IManager?.HasUsableInteractions() == true)
            ? Ps2ModemStep.None : step;
    }

    /// <summary>Use was pressed and nothing else took it: selects the modem near a bomb target. False when there is nothing to select.</summary>
    public bool TrySelectPs2Modem() => NextModemStep() == Ps2ModemStep.Select && Pawn is SPawnAttaque spy &&
        Ps2ModemRules.Carried(spy) is { } modem && PawnInventory.SelectCarried(spy, modem);
}
