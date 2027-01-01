using OpenScct.Core;
using OpenScct.Core.Engine;

namespace OpenScct.Game.Devices;

/// <summary>
/// Sends the replicated functions of map devices. Parameters are filled from the call's fields by type, as
/// <c>NetGameHost</c> does. A level service.
/// </summary>
public interface IDeviceNet
{
    /// <summary>
    /// Sends a call where its replication condition says. True when the function must also, or only, run here.
    /// </summary>
    bool Call(Actor Self, in GameCall Call);
}

/// <summary><see cref="IDeviceNet"/> without a network: every call runs here.</summary>
public sealed class DeviceNetLocal : IDeviceNet
{
    public static readonly DeviceNetLocal Instance = new();

    private DeviceNetLocal()
    {
    }

    public bool Call(Actor Self, in GameCall Call) => true;
}
