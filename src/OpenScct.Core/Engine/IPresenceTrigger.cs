namespace OpenScct.Core.Engine;

/// <summary>
/// An event source whose occupants can keep an automatic door open. Relays pass on the original source, so the door can
/// ask it directly instead of needing repeated events.
/// </summary>
public interface IPresenceTrigger
{
    bool IsPresenceActive { get; }
}
