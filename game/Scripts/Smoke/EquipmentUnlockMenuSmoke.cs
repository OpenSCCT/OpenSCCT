using System;
using System.Linq;
using Godot;
using OpenScct.Game.Equipment;
using OpenScct.Server.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>Render the real gear menu with the three original guns, level locks and unlocked gear at small and wide sizes.</summary>
public sealed class EquipmentUnlockMenuSmoke : SmokeTest
{
    public const string TestName = "equipment-unlocks";
    public override string Name => TestName;
    private GearMenu? _page;
    private GearMenuModel? _model;
    private int _case, _frames;
    private static readonly (bool Spy, int Level)[] Cases = [(false, 1), (false, 30), (true, 1), (true, 5), (true, 10)];

    public override SmokeResult Step(SmokeContext context)
    {
        if (_case >= Cases.Length * 2) return SmokeResult.Pass("Merc and spy gear at each level: guns, level locks, grey cards, labels and small/wide layouts");
        int state = _case % Cases.Length;
        var size = _case < Cases.Length ? new Vector2I(1920, 1080) : new Vector2I(800, 600);
        if (_page is null)
        {
            if (DisplayServer.GetName() != "headless") DisplayServer.WindowSetSize(size);
            context.Tree.Root.Size = size;
            context.Tree.Root.ContentScaleSize = size;
            var c = Cases[state];
            _model = GearMenuModel.ForLobby(c.Spy ? 0 : 1, new LobbySetup(), new LoadoutSettings(), c.Level)!;
            _page = new GearMenu(_model);
            context.Tree.Root.AddChild(_page);
            _page._Process(3);
            return SmokeResult.Running;
        }
        if (++_frames < 12) return SmokeResult.Running;
        _frames = 0;
        var options = _model!.Spy ? _model.Options : _model.Weapons;
        if (_page.FindChild("EquipmentCatalogue", true, false) is not GridContainer grid || grid.GetChildCount() != options.Count)
            return SmokeResult.Fail("Wrong gear option count");
        for (int i = 0; i < options.Count; i++)
        {
            if (grid.GetChild(i) is not GearTile tile || tile.Disabled == _model.IsAllowed(options[i]))
                return SmokeResult.Fail("Wrong lock state for " + options[i]);
            if (tile.Disabled && _model.RequiredLevel(options[i]) > 0)
            {
                string text = "REQUIRES LEVEL " + _model.RequiredLevel(options[i]);
                if (!tile.FindChildren("*", nameof(Label), true, false).OfType<Label>().Any(l => l.Text == text))
                    return SmokeResult.Fail("Missing level requirement on " + options[i]);
                if (tile.Modulate.R > .6f) return SmokeResult.Fail("Locked gear is not greyed out");
            }
        }
        if ((_page.FindChild("UnlockOffline", true, false) is not null) != options.Any(_model.LevelLocked))
            return SmokeResult.Fail("The offline unlock must show exactly where levels lock gear: " + state);
        if (_page.FindChild("UnlockOffline", true, false) is CheckBox unlock)
        {
            for (Node? parent = unlock.GetParent(); parent is not null; parent = parent.GetParent())
                if (parent is ScrollContainer scroll && !scroll.GetGlobalRect().Encloses(unlock.GetGlobalRect()))
                    return SmokeResult.Fail($"The offline unlock is out of sight when the menu opens at {size}");
            if (!Online.OnlineSettings.Isolated || unlock.ButtonPressed) return SmokeResult.Fail("The offline unlock defaults to off");
            unlock.ButtonPressed = true;
            if (!Online.OnlineSettings.Current.HostOffline) return SmokeResult.Fail("The offline unlock is not the Offline session setting");
            if (!grid.GetChildren().OfType<GearTile>().Any(t => t.Disabled) && options.Any(p => !_model.IsAllowed(p)))
                return SmokeResult.Fail("The offline unlock changed the session that is running");
            unlock.ButtonPressed = false;
        }
        if (!_model.Spy && !options.SequenceEqual([MercPrimarySelection.Rifle, MercPrimarySelection.Uzi, MercPrimarySelection.Shotgun]))
            return SmokeResult.Fail("The merc guns are not the three original ones: " + string.Join(", ", options));
        MenuPage.Shot(_page, $"equipment-unlocks-{state}-{size.X}x{size.Y}");
        if (_page.FindChild("OK", true, false) is not Button apply ||
            apply.GetGlobalRect().End.X > size.X + 1 || apply.GetGlobalRect().End.Y > size.Y + 1)
            return SmokeResult.Fail("Apply button falls outside " + size + ": " + _page.FindChild("OK", true, false));
        _page.QueueFree();
        _page = null;
        _case++;
        return SmokeResult.Running;
    }
}
