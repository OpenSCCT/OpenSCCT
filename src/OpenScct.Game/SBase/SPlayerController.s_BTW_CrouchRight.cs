using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// State s_BTW_CrouchRight: a crouched peek round the wall end on the right, entered with the Left key
// (spec/movement/back-to-wall.md, Peeking). Fire and hits are in SPlayerController.s_BTWFire.cs.
public partial class SPlayerController
{
    [Uc("SBase.SPlayerController.s_BTW_CrouchRight")]
    public class s_BTW_CrouchRight : s_BTW
    {
        public static new readonly s_BTW_CrouchRight Instance = new(UcMeta.s_BTW_CrouchRight, s_BTW.Instance);

        protected s_BTW_CrouchRight(UcStateInfo info, ActorState? super)
            : base(info, super)
        {
        }

        [Uc("SBase.SPlayerController.s_BTW_CrouchRight.BeginState", Sha1 = "fbd37d0408178cf72df556450ad72aa0395268be")]
        [PortOf("uc:SBase.SPlayerController:s_BTW_CrouchRight.BeginState", Spec = "spec/movement/back-to-wall.md#peeking-s_btw_standleft--standright--crouchleft--crouchright")]
        public override void BeginState(Actor self)
        {
            var pc = (SPlayerController)self;
            pc.MovementCamera(ECamMode.ECM_BTWPeakLeft);
            ReinitIfTazered(pc);
        }

        /// <summary>A hit leaves the wall to the unarmed rest for the stance.</summary>
        [Uc("SBase.SPlayerController.s_BTW_CrouchRight.PlayAnimDmg", Sha1 = "c354ad830c604a0a22cafb590810adb08e7ab2fc")]
        [PortOf("uc:SBase.SPlayerController:s_BTW_CrouchRight.PlayAnimDmg", Spec = "spec/movement/back-to-wall.md#peeking-s_btw_standleft--standright--crouchleft--crouchright")]
        public override void PlayAnimDmg(SPlayerController self, int PillTag, FVector Momentum) => self.BtwPlayAnimDmg(bKeepWeapon: false);

        [Uc("SBase.SPlayerController.s_BTW_CrouchRight.PlayerMove", Sha1 = "a1e6514a95faca01467b59d1ae45127226fdfc7e")]
        [PortOf("uc:SBase.SPlayerController:s_BTW_CrouchRight.PlayerMove", Spec = "spec/movement/back-to-wall.md#peeking-s_btw_standleft--standright--crouchleft--crouchright")]
        public override void PlayerMove(SPlayerController self, float DeltaTime) => self.PeekMove(DeltaTime, bLeft: false, bCrouched: true);
    }
}
