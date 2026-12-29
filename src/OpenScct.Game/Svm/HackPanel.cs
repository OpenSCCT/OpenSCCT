using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Svm;

/// <summary>
/// Svm.HackPanel, an OpenSCCT-native map actor (spec/svmap/1.2/hack-panels.md): the panel beside a door of a converted
/// Double Agent map. A spy hacks it like any other panel, and its door (Event) then stays open until a mercenary
/// uses a panel of the same door. All panels with one Event share that state. The map's scenery holds the panel's mesh.
/// </summary>
public sealed partial class HackPanel : SInterrupteur, IPresenceTrigger
{
    private const float BusyRetry = 0.25f;

    /// <summary>The door is hacked open. Only the server knows; players see it in who may use the panel.</summary>
    public bool Hacked { get; private set; }

    /// <summary>A hacked panel holds its door open, as a pawn in a door sensor does.</summary>
    public bool IsPresenceActive => Role == ENetRole.ROLE_Authority && Hacked && !bDeleteMe;

    protected override void SetDefaults()
    {
        base.SetDefaults();
        bHidden = true;
        StaticMesh = AssetRef.None;
        iHackingTime = 5;
        UsableBy = Usable.U_SPAWNOFFENSE;
        bInteractInFront = true;
        bInitialyUsable = true;
    }

    /// <summary>A finished use: a spy hacks the door open, a mercenary repairs it.</summary>
    public void Used(Pawn? user)
    {
        bool hacked = user is null ? !Hacked : user is not SPAWNDEFENSE;
        foreach (HackPanel panel in XLevel.AllActors<HackPanel>())
        {
            if (ReferenceEquals(panel, this) || panel.Event == Event) panel.Set(hacked, user);
        }
    }

    private void Set(bool hacked, Pawn? user)
    {
        if (Hacked != hacked)
        {
            Hacked = hacked;
            if (hacked) TriggerEvent(Event, this, user);
        }

        ShowState();
    }

    /// <summary>Offers the panel to the other side. A panel someone is at waits until they are done.</summary>
    private void ShowState()
    {
        if (TriggerInteraction is not { } entry) return;
        if (entry.IsInState(K.s_Hacking))
        {
            SetTimer(BusyRetry, false);
            return;
        }

        entry.bHackable = !Hacked;
        entry.UsableBy = Hacked ? Usable.U_SPAWNDEFENSE : Usable.U_SPAWNOFFENSE;
    }

    protected override void Timer()
    {
        base.Timer();
        if (Role == ENetRole.ROLE_Authority) ShowState();
    }
}
