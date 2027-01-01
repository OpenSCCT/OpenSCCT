using System;
using System.Linq;
using OpenScct.Core.Engine;
using OpenScct.Provenance;
using OpenScctGame.UI;

namespace OpenScctGame.Controls;

/// <summary>
/// Replaces key tokens such as <c>\USE</c> in on-screen texts with the name of the bound key
/// (spec/hud/counters-and-prompts.md "Key tokens", native 0x10a02900). The first key in EInputKey order whose whole
/// binding matches wins, case ignored. A token without a key stays as it is.
/// </summary>
public static class KeyTokens
{
    /// <summary>The token table, in the order the native tests the prefixes (case ignored).</summary>
    [Provenance(ProvenanceKind.Decoded, "token pass 0x10a02900: _wcsnicmp chain, strings 0x10c48314..0x10c48904")]
    public static readonly (string Token, string Binding)[] Tokens =
    [
        ("MOVEF", "AliasHaut"),
        ("MOVEB", "AliasBas"),
        ("MOVEL", "AliasGauche"),
        ("MOVER", "AliasDroite"),
        ("USE", "Use"),
        ("PRIMARYFIRE", "Fire | GadgetQuickChoice 0"),
        ("SECONDARYFIRE", "AltFire | GadgetQuickChoice 1 | HoldBreath"),
        ("JUMP", "Jump"),
        ("CROUCH", "Crouch"),
        ("SPEEDMODE", "ChangeSpeed"),
        ("HACKCOMM", "HackComm"),
        ("SWITCHVISION", "SwitchHeadset 3"),
        ("VISION1", "SwitchHeadset 1"),
        ("VISION2", "SwitchHeadset 2"),
        ("GADGET1", "SelectGadget 0"),
        ("GADGET2", "SelectGadget 1"),
        ("GADGET3", "SelectGadget 2"),
        ("GADGET4", "SelectGadget 3"),
        ("NEXTGADGET", "AliasNextItem"),
        ("PREVIOUSGADGET", "AliasPrevItem"),
        ("ACTION1", "Roll | GadLaserSwitch"),
        ("ACTION2", "FireMode | GadTorcheSwitch"),
        ("COOP", "PerformCoopMvt"),
        ("BTW", "Btw"),
        ("BINOCULARS", "SwitchBinocularVision"),
        ("RELOAD", "Reload"),
        ("FIRERATE", "ROF"),
        ("LASER", "SwitchLaser"),
        ("CAMERA", "PrevStickyCam"),
        ("ZOOMIN", "ZoomIn"),
        ("ZOOMOUT", "ZoomOut"),
        ("ER", "SwitchEnhancedReality"),
        ("HUD", "DisplayHud"),
        ("INGAMEMENU", "ShowMenu"),
    ];

    /// <summary>
    /// The key (IK name without the prefix) whose whole binding is <paramref name="binding"/> (native 0x10a03060). A
    /// binding stored with its aliases expanded also matches, because saved layouts can hold those.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "key lookup 0x10a03060: KEYNAME %i for i < 255, KEYBINDING %s, _wcsicmp with the binding")]
    public static string? KeyBoundTo(KeyLayout? layout, string binding)
    {
        if (layout is null)
        {
            return null;
        }

        for (int i = 0; i < 255; i++)
        {
            var key = (EInputKey)i;
            if (!Enum.IsDefined(key))
            {
                continue;
            }

            string name = key.ToString();
            name = name.StartsWith("IK_", StringComparison.Ordinal) ? name[3..] : name;
            if (name.Length > 0 && layout.Bindings.TryGetValue(name, out string? bound) &&
                (string.Equals(bound, binding, StringComparison.OrdinalIgnoreCase) ||
                 layout.Expanded(bound).SequenceEqual(layout.Expanded(binding), StringComparer.OrdinalIgnoreCase)))
            {
                return name;
            }
        }

        // Chords have no legacy EInputKey ordinal. Prefer a plain key when one exists, then show the chord.
        foreach ((string input, string bound) in layout.Bindings)
            if (BindingKey.TryParse(input, out var chord) && chord.Modifiers != BindingModifiers.None &&
                (string.Equals(bound, binding, StringComparison.OrdinalIgnoreCase) ||
                 layout.Expanded(bound).SequenceEqual(layout.Expanded(binding), StringComparer.OrdinalIgnoreCase)))
                return input;

        return null;
    }

    /// <summary>
    /// Expands loading and tutorial hints with the action editor's bindings. Saved layouts can split, combine or omit
    /// the original aliases, so the plain token pass is not enough. <paramref name="buttonName"/> gives the controller
    /// button of an action, or null to name the key.
    /// </summary>
    public static string ExpandHint(string text, KeyLayout layout, bool merc, Func<string, string>? keyName = null,
        Func<string, string?>? buttonName = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return Expand(text, binding =>
        {
            string actionId = binding switch
            {
                "AliasHaut" => "forward", "AliasBas" => "back", "AliasGauche" => "left", "AliasDroite" => "right",
                "Use" => "use", "Fire | GadgetQuickChoice 0" => "fire",
                "AltFire | GadgetQuickChoice 1 | HoldBreath" => "altfire",
                "Jump" => "jump", "Crouch" => "crouch", "ChangeSpeed" => "speed", "HackComm" => "hackcomms",
                "SwitchHeadset 3" => "visioncycle", "SwitchHeadset 1" => "vision1", "SwitchHeadset 2" => "vision2",
                "SelectGadget 0" => "slot1", "SelectGadget 1" => "slot2", "SelectGadget 2" => "slot3", "SelectGadget 3" => "slot4",
                "AliasNextItem" => "next", "AliasPrevItem" => "previous",
                "Roll | GadLaserSwitch" => merc ? "laser" : "roll",
                "FireMode | GadTorcheSwitch" => merc ? "torch" : "ready",
                "PerformCoopMvt" => "coop", "Btw" => "wall", "SwitchBinocularVision" => "scope",
                "Reload" => "reload", "ROF" => "rof", "SwitchLaser" => "weaponlaser", "PrevStickyCam" => "sticky",
                "ZoomIn" => "zoomin", "ZoomOut" => "zoomout", "SwitchEnhancedReality" => "er",
                "DisplayHud" => "hudhelp", "ShowMenu" => "menu",
                _ => throw new InvalidOperationException("Missing hint action for " + binding),
            };
            if (buttonName?.Invoke(actionId) is { } button) return button;
            ControlAction action = ControlActions.All.First(a => a.Id == actionId);
            string? key = layout.InputOrder(action.Id, layout.Bindings
                .Where(b => layout.Expanded(b.Value).Any(action.Matches)).Select(b => b.Key)).FirstOrDefault();
            return key is null ? "Unbound" : keyName?.Invoke(key) ?? key;
        });
    }

    /// <summary>
    /// The token pass. <paramref name="keyName"/> takes a binding string and gives its key's localized name, or null.
    /// After a replacement the scan skips one character past the inserted name, as the native does.
    /// </summary>
    [UcNative("UCanvas::ExpandKeyTokens", Exe = 0x10a02900)]
    public static string Expand(string text, Func<string, string?>? keyName)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (keyName is null || !text.Contains('\\', StringComparison.Ordinal))
        {
            return text;
        }

        int i = 0;
        while (i < text.Length)
        {
            int tokenAt = i;
            while (tokenAt < text.Length && text[tokenAt] == '\\')
            {
                tokenAt++;
            }

            // Converted localized tips can retain doubled backslashes from the source string escaping.
            if (tokenAt > i && Match(text, tokenAt) is { } t && keyName(t.Binding) is { } name)
            {
                text = string.Concat(text.AsSpan(0, i), name, text.AsSpan(tokenAt + t.Token.Length));
                i += name.Length;
            }

            i++;
        }

        return text;
    }

    private static (string Token, string Binding)? Match(string text, int at)
    {
        foreach ((string token, string binding) in Tokens)
        {
            if (string.Compare(text, at, token, 0, token.Length, StringComparison.OrdinalIgnoreCase) == 0 && at + token.Length <= text.Length)
            {
                return (token, binding);
            }
        }

        return null;
    }
}
