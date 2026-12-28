using System;
using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace OpenScct.Net;

/// <summary>
/// Asks the router to forward a UDP port with PCP (RFC 6887) and NAT-PMP (RFC 6886), which many routers without UPnP
/// speak. Both questions go out together and the first yes counts. The lease is renewed until <see cref="Dispose"/>, which
/// gives the port back.
/// </summary>
public sealed class PortControl : IDisposable
{
    public const int GatewayPort = 5351;

    /// <summary>A mapping's life; it is renewed at half of it, and gone two hours after a crash.</summary>
    public const int LeaseSeconds = 7200;

    /// <summary>What each question waits for its answer, in milliseconds: without such a router all is over in 1.75 s.</summary>
    private static readonly int[] s_waits = [250, 500, 1000];

    private readonly IPEndPoint _gateway;
    private readonly int _port;
    private readonly byte[] _nonce = RandomNumberGenerator.GetBytes(12);
    private readonly CancellationTokenSource _stop = new();

    private PortControl(IPEndPoint gateway, int port)
    {
        _gateway = gateway;
        _port = port;
    }

    /// <summary>The router's outside address and the port that leads here.</summary>
    public IPEndPoint External { get; private set; } = new(IPAddress.Any, 0);

    /// <summary>Forwards <paramref name="port"/>; null when no router said yes in time. Never throws for network reasons.</summary>
    public static async Task<PortControl?> MapAsync(int port, IPEndPoint? gateway = null)
    {
        gateway ??= FindGateway() is { } found ? new IPEndPoint(found, GatewayPort) : null;
        if (gateway is null)
        {
            return null;
        }

        var control = new PortControl(gateway, port);
        if (await control.AskAsync(LeaseSeconds).ConfigureAwait(false) is not { } external)
        {
            control.Dispose();
            return null;
        }

        control.External = external;
        _ = control.RenewAsync();
        return control;
    }

    private static IPAddress? FindGateway()
    {
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                foreach (GatewayIPAddressInformation g in nic.GetIPProperties().GatewayAddresses)
                {
                    if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))
                    {
                        return g.Address;
                    }
                }
            }
        }
        catch (NetworkInformationException)
        {
        }

        return null;
    }

    private async Task RenewAsync()
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(LeaseSeconds / 2), _stop.Token).ConfigureAwait(false);
                if (await AskAsync(LeaseSeconds).ConfigureAwait(false) is { } external)
                {
                    External = external;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<IPEndPoint?> AskAsync(int lease)
    {
        try
        {
            using var socket = new UdpClient(AddressFamily.InterNetwork);
            socket.Connect(_gateway);
            byte[] pcp = PcpRequest(((IPEndPoint)socket.Client.LocalEndPoint!).Address, lease), pmp = PmpRequest(lease);
            IPAddress? address = null;
            int mapped = 0;
            foreach (int wait in s_waits)
            {
                using var timeout = new CancellationTokenSource(wait);
                try
                {
                    await socket.SendAsync(pcp, timeout.Token).ConfigureAwait(false);
                    await socket.SendAsync(new byte[2], timeout.Token).ConfigureAwait(false);
                    await socket.SendAsync(pmp, timeout.Token).ConfigureAwait(false);
                    while (true)
                    {
                        byte[] answer = (await socket.ReceiveAsync(timeout.Token).ConfigureAwait(false)).Buffer;
                        if (ReadPcp(answer) is { } external)
                        {
                            return external;
                        }

                        // NAT-PMP tells the address and the port in two answers.
                        if (answer.Length >= 12 && answer[0] == 0 && BinaryPrimitives.ReadUInt16BigEndian(answer.AsSpan(2)) == 0)
                        {
                            if (answer[1] == 128)
                            {
                                address = new IPAddress(answer.AsSpan(8, 4));
                            }
                            else if (answer[1] == 129 && answer.Length >= 16 && BinaryPrimitives.ReadUInt16BigEndian(answer.AsSpan(8)) == _port)
                            {
                                mapped = BinaryPrimitives.ReadUInt16BigEndian(answer.AsSpan(10));
                            }

                            if (address is not null && mapped != 0)
                            {
                                return new IPEndPoint(address, mapped);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // Ask again.
                }
                catch (SocketException)
                {
                    // Nothing listens there (the refusal came back); the router may still be starting.
                    await Task.Delay(wait).ConfigureAwait(false);
                }
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
        }

        return null;
    }

    private byte[] PmpRequest(int lease)
    {
        var request = new byte[12];
        request[1] = 1;
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(4), (ushort)_port);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(6), (ushort)(lease == 0 ? 0 : _port));
        BinaryPrimitives.WriteUInt32BigEndian(request.AsSpan(8), (uint)lease);
        return request;
    }

    private byte[] PcpRequest(IPAddress own, int lease)
    {
        var request = new byte[60];
        request[0] = 2;
        request[1] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(request.AsSpan(4), (uint)lease);
        own.MapToIPv6().TryWriteBytes(request.AsSpan(8), out _);
        _nonce.CopyTo(request, 24);
        request[36] = 17;
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(40), (ushort)_port);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(42), (ushort)_port);
        IPAddress.Any.MapToIPv6().TryWriteBytes(request.AsSpan(44), out _);
        return request;
    }

    private IPEndPoint? ReadPcp(byte[] answer)
    {
        if (answer.Length < 60 || answer[0] != 2 || answer[1] != 0x81 || answer[3] != 0 || !answer.AsSpan(24, 12).SequenceEqual(_nonce))
        {
            return null;
        }

        var address = new IPAddress(answer.AsSpan(44, 16));
        return new IPEndPoint(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address, BinaryPrimitives.ReadUInt16BigEndian(answer.AsSpan(42)));
    }

    /// <summary>Stops renewing and gives the port back (one packet of each kind, no answer awaited).</summary>
    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        _stop.Cancel();
        if (External.Port == 0)
        {
            return;
        }

        try
        {
            using var socket = new UdpClient(AddressFamily.InterNetwork);
            socket.Connect(_gateway);
            socket.Send(PcpRequest(((IPEndPoint)socket.Client.LocalEndPoint!).Address, 0));
            socket.Send(PmpRequest(0));
        }
        catch (SocketException)
        {
        }
    }
}
