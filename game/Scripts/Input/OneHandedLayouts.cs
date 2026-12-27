using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenScctGame.Controls;

/// <summary>Keyboard and mouse layouts for one hand, made from the standard keys (spec/additions/accessibility.md).</summary>
public static class OneHandedLayouts
{
    public const string LeftKeys = "LeftKeys", RightKeys = "RightKeys", MouseOnly = "MouseOnly", Standard = "Standard";

    // Everything a left hand does in the standard layout, for a right hand around I J K L.
    private static readonly (string From, string To)[] s_right =
    [
        ("W", "I"), ("A", "J"), ("S", "K"), ("D", "L"), ("Q", "U"), ("E", "O"), ("Shift", "P"), ("T", "Y"),
        ("C", "M"), ("Z", "N"), ("F", "Comma"), ("R", "Period"), ("B", "Slash"), ("V", "Delete"),
        ("L", "Semicolon"), ("K", "SingleQuote"), ("X", "Backslash"), ("I", "Home"), ("N", "End"),
        ("1", "7"), ("2", "8"), ("3", "9"), ("4", "0"), ("5", "Minus"), ("6", "Equals"),
        ("Tab", "Backspace"), ("F1", "LeftBracket"), ("F2", "RightBracket"), ("CapsLock", "B"), ("Y", "G"),
    ];

    // The standard keys that lie outside a left hand's reach.
    private static readonly (string From, string To)[] s_left =
    [
        ("H", "G"), ("Double+H", "Double+G"), ("K", "Ctrl"), ("L", "Alt"), ("N", "F3"),
    ];

    private static readonly (string Key, string Command)[] s_mouse =
    [
        ("RightMouse", "Button BT_Up"),
        ("Double+RightMouse", "Function Jump | Axis aUp Speed=+280.0"),
        ("MiddleMouse", "InvButton bUsing"),
        ("Double+MiddleMouse", "SwitchBinocularVision"),
        ("MouseX1", "Button bAltFire | Function AltFire | GadgetQuickChoice 1 | Button bHoldBreath"),
        ("Double+MouseX1", "Button bReload"),
        ("MouseX2", "Button bCrouch"),
        ("Double+MouseX2", "SwitchHeadset 3"),
    ];

    /// <summary>The held actions a layout turns into toggles, by <c>ToggleActions</c> id.</summary>
    public static IReadOnlyList<string> Toggles(string preset) => preset switch
    {
        MouseOnly => ["forward", "use", "voice", "teamvoice"],
        LeftKeys or RightKeys => ["use", "voice", "teamvoice"],
        _ => [],
    };

    /// <summary>Changes <paramref name="layout"/>, the standard keys, into the preset's.</summary>
    public static void Apply(KeyLayout layout, string preset)
    {
        ArgumentNullException.ThrowIfNull(layout);
        switch (preset)
        {
            case LeftKeys:
                Move(layout, s_left);
                break;
            case RightKeys:
                Move(layout, s_right);
                break;
            case MouseOnly:
                // The keyboard keeps its keys for whatever a mouse has no button for.
                string walk = layout.Bindings.GetValueOrDefault("MiddleMouse", "");
                if (walk.Length > 0 && layout.Resolve("Ctrl").Count == 0) layout.Bind("Ctrl", walk);
                foreach ((string key, string command) in s_mouse) layout.Bind(key, command);
                break;
        }
    }

    private static void Move(KeyLayout layout, (string From, string To)[] moves)
    {
        string[] commands = moves.Select(m => layout.Bindings.GetValueOrDefault(m.From, "")).ToArray();
        foreach ((string from, _) in moves) layout.Bind(from, "");
        // What the new keys did before (Hub shortcuts) goes where the commands came from.
        string[] displaced = moves.Select(m => layout.Bindings.GetValueOrDefault(m.To, "")).ToArray();
        for (int i = 0; i < moves.Length; i++)
        {
            if (displaced[i].Length == 0) continue;
            // That key may be a new key itself: follow the moves back to one that is left free.
            string free = moves[i].From;
            while (moves.FirstOrDefault(m => m.To == free).From is { } before) free = before;
            layout.Bind(free, displaced[i]);
        }

        for (int i = 0; i < moves.Length; i++) layout.Bind(moves[i].To, commands[i]);
    }
}
