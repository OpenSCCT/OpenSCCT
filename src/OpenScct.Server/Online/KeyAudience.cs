using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace OpenScct.Server.Online;

/// <summary>
/// Which server a player means to join, as his game signs it into the answer to a join challenge
/// (<see cref="PlayerKey"/>): the master's id of the server when he came through the master, and the IP address his
/// game dialled. Without it a server could pass another server's challenge on to its own players and use their answer
/// to log in there under their key. <see cref="None"/> stands for a part he does not know.
/// </summary>
public readonly record struct KeyAudience(string ServerId, string Address)
{
    public const string None = "-";

    /// <summary>The audience of a connection to <paramref name="dialled"/> ("ip:port"; a relay route, "relay ip:port", has no address of the server).</summary>
    public static KeyAudience Of(string? serverId, string? dialled) => new(
        serverId is { Length: > 0 and <= 32 } id && IsWord(id) ? id : None,
        dialled is not null && IPEndPoint.TryParse(dialled, out IPEndPoint? at) ? at.Address.ToString() : None);

    private static bool IsWord(string text)
    {
        foreach (char c in text)
        {
            if (!char.IsAsciiLetterOrDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// False when this names another server: a master id <paramref name="isOurId"/> does not know, with an address that
    /// is not ours either (<paramref name="publicAddress"/>, null when not known, and <paramref name="own"/>), for a
    /// player who comes from <paramref name="remote"/> ("ip:port"). What cannot be judged counts as true. So does a
    /// typed address without an id: a server behind a VPN, a tunnel or a container is reached by addresses it does not
    /// know, and its players' keys must count.
    /// </summary>
    public bool Means(Func<string, bool> isOurId, string? publicAddress, IReadOnlyCollection<IPAddress> own, string? remote)
    {
        ArgumentNullException.ThrowIfNull(isOurId);
        ArgumentNullException.ThrowIfNull(own);
        if (ServerId == None || isOurId(ServerId))
        {
            return true;
        }

        // An id we do not know: another server's, or ours from before a restart. The address decides.
        if (!IPAddress.TryParse(Address, out IPAddress? dialled))
        {
            return false;
        }

        if (IPAddress.IsLoopback(dialled) || IsPrivate(dialled))
        {
            // The same private address exists in many homes: it can only mean this server to someone on a private network.
            return remote is null || !IPEndPoint.TryParse(remote, out IPEndPoint? at) || IPAddress.IsLoopback(at.Address) || IsPrivate(at.Address);
        }

        return Contains(own, dialled) || !IPAddress.TryParse(publicAddress, out IPAddress? open) || IsPrivate(open) ||
            open.AddressFamily != dialled.AddressFamily || open.Equals(dialled);
    }

    private static bool Contains(IReadOnlyCollection<IPAddress> list, IPAddress address)
    {
        foreach (IPAddress a in list)
        {
            if (a.Equals(address))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsPrivate(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal || address.IsIPv6SiteLocal;
        }

        Span<byte> b = stackalloc byte[4];
        address.TryWriteBytes(b, out _);
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    /// <summary>The addresses of this machine's network interfaces.</summary>
    public static IReadOnlyCollection<IPAddress> OwnAddresses()
    {
        var list = new List<IPAddress>();
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                foreach (UnicastIPAddressInformation a in nic.GetIPProperties().UnicastAddresses)
                {
                    list.Add(a.Address);
                }
            }
        }
        catch (NetworkInformationException)
        {
            // Unknown addresses only make a key count less often.
        }

        return list;
    }
}
