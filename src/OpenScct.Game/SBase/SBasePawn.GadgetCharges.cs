using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The pawn's own gadget charges as every machine sees them. The Use menu's "Give" entry reads them on a team mate
// (spec/objectives/interaction-system.md rule 27).
public partial class SBasePawn
{
    /// <summary>
    /// The server's copy of the first four gadgets (torches left out, as in the back pack's slots): each one's id and
    /// charges. They already travel with the pawn (spec/net/rep-pawn.md block 5); nothing wrote them, so nobody ever
    /// seemed to need a charge and "Give" never came up.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "The game's writer of aGadgetType and aNbChargesGad0..3 is not decoded; the slots follow the back pack's order (SBackPackInteraction)")]
    private void MirrorGadgetCharges()
    {
        if (Role != ENetRole.ROLE_Authority) return;
        int slot = 0;
        for (SGadget? g = MyGadget; g is not null && slot < aGadgetType.Length; g = g.MyGadget)
        {
            if (!SBackPackInteraction.Refillable(g)) continue;
            Write(slot++, SGadget.GetUniqueIDByClass(new ClassRef(g.GetUcClass().Path)), g.Charge);
        }

        while (slot < aGadgetType.Length) Write(slot++, SGadget.aNoGadget, 0);
    }

    private void Write(int slot, int id, int charges)
    {
        aGadgetType[slot] = id;
        switch (slot)
        {
            case 0: aNbChargesGad0 = charges; break;
            case 1: aNbChargesGad1 = charges; break;
            case 2: aNbChargesGad2 = charges; break;
            default: aNbChargesGad3 = charges; break;
        }
    }
}
