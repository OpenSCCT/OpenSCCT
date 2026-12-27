using System.Collections.Generic;

namespace OpenScctGame.Controls;

/// <summary>Hold sources are tracked independently so releasing one key never cancels another held source.</summary>
public sealed class InputActionState
{
    private readonly HashSet<string> _walkHeld = new();
    private readonly HashSet<string> _scopeHeld = new();
    private readonly HashSet<string> _perspectiveHeld = new(System.StringComparer.OrdinalIgnoreCase);
    private bool _walkToggle;
    private bool _perspectiveToggle;
    public bool ScopeHeld => _scopeHeld.Count > 0;
    public bool SpyFirstPersonRequested => _perspectiveToggle || _perspectiveHeld.Count > 0;
    /// <summary>
    /// The walk state after an input. A key toggles or holds. A wheel notch has a direction instead: up runs and down
    /// walks, so another notch the same way changes nothing. The original's WheelUp sets bFastSpeed and its WheelDown
    /// clears it, and there is no step between (spec/movement/input-and-rotation.md, bFastSpeed).
    /// </summary>
    public bool Walk(string source, bool pressed, bool hold, bool pulse)
    {
        if (pulse && BindingKey.WheelDirection(source) is not 0 and int wheel)
        {
            if (pressed && wheel > 0) Run();
            else if (pressed) _walkToggle = true;
        }
        else if (hold && !pulse)
        {
            if (pressed) _walkHeld.Add(source); else _walkHeld.Remove(source);
        }
        else if (pressed) _walkToggle = !_walkToggle;
        return _walkToggle || _walkHeld.Count > 0;
    }
    public bool Scope(string source, bool pressed)
    {
        if (pressed) _scopeHeld.Add(source); else _scopeHeld.Remove(source);
        return _scopeHeld.Count > 0;
    }
    public bool SpyPerspective(string source, bool pressed, bool hold, bool pulse)
    {
        if (hold && !pulse)
        {
            if (pressed) _perspectiveHeld.Add(source); else _perspectiveHeld.Remove(source);
        }
        else if (pressed) _perspectiveToggle = !_perspectiveToggle;
        return SpyFirstPersonRequested;
    }
    public void SetSpyFirstPerson(bool firstPerson)
    {
        // A direct choice supersedes both the toggle and any held perspective sources.
        _perspectiveToggle = firstPerson;
        _perspectiveHeld.Clear();
    }
    public void Run() { _walkToggle = false; _walkHeld.Clear(); }
    public void Clear() { Run(); _scopeHeld.Clear(); _perspectiveHeld.Clear(); _perspectiveToggle = false; }
}
