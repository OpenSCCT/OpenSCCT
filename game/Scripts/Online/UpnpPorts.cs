using System;
using System.Globalization;
using System.Threading.Tasks;
using Godot;
using OpenScct.Net;
using OpenScct.Provenance;

namespace OpenScctGame.Online;

/// <summary>
/// UPnP port mapping for a listen host (rl:net.upnp, spec/native/reloaded-features-from-code.md rule 14): finds the
/// router, maps the game port (UDP, same port outside and inside, a 24 h lease) and says how it went, naming the port
/// to forward by hand when it did not. Runs on a worker thread (discovery waits up to two seconds). Only the game
/// client maps ports; a dedicated server on a VPS has none to map.
/// <para>Intentional OpenSCCT deviation: PCP and NAT-PMP (<see cref="PortControl"/>) are asked first, for routers without UPnP.</para>
/// </summary>
[PortOf("rl:net.upnp", Spec = "spec/native/reloaded-features-from-code.md#3-upnp")]
public sealed class UpnpPorts
{
    /// <summary>Lease of a mapping, in seconds.</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100bd5f0: UPNP_AddPortMapping lease 86400")]
    public const int LeaseSeconds = 86400;

    private Upnp? _upnp;
    private PortControl? _control;
    private int _mapped;
    private readonly object _gate = new();
    private bool _removed;

    /// <summary>The router's public address once the mapping worked, else null.</summary>
    public string? ExternalAddress { get; private set; }

    /// <summary>Maps <paramref name="port"/>; the task's result is a diagnostic for the host log.</summary>
    public Task<string> MapAsync(int port) => Task.Run(async () =>
    {
        if (await PortControl.MapAsync(port).ConfigureAwait(false) is not { } control)
        {
            return Map(port);
        }

        lock (_gate)
        {
            if (_removed)
            {
                control.Dispose();
                return "PCP: the host closed before the port was forwarded.";
            }

            _control = control;
        }

        ExternalAddress = control.External.Address.ToString();
        Mapped = control.External.ToString();
        return string.Create(CultureInfo.InvariantCulture, $"PCP: UDP port {port} is forwarded on the router ({control.External}).");
    });

    /// <summary>The outside address and port that lead here once a mapping worked, else null.</summary>
    public string? Mapped { get; private set; }

    private string Map(int port)
    {
        try
        {
            var upnp = new Upnp();
            int discover = upnp.Discover(2000, 2, "InternetGatewayDevice");
            if (discover != (int)Upnp.UpnpResult.Success || upnp.GetGateway() is not { } gateway || !gateway.IsValidGateway())
            {
                return Manual(port, "no UPnP router answered");
            }

            // A mapping left by an earlier session goes first, as Reloaded does.
            upnp.DeletePortMapping(port, "UDP");
            int result = upnp.AddPortMapping(port, port, "OpenSCCT game", "UDP", LeaseSeconds);
            if (result != (int)Upnp.UpnpResult.Success)
            {
                return Manual(port, "the router refused the mapping (" + ((Upnp.UpnpResult)result).ToString() + ")");
            }

            lock (_gate)
            {
                if (_removed)
                {
                    // The host closed while the router was being found: the mapping just made is taken back.
                    upnp.DeletePortMapping(port, "UDP");
                    return "UPnP: the host closed before the port was forwarded.";
                }

                _upnp = upnp;
                _mapped = port;
            }

            ExternalAddress = upnp.QueryExternalAddress();
            Mapped = System.Net.IPAddress.TryParse(ExternalAddress, out System.Net.IPAddress? outside) ? new System.Net.IPEndPoint(outside, port).ToString() : null;
            return string.Create(CultureInfo.InvariantCulture, $"UPnP: UDP port {port} is forwarded on the router ({ExternalAddress}).");
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return Manual(port, e.Message);
        }
    }

    private static string Manual(int port, string why) =>
        string.Create(CultureInfo.InvariantCulture,
            $"UPnP: {why}. Forward UDP port {port} on your router by hand, or players will join through the master's relay.");

    /// <summary>Removes the mapping this host made.</summary>
    public void Remove()
    {
        Upnp? upnp;
        lock (_gate)
        {
            _removed = true;
            _control?.Dispose();
            upnp = _upnp;
        }

        if (upnp is not null && _mapped > 0)
        {
            try
            {
                upnp.DeletePortMapping(_mapped, "UDP");
            }
            catch (InvalidOperationException)
            {
            }

            _upnp = null;
            _mapped = 0;
        }
    }
}
