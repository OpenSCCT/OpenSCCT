using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Godot;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Server.Online;
using Vector2 = Godot.Vector2;

namespace OpenScctGame.UI;

/// <summary>
/// Alternate rules in the "In the light" look (docs/MENUS.md): each side's abilities and gadgets as rows that are on or off,
/// and what holds for both sides under them. Everyone but the host reads them.
/// </summary>
public partial class AlternateModePanel
{
    private readonly List<(LightOptionRow Row, Func<bool> On, Func<string>? Note)> _lightRows = [];
    private readonly LightStepper[] _lightSlots = new LightStepper[2];
    private readonly List<Label> _lightTitles = [], _lightCaptions = [];
    private LightWindow? _window;
    private LightStepper? _lightHack, _lightKnockout;

    private void OpenLight()
    {
        _window = new LightWindow("Alternate rules", new Vector2(1420f, 850f));
        AddChild(_window);
        LightWindow.Write(_window.About, _editable ? "Choose what each side can use and how long hacks and knock-outs last."
            : "The host chooses what each side can use.");
        var all = new VBoxContainer { Name = "Rules", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var scroll = new LightScroll("RulesScroll", all);
        _window.Body.AddChild(scroll);
        if (!_editable) _window.Reading = scroll;
        var sides = new HBoxContainer { Name = "Sides" };
        all.AddChild(sides);
        VBoxContainer spies = LightSide(sides, 0, "Spies", UiLight.Spy, AlternateRules.SpyAbilityRows, new STeamAttaquant().ClassInventory);
        VBoxContainer mercs = LightSide(sides, 1, "Mercenaries", UiLight.Merc, AlternateRules.MercAbilityRows, new STeamDefenseur().ClassInventory);

        Label both = UiLight.Label("BothTitle", "Both sides", 24, UiLight.Text, UiLight.Bold);
        _lightTitles.Add(both);
        all.AddChild(both);
        var shared = new HBoxContainer { Name = "Both" };
        all.AddChild(shared);
        LightOptionRow cinematic = LightRow("CinematicCamera", "Cinematic camera", () => _rules.Has(AlternateAbility.CinematicCamera),
            on => _rules.With(AlternateAbility.CinematicCamera, on));
        cinematic.Explain("Lets living players fly a free camera and hide the HUD, for screenshots and videos.\n"
            + "Their character stands still meanwhile. The camera goes through walls, so it can also show where the other side is.\n"
            + "Keys: Options, under each role's bindings, Toggle cinematic free camera and Toggle HUD visibility.");
        cinematic.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        shared.AddChild(cinematic);
        // Under each other: three beside one another leave no room for their words at 800 x 600.
        var times = new VBoxContainer { Name = "Times", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        shared.AddChild(times);
        _lightHack = Stepper("HackTime", by => _rules with { ExtraHackSeconds = (byte)Math.Clamp(_rules.ExtraHackSeconds + by, 0, USPersistentData.MaxExtraHackSeconds) });
        _lightHack.TooltipText = "Seconds added to every computer, panel and modem hack. 0 keeps the map's own times.";
        times.AddChild(_lightHack);
        _lightKnockout = Stepper("KnockoutTime", by => _rules.WithKnockoutSeconds(_rules.KnockoutSeconds + by));
        _lightKnockout.TooltipText = "How long a knocked-out player stays down. The original is 7 s. Short falls, such as after a charge, keep their own times.";
        times.AddChild(_lightKnockout);

        LightButton close = _window.FootButton("AlternateClose", _editable ? "Cancel" : "Close", RequestClose);
        if (_editable) _window.FootButton("AlternateOk", "Save rules", Accept, main: true);
        _window.Groups = () => _editable ? [(LightWindow.Entry(spies)!, [spies]), (LightWindow.Entry(mercs)!, [mercs]), (cinematic, [shared])] : [];
        _window.Home = () => close;
        _window.Fitted = size =>
        {
            bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
            all.AddThemeConstantOverride("separation", compact ? 6 : 12);
            foreach (HBoxContainer line in new[] { sides, shared }) line.AddThemeConstantOverride("separation", compact ? 14 : 32);
            times.AddThemeConstantOverride("separation", compact ? 3 : 6);
            var guns = mercs.GetNode<BoxContainer>("Guns");
            guns.Vertical = compact;
            guns.AddThemeConstantOverride("separation", compact ? 3 : 5);
            foreach (VBoxContainer side in new[] { spies, mercs })
            {
                side.AddThemeConstantOverride("separation", compact ? 3 : 6);
                var parts = side.GetNode<BoxContainer>("Parts");
                // Abilities and gadgets stand beside each other where the window is wide enough for four columns.
                parts.Vertical = compact;
                parts.AddThemeConstantOverride("separation", compact ? 6 : 14);
                foreach (VBoxContainer part in parts.GetChildren().OfType<VBoxContainer>()) part.AddThemeConstantOverride("separation", compact ? 3 : 5);
            }

            foreach ((LightOptionRow row, _, _) in _lightRows) row.Fit(compact);
            foreach (LightStepper stepper in new[] { _lightSlots[0], _lightSlots[1], _lightHack, _lightKnockout }) stepper.Fit(compact);
            foreach (Label title in _lightTitles) title.AddThemeFontSizeOverride("font_size", compact ? 18 : medium ? 22 : 26);
            foreach (Label caption in _lightCaptions) caption.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
        };
        LightWindow.Link(_lightSlots[0].More, cinematic);
        LightWindow.Link(_lightSlots[0].Less, cinematic);
        LightWindow.Link(_lightSlots[1].Less, _lightHack.Less);
        LightWindow.Link(_lightSlots[1].More, _lightHack.More);
        RefreshLight();
        _window.Refit();
        (LightWindow.Entry(spies) ?? close).GrabFocus();
    }

    private VBoxContainer LightSide(HBoxContainer to, int team, string title, Color colour, IReadOnlyList<(AlternateAbility Ability, string Caption)> abilities, List<ClassRef> gadgets)
    {
        var side = new VBoxContainer { Name = title, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        to.AddChild(side);
        Label heading = UiLight.Label("SideTitle", title, 26, colour, UiLight.Bold);
        _lightTitles.Add(heading);
        side.AddChild(heading);
        var parts = new BoxContainer { Name = "Parts" };
        side.AddChild(parts);
        VBoxContainer left = Part("Abilities"), right = Part("Gadgets");
        foreach ((AlternateAbility ability, string caption) in abilities)
            left.AddChild(LightRow(ability.ToString(), Sentence(caption), () => _rules.Has(ability), on => _rules.With(ability, on)));
        if (team == 0)
        {
            LightOptionRow lethal = Inverted("SpyLethalGrab", "Lethal grabs", AlternateAbility.SpyNonLethalGrab);
            lethal.Explain("Off: a grab always ends in a knock-out, and a spy cannot pull a mercenary over a ledge.");
            LightOptionRow shocker = Inverted("SpyShocker", "Shocker", AlternateAbility.SpyShockerDisabled);
            shocker.Explain("Off: spies can still draw and aim the Shocker, but it does not fire.");
            left.AddChild(lethal);
            left.AddChild(shocker);
            LightOptionRow cloak = LightRow("SpyCloak", "Cloak", () => !_rules.CloakDisabled, on => _rules with { CloakDisabled = !on });
            cloak.Explain("Off: spies cannot use the cloak in this match.");
            left.AddChild(cloak);
            LightOptionRow remote = LightRow("RemoteHacking", "Remote hacking", () => _rules.RemoteHacking, on => _rules with { RemoteHacking = on });
            remote.Explain("On: spies hack from a distance, as in Double Agent. They aim at a computer within 12 metres and press Use. Closer is faster.");
            left.AddChild(remote);
        }

        for (int g = 0; g < gadgets.Count; g++)
        {
            if (OpenScct.Game.Equipment.SpyCloak.IsLegacyGadget(gadgets[g].Path)) continue;
            int option = g;
            right.AddChild(LightRow((team == 0 ? "SpyGadget" : "MercGadget") + (g + 1), GearMenuModel.NameOf(gadgets[g].Path ?? string.Empty),
                () => _rules.GadgetAllowed(team, option), on => _rules.WithGadget(team, option, on)));
        }

        if (team == 1)
        {
            Label caption = UiLight.Label("GunsTitle", "Guns", 17, UiLight.Note);
            _lightCaptions.Add(caption);
            side.AddChild(caption);
            var guns = new BoxContainer { Name = "Guns" };
            side.AddChild(guns);
            for (int g = 0; g < MercPrimarySelection.Guns.Count; g++)
            {
                int gun = g;
                LightOptionRow row = LightRow("MercGun" + (g + 1), GearMenuModel.NameOf(MercPrimarySelection.Guns[g]), () => _rules.MercWeaponAllowed(gun),
                    on => _rules.WithMercWeapon(gun, on), () => _editable && _rules.IsLastMercWeapon(gun) ? "Must stay on" : string.Empty);
                row.Explain("Off: mercenaries cannot use this gun in this match. One gun must stay on.");
                guns.AddChild(row);
            }
        }

        _lightSlots[team] = Stepper(team == 0 ? "SpySlots" : "MercSlots", by => team == 0
            ? _rules with { SpyGadgetCount = (byte)Math.Max(0, _rules.SpyGadgetCount + by) }
            : _rules with { MercGadgetCount = (byte)Math.Max(0, _rules.MercGadgetCount + by) });
        side.AddChild(_lightSlots[team]);
        return side;

        // Stored as "off" bits, shown as what the spies can do.
        LightOptionRow Inverted(string name, string caption, AlternateAbility off) =>
            LightRow(name, caption, () => !_rules.Has(off), on => _rules.With(off, !on));

        VBoxContainer Part(string caption)
        {
            var part = new VBoxContainer { Name = caption, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            parts.AddChild(part);
            Label label = UiLight.Label("PartTitle", caption, 17, UiLight.Note);
            _lightCaptions.Add(label);
            part.AddChild(label);
            return part;
        }
    }

    private LightOptionRow LightRow(string name, string caption, Func<bool> on, Func<bool, AlternateRules> change, Func<string>? note = null)
    {
        var row = new LightOptionRow(name, () => Change(change(!on())));
        if (!_editable) Still(row);
        row.Set(caption, LightRules.OnOff(on()));
        _lightRows.Add((row, on, note));
        return row;
    }

    private LightStepper Stepper(string name, Func<int, AlternateRules> change)
    {
        var stepper = new LightStepper(name, by => Change(change(by))) { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        if (!_editable)
        {
            Still(stepper.Less);
            Still(stepper.More);
            stepper.Less.Visible = stepper.More.Visible = false;
        }

        return stepper;
    }

    /// <summary>Only to be read.</summary>
    private static void Still(LightButton button)
    {
        button.FocusMode = FocusModeEnum.None;
        button.MouseFilter = MouseFilterEnum.Ignore;
        button.Disabled = true;
    }

    private void RefreshLight()
    {
        // While the rows are being made.
        if (_lightHack is null || _lightKnockout is null) return;
        foreach ((LightOptionRow row, Func<bool> on, Func<string>? note) in _lightRows) row.Set(row.Caption, LightRules.OnOff(on()), note?.Invoke() ?? string.Empty, quiet: !on());
        for (int team = 0; team < 2; team++)
        {
            int allowed = team == 0 ? _rules.AvailableSpyGadgets : BitOperations.PopCount(_rules.MercGadgets);
            int count = team == 0 ? _rules.SpyGadgetCount : _rules.MercGadgetCount;
            _lightSlots[team].Set("Number of gadgets", string.Create(CultureInfo.InvariantCulture, $"{count}"));
            _lightSlots[team].TooltipText = string.Create(CultureInfo.InvariantCulture, $"How many each player carries, up to {Math.Min(AlternateRules.MaxGadgetCount, allowed)}.");
        }

        _lightHack.Set("Additional hacking time", string.Create(CultureInfo.InvariantCulture, $"{_rules.ExtraHackSeconds} s"));
        _lightKnockout.Set("Knock-out time", string.Create(CultureInfo.InvariantCulture, $"{_rules.KnockoutSeconds} s"));
    }

    /// <summary>The original's captions have a capital on every word.</summary>
    private static string Sentence(string caption) =>
        string.Join(' ', caption.Split(' ').Select((word, i) => i == 0 || word.All(char.IsUpper) ? word : word.ToLowerInvariant()));
}
