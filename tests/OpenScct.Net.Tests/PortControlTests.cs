using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Xunit;

namespace OpenScct.Net.Tests;

public sealed class PortControlTests
{
    /// <summary>A router that speaks one of the two, loses the first packets and gives port 40001.</summary>
    private static (UdpClient Socket, ConcurrentQueue<byte[]> Asked) Router(bool pcp, int lose)
    {
        var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var asked = new ConcurrentQueue<byte[]>();
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    UdpReceiveResult got = await socket.ReceiveAsync();
                    byte[] q = got.Buffer;
                    asked.Enqueue(q);
                    if (lose-- > 0 || q[0] != (pcp ? 2 : 0))
                    {
                        continue;
                    }

                    byte[] a;
                    if (pcp)
                    {
                        a = [.. q];
                        a[1] |= 0x80;
                        BinaryPrimitives.WriteUInt16BigEndian(a.AsSpan(42), 40001);
                        IPAddress.Parse("203.0.113.9").MapToIPv6().TryWriteBytes(a.AsSpan(44), out _);
                    }
                    else if (q[1] == 0)
                    {
                        a = [0, 128, 0, 0, 0, 0, 0, 1, 203, 0, 113, 9];
                    }
                    else
                    {
                        a = new byte[16];
                        a[1] = 129;
                        q.AsSpan(4, 2).CopyTo(a.AsSpan(8));
                        BinaryPrimitives.WriteUInt16BigEndian(a.AsSpan(10), 40001);
                    }

                    await socket.SendAsync(a, got.RemoteEndPoint);
                }
            }
            catch (Exception e) when (e is ObjectDisposedException or SocketException)
            {
            }
        });
        return (socket, asked);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 4)]
    [InlineData(false, 0)]
    [InlineData(false, 4)]
    public async Task ThePortIsForwardedAndGivenBack(bool pcp, int lose)
    {
        (UdpClient router, ConcurrentQueue<byte[]> asked) = Router(pcp, lose);
        using (router)
        {
            PortControl? control = await PortControl.MapAsync(28888, (IPEndPoint)router.Client.LocalEndPoint!);
            Assert.Equal("203.0.113.9:40001", control!.External.ToString());
            asked.Clear();
            control.Dispose();
            await Task.Delay(200, TestContext.Current.CancellationToken);
            Assert.Contains(asked, q => q[0] == (pcp ? 2 : 0) && BinaryPrimitives.ReadUInt32BigEndian(q.AsSpan(pcp ? 4 : 8)) == 0);
        }
    }

    [Fact]
    public async Task ARouterThatDoesNotAnswerCostsTwoSecondsAtMost()
    {
        (UdpClient router, _) = Router(true, int.MaxValue);
        using (router)
        {
            long start = Stopwatch.GetTimestamp();
            Assert.Null(await PortControl.MapAsync(28888, (IPEndPoint)router.Client.LocalEndPoint!));
            Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 1.5, 3);
        }
    }
}
