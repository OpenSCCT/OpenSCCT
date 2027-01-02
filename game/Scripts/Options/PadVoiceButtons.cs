using System;
using System.Collections.Generic;

namespace OpenScctGame.Options;

/// <summary>
/// The controller's voice buttons. They work in play, in menus and in the lobby, and a held one keeps talking when a
/// menu opens or closes. <paramref name="send"/> gets the voice action ("voice", "teamvoice" or "mute"), a name for the
/// button, and whether it went down. No Godot types.
/// </summary>
public sealed class PadVoiceButtons(Action<string, string, bool> send)
{
    private const string SourcePrefix = "pad-voice:";
    private readonly PadBindingState _state = new();
    private readonly Dictionary<string, string> _held = new(StringComparer.Ordinal);

    /// <summary>Call every frame. In a menu the buttons that operate it do not talk.</summary>
    public void Update(IReadOnlyDictionary<string, string> bindings, IReadOnlySet<string> down, double delta, bool inMenu)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        foreach (PadBindingEvent ev in _state.Update(bindings, down, delta))
        {
            if (!ev.Pressed) Release(ev.Control);
            else if (VoiceIdOf(ev.Action) is { } id && !(inMenu && OperatesMenus(ev.Control)) && _held.TryAdd(ev.Control, id))
                send(id, SourcePrefix + ev.Control, true);
        }
    }

    /// <summary>Stops talking. Buttons in <paramref name="down"/> do nothing until they are let go.</summary>
    public void Stop(IReadOnlySet<string>? down = null)
    {
        foreach (string control in new List<string>(_held.Keys)) Release(control);
        _state.Reset(down);
    }

    public static bool IsVoice(string action) => VoiceIdOf(action) is not null;

    public static bool AnyIn(IReadOnlyDictionary<string, string> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        foreach (string action in bindings.Values)
            if (IsVoice(action)) return true;
        return false;
    }

    private void Release(string control)
    {
        if (_held.Remove(control, out string? id)) send(id, SourcePrefix + control, false);
    }

    private static string? VoiceIdOf(string action) => action switch
    {
        "Action:voice" => "voice",
        "Action:teamvoice" => "teamvoice",
        "Action:mute" => "mute",
        _ => null,
    };

    private static bool OperatesMenus(string control)
    {
        string button = control.EndsWith(":Hold", StringComparison.Ordinal) ? control[..^5] : control[(control.IndexOf('+', StringComparison.Ordinal) + 1)..];
        return button is "A" or "B" or "Start" or "Back" or "DpadUp" or "DpadDown" or "DpadLeft" or "DpadRight";
    }
}
