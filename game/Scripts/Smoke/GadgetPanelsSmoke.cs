using System;
using System.IO;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Game.Equipment;
using OpenScctGame.Controls;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>The gas mask on the regular alternate fire key, then the backpack panels and a refill, through a connected owner's prediction.</summary>
public sealed class GadgetPanelsSmoke : SmokeTest
{
    public const string TestName = "gadget-panels";
    public override string Name => TestName;
    private PlayRoot? _root;
    private int _phase;
    private long _at;
    private SGadBackPack? _pack;
    private static readonly KeyLayout Layout = KeyLayout.Parse("""
        [Engine.Input]
        IK_RightMouse=Button bAltFire | Function AltFire | GadgetQuickChoice 1 | Button bHoldBreath
        """);

    public override SmokeResult Step(SmokeContext context)
    {
        if (_root is null)
        {
            var launch = PlayConfig.FromOptions(context.App.Options);
            _root = PlayRoot.Create(launch with {
                Settings = launch.Settings with { Map = "AquaE", Side = PlaySide.Merc, Rules = PlayRules.PlayLevel,
                    HostMode = PlayHostMode.Inline, Bots = 0 }, Render = true, Hud = true, Audio = true,
                TicksPerFrame = 1, Pilot = null });
            context.Tree.Root.AddChild(_root);
            return SmokeResult.Running;
        }
        if (_root.LoadError is { } error) return SmokeResult.Fail(error);
        if (_root.Session is not { LocalPawn: { } pawn, LocalController: { } pc,
            ServerController.Pawn: SBasePawn hostPawn } session || pc.IsInState("WaitingForPawn")) return SmokeResult.Running;
        if (_root.Controls is not { } input) return SmokeResult.Running;
        if (input.IsCaptured) input.ReleasePointer();
        input.RequireCapture = false; input.Enabled = true;
        if (session.TicksRun < 120) return SmokeResult.Running;
        long elapsed = session.TicksRun - _at;
        switch (_phase)
        {
            case 0:
                input.Bindings = InputBindings.FromLayout(Layout, PlaySide.Merc);
                var mask = hostPawn.XLevel.SpawnActor(new SGadGasMask(), hostPawn.Location, default)!;
                mask.GiveTo(hostPawn); hostPawn.SelectedGadget = mask;
                _at = session.TicksRun; _phase = 1; break;
            case 1:
                if (elapsed < 60) break;
                SGadGasMask? localMask = null;
                for (var g = pawn.MyGadget; g is not null; g = g.MyGadget) if (g is SGadGasMask found) localMask = found;
                if (localMask is null) return SmokeResult.Fail("Gas mask did not replicate");
                pawn.SelectedGadget = localMask;
                input.Key("RightMouse", true); _at = session.TicksRun; _phase = 2; break;
            case 2:
                if (elapsed < 12) break;
                input.Key("RightMouse", false);
                Require(pawn.bGasMask && hostPawn.bGasMask, "Regular alternate fire did not activate the gas mask on owner and host");
                Shot("regular-gadget-use");
                while (hostPawn.MyGadget is { } old) { hostPawn.MyGadget = old.MyGadget; old.Destroy(); }
                Give(hostPawn, [new SGadFragGrenade(), new SGadMultiMinesLauncher(), new SGadGasMask(), new SGadBackPack()]);
                _pack = (SGadBackPack)PawnInventory.GadgetInSlot(hostPawn, 3)!;
                hostPawn.SelectedGadget = _pack;
                Mate(hostPawn, "Alice", new FVector(200, 0, 0), [new SGadMultiMinesLauncher(), new SGadFragGrenade(), new SGadFlareLauncher(), new SGadGasMask()]);
                Mate(hostPawn, "Bob", new FVector(0, 200, 0), [new SGadGasMask(), new SGadMultiMinesLauncher(), new SGadFragGrenade(), new SGadBackPack()]);
                _at = session.TicksRun; _phase = 3; break;
            case 3:
                if (elapsed < 60) break;
                for (var g = pawn.MyGadget; g is not null; g = g.MyGadget) if (g is SGadBackPack found) pawn.SelectedGadget = found;
                _at = session.TicksRun; _phase = 4; break;
            case 4:
                if (elapsed < 10) break;
                Require(_root.Hud?.ActivePage?.Area("Backpack")?.Find("BackPackSelf")?.Visible == true, "Backpack self panel missing");
                CheckPack(pc, hostPawn);
                Shot("backpack");
                _pack!.aNbChargesGad_Self[0] = 1;
                hostPawn.aNbChargesGad_Mate_A0 = 0;
                hostPawn.aNbChargesGad_Mate_B0 = 2;
                _at = session.TicksRun; _phase = 5; break;
            case 5:
                if (elapsed < 30) break;
                var backpackArea = _root.Hud!.ActivePage!.Area("Backpack")!;
                Require(backpackArea.Find("BackPackFriend")!.Widget("friend1").Text == "0", "Teammate A depleted count did not update");
                Require(backpackArea.Find("BackPackFriend1")!.Widget("friend1").Text == "2", "Teammate B count did not update");
                Shot("backpack-counts-updated");
                PawnInventory.GadgetInSlot(pawn, 0)!.Charge = PawnInventory.GadgetInSlot(hostPawn, 0)!.Charge = 0;
                input.Key("RightMouse", true);
                _at = session.TicksRun; _phase = 6; break;
            case 6:
                if (elapsed < 15) break;
                input.Key("RightMouse", false);
                Require(PawnInventory.GadgetInSlot(pawn, 0)!.Charge > 0, "Backpack refill did not give own gadget charges");
                Require(_root.Hud!.ActivePage!.Area("Backpack")!.Find("BackPackSelf")!.Widget("self1").Text == "0", "Own backpack availability did not decrease after refill");
                Shot("backpack-after-refill");
                _root.QueueFree();
                return SmokeResult.Pass("Gas mask, backpack panels, their counts and a refill; " + Folder());
        }
        return SmokeResult.Running;
    }
    private static void Give(SBasePawn pawn, SGadget[] gadgets)
    {
        foreach (var gadget in gadgets) { pawn.XLevel.SpawnActor(gadget, pawn.Location, default); gadget.GiveTo(pawn); }
    }
    private static void Mate(SBasePawn owner, string name, FVector offset, SGadget[] gadgets)
    {
        var pawn = owner.XLevel.SpawnActor(new SPawnDefense_1Mesh(), owner.Location + offset, default)!;
        var pc = owner.XLevel.SpawnActor(new SPlayerController(), pawn.Location, default)!;
        pc.Possess(pawn);
        var pri = owner.XLevel.SpawnActor(new PlayerReplicationInfo(), pawn.Location, default)!;
        pri.SetOwner(pc); pri.PlayerName = name; pri.Team = owner.PlayerReplicationInfo!.Team;
        pc.PlayerReplicationInfo = pawn.PlayerReplicationInfo = pri;
        pawn.SetPhysics(EPhysics.PHYS_None);
        Give(pawn, gadgets);
    }
    private void CheckPack(SPlayerController pc, SBasePawn pawn)
    {
        var page = _root!.Hud!.ActivePage!;
        var area = page.Area("Backpack")!;
        var options = page.Assets.Package("Options")!;
        string[] names = ["BackPackSelf", "BackPackFriend", "BackPackFriend1"];
        SBasePawn[] people = [pawn, pawn.aBackPackOwner_A!, pawn.aBackPackOwner_B!];
        for (int panel = 0; panel < 3; panel++)
        {
            Require(people[panel] is not null, "Backpack teammate did not replicate");
            var node = area.Find(names[panel])!;
            Require(node.Visible, names[panel] + " panel missing");
            int row = 0;
            for (var gadget = people[panel].MyGadget; gadget is not null && row < 4; gadget = gadget.MyGadget)
            {
                if (!SBackPackInteraction.Refillable(gadget)) continue;
                int material = options.FindMaterial(gadget.MagmaIconName);
                Require(material >= 0 && node.Widget("Ico" + (++row)).Region == options.Materials[material].Region,
                    names[panel] + " wrong gadget icon: " + gadget.MagmaIconName);
            }
            Require(row == 4, names[panel] + " has an incomplete loadout");
        }
    }
    private static void Require(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
    private static string Folder() => System.Environment.GetEnvironmentVariable("SVM_PLAY_SHOTS") ?? Path.GetFullPath("../local/gadget-panels");
    private void Shot(string name)
    {
        Directory.CreateDirectory(Folder());
        if (DisplayServer.GetName() != "headless") _root!.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(Folder(), name + ".png"));
    }
}
