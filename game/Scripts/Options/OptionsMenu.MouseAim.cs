using System;
using Godot;
using OpenScctGame.Play.Session;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

public partial class OptionsMenu
{
    private Control CreateMouseAimEditor(PlaySide side)
    {
        bool merc = side == PlaySide.Merc;
        string prefix = merc ? "controls_merc_kbm" : "controls_spy_kbm";
        LookSettings Look() => _edit.LookOf(merc, false);
        string[] categories = ["Sensitivity", "Scope & cameras", "Modifiers", "View"];
        var reset = new MenuButton { Name = "ResetMouse", Text = "Reset…", FocusMode = FocusModeEnum.All, CustomMinimumSize = new Vector2(90, 32) };
        reset.GetPopup().AddItem("Reset mouse & aim", 0);
        reset.GetPopup().IdPressed += _ => Confirm("Reset mouse & aim",
            "Restore this role's mouse sensitivity and camera settings? Changes take effect when you Apply or Save & Close.",
            () => ResetLook(side, false), "Reset mouse & aim");
        GridContainer grid = Grid("MouseAim");
        int section = -1;
        void Add(int group, string key, string label, string description, Action<GridContainer> build)
        {
            // The rows of the shared settings page, one section for each category.
            if (group != section) Section(grid, categories[section = group]);
            int at = grid.GetChildCount();
            build(grid);
            grid.GetChild<Label>(at).Text = label;
            grid.GetChild<Control>(at + 1).TooltipText = description;
        }

        void Sensitivity(int group, string suffix, string label, string description, float value, Action<float> change, float max = 10f) =>
            Add(group, prefix + suffix, label, description,
                g => Slider(g, label, prefix + suffix, .05f, max, SensStep, value, change, SensFormat, typed: true));
        void Toggle(int group, string key, string label, string description, bool value, Action<bool> change) =>
            Add(group, key, label, description, g => Check(g, label, key, value, change));

        if (!merc) Sensitivity(0, ".free_look", "Free look sensitivity", "Mouse sensitivity with your weapon holstered. Higher values turn farther for the same mouse movement.",
            Look().FreeLook, v => Look().FreeLook = v, 30f);
        Sensitivity(0, ".look", merc ? "Look sensitivity" : "Gun look sensitivity",
            merc ? "Mouse sensitivity for normal aiming. Higher values turn farther for the same mouse movement. Type an exact value beside the slider."
                : "Mouse sensitivity with your weapon drawn. Free look sensitivity is configured separately.", Look().Look, v => Look().Look = v);
        Toggle(0, "invert_y." + side, "Invert vertical mouse movement", "Reverse vertical mouse movement. This setting is shared by Spy and Mercenary.", _edit.InvertY, v =>
        {
            _edit.InvertY = v;
            foreach (PlaySide role in new[] { PlaySide.Spy, PlaySide.Merc })
                if (_controls.TryGetValue("invert_y." + role, out Control? control) && control is CheckBox box)
                    box.SetPressedNoSignal(v);
        });
        if (!merc) Toggle(0, "invert_x_spy", "Invert horizontal free look", "Reverse horizontal mouse movement while your weapon is holstered.", _edit.InvertXSpy, v => _edit.InvertXSpy = v);

        Sensitivity(1, ".scope", merc ? "Scope sensitivity" : "Binocular sensitivity",
            "Multiplies your current mouse sensitivity while using " + (merc ? "the sniper scope." : "binoculars."), Look().Scope, v => Look().Scope = v);
        if (merc) Sensitivity(1, ".scope_vertical", "Scope vertical multiplier", "Vertical scope speed: 1 uses the original speed; 2.45 matches horizontal and vertical scope movement.",
            Look().ScopeVertical, v => Look().ScopeVertical = v);
        Sensitivity(1, ".cam", "Remote camera sensitivity", merc ? "Mouse sensitivity in remote camera views." : "Mouse sensitivity while using sticky cameras and Cam Net.",
            Look().Cam, v => Look().Cam = v);

        void Modifier(bool second)
        {
            string suffix = second ? ".clutch_two" : ".clutch_one";
            string name = second ? "Second modifier" : "Sensitivity modifier";
            Toggle(2, prefix + suffix + "_enabled", "Enable " + name.ToLowerInvariant(), "Enable a temporary sensitivity multiplier while its assigned key is held.",
                second ? Look().ClutchTwoEnabled : Look().ClutchOneEnabled,
                v => { if (second) Look().ClutchTwoEnabled = v; else Look().ClutchOneEnabled = v; });
            string key = second ? "clutch_two_key" : "clutch_one_key." + side;
            Add(2, key, name + " key", second ? "Hold this key to apply the second multiplier. Both Mercenary modifiers multiply together. Escape cancels key capture."
                    : "Hold this key to apply the multiplier. The key is shared by both roles; each role has its own strength. Escape cancels key capture.",
                g => ClutchKeyRow(g, name + " key", key, () => second ? _edit.ClutchTwoKey : _edit.ClutchOneKey,
                    v => { if (second) _edit.ClutchTwoKey = v; else _edit.ClutchOneKey = v; }));
            float multiplier = second ? Look().ClutchTwo : Look().ClutchOne;
            Add(2, prefix + suffix, name + " strength", "While held, 0.5× halves sensitivity, 1× keeps it unchanged and 2× doubles it. Release the key to restore normal speed.",
                g => Slider(g, name + " strength", prefix + suffix, .1f, 10f, .05f,
                    multiplier > 0f ? multiplier : 1f,
                    v => { if (second) Look().ClutchTwo = v; else Look().ClutchOne = v; }, typed: true));
        }
        Modifier(false);
        if (merc) Modifier(true);
        if (!merc) Toggle(3, "spy_roll_free_look", "Free camera while rolling", "Look around with the mouse or controller while rolling. The roll continues in its starting direction.",
            _edit.SpyRollFreeLook, v => _edit.SpyRollFreeLook = v);
        if (!merc) Toggle(3, "sticky_cam_stay_out", "Keep your view after firing a sticky camera",
            "The camera is placed but you stay in your own view. Press Previous sticky camera to look through it. Works with a controller too.",
            _edit.StickyCamStayOut, v => _edit.StickyCamStayOut = v);
        if (merc) Add(3, "ws_fov", "Field of view cap", "Maximum field of view for the Mercenary camera, in degrees.",
            g => Slider(g, "Field of view cap", "ws_fov", GameSettings.MinMercFov, GameSettings.MaxMercFov, 1,
                _edit.MercFovCap, v => _edit.MercFovCap = v, "0", typed: true));

        return CreateSettingsEditor("Mouse & Aim", grid, "mouse_aim." + side, reset);
    }
}
