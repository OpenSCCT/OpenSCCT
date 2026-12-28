using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using LiteNetLib;
using Xunit;

namespace OpenScct.Net.Tests;

/// <summary>Who gets a connection slot of the UDP transport: the return-path check and the limits around it.</summary>
public sealed class ConnectionAdmissionTests
{
    /// <summary>A real connection request as it leaves a client, taken off the wire.</summary>
    private static byte[] CaptureRequest()
    {
        using var sink = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using LiteNetLibTransport client = LiteNetLibTransport.CreateClient(loopbackOnly: true);
        client.Connect("127.0.0.1:" + ((IPEndPoint)sink.Client.LocalEndPoint!).Port);
        sink.Client.ReceiveTimeout = 5000;
        IPEndPoint? from = null;
        return sink.Receive(ref from);
    }

    private static bool Until(Func<bool> done, int milliseconds = 5000)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < milliseconds)
        {
            if (done())
            {
                return true;
            }

            Thread.Sleep(2);
        }

        return done();
    }

    private static string Address(LiteNetLibTransport server) => "127.0.0.1:" + server.LocalPort;

    private static bool Reaches(LiteNetLibTransport server, LiteNetLibTransport client, EndpointId id, int milliseconds = 5000)
    {
        var buffer = new byte[server.MaxDatagramSize];
        byte[] name = BitConverter.GetBytes(client.LocalPort);
        return Until(() =>
        {
            client.TryReceive(buffer, out _, out _);
            client.Send(id, name);
            while (server.TryReceive(buffer, out _, out int length))
            {
                if (buffer.AsSpan(0, length).SequenceEqual(name))
                {
                    return true;
                }
            }

            return false;
        }, milliseconds);
    }

    [Fact]
    public void AReplayedRequestTakesNoSlot()
    {
        byte[] request = CaptureRequest();
        using LiteNetLibTransport server = LiteNetLibTransport.Listen(0, 5, loopbackOnly: true);
        var target = new IPEndPoint(IPAddress.Loopback, server.LocalPort);
        var forgers = new List<UdpClient>();
        try
        {
            for (int i = 0; i < 5; i++)
            {
                var forger = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                forgers.Add(forger);
                forger.Send(request, request.Length, target);
            }

            Assert.True(Until(() => { server.Poll(); return server.Guards[NetGuard.CookieAsked] >= 5; }));
            foreach (UdpClient forger in forgers)
            {
                forger.Client.ReceiveTimeout = 2000;
                IPEndPoint? from = null;
                Assert.True(forger.Receive(ref from).Length <= request.Length, "the answer is larger than the request");
            }

            // Every slot is still there for a client that answers.
            using LiteNetLibTransport client = LiteNetLibTransport.CreateClient(loopbackOnly: true);
            Assert.True(Reaches(server, client, client.Connect(Address(server))));
        }
        finally
        {
            forgers.ForEach(f => f.Dispose());
        }
    }

    [Fact]
    public void ACookieIsForOneAddressAndExpires()
    {
        var cookies = new ConnectionCookie();
        var client = new IPEndPoint(IPAddress.Parse("192.0.2.1"), 4000);
        var cookie = new byte[ConnectionCookie.Bytes];
        cookies.Write(client, 100_000, cookie);
        Assert.True(cookies.Check(client, cookie, 109_999));
        Assert.True(cookies.Check(client, cookie, 119_999));
        Assert.False(cookies.Check(client, cookie, 120_000));
        Assert.False(cookies.Check(new IPEndPoint(client.Address, 4001), cookie, 100_000));
        Assert.False(cookies.Check(new IPEndPoint(IPAddress.Parse("192.0.2.2"), 4000), cookie, 100_000));
        Assert.False(new ConnectionCookie().Check(client, cookie, 100_000));
    }

    [Fact]
    public void AFullServerSaysSo()
    {
        using LiteNetLibTransport server = LiteNetLibTransport.Listen(0, 1, loopbackOnly: true);
        using LiteNetLibTransport first = LiteNetLibTransport.CreateClient(loopbackOnly: true);
        Assert.True(Reaches(server, first, first.Connect(Address(server))));
        using LiteNetLibTransport second = LiteNetLibTransport.CreateClient(loopbackOnly: true);
        EndpointId id = second.Connect(Address(server));
        Assert.True(Until(() => { server.Poll(); second.Poll(); return second.EndpointFailure(id) is not null; }));
        Assert.Equal("The server is full.", second.EndpointFailure(id));
    }

    [Fact]
    public void AFullServerMakesRoomForANewcomerFromAnAddressFullOfStrangersButNotFromPlayers()
    {
        const int Slots = LiteNetLibTransport.MaxStrangersPerAddress + 2;
        using LiteNetLibTransport server = LiteNetLibTransport.Listen(0, Slots, loopbackOnly: true);
        server.RequiresAdmission = true;
        server.LimitLoopback = true;
        var clients = new List<LiteNetLibTransport>();
        LiteNetLibTransport Client(string address)
        {
            clients.Add(LiteNetLibTransport.CreateClientOn(IPAddress.Parse(address)));
            return clients[^1];
        }

        try
        {
            // One address takes every slot at once, none of them held back.
            for (int i = 0; i < Slots; i++)
            {
                LiteNetLibTransport c = Client("127.0.0.1");
                Assert.True(Reaches(server, c, c.Connect(Address(server))));
            }

            // Its first peer logs in, so its second is the oldest stranger.
            server.Admit(new EndpointId(1));
            LiteNetLibTransport player = Client("127.0.0.2");
            Assert.True(Reaches(server, player, player.Connect(Address(server))));
            Assert.Equal(1, server.Guards[NetGuard.StrangerMadeRoom]);
            Assert.NotNull(server.RemoteAddress(new EndpointId(1)));
            Assert.Null(server.RemoteAddress(new EndpointId(2)));

            // What is left could be a group of players logging in: they keep their places and the server is full.
            LiteNetLibTransport late = Client("127.0.0.3");
            EndpointId id = late.Connect(Address(server));
            Assert.False(Reaches(server, late, id, 700));
            Assert.Equal("The server is full.", late.EndpointFailure(id));
        }
        finally
        {
            clients.ForEach(c => c.Dispose());
        }
    }

    [Fact]
    public void AStrangerIsDroppedAndAPlayerStays()
    {
        using LiteNetLibTransport server = LiteNetLibTransport.Listen(0, 8, loopbackOnly: true);
        server.RequiresAdmission = true;
        server.StrangerMilliseconds = 600;
        using LiteNetLibTransport player = LiteNetLibTransport.CreateClient(loopbackOnly: true);
        using LiteNetLibTransport stranger = LiteNetLibTransport.CreateClient(loopbackOnly: true);
        EndpointId playerId = player.Connect(Address(server));
        Assert.True(Reaches(server, player, playerId));
        server.Admit(new EndpointId(1));
        Assert.True(Reaches(server, stranger, stranger.Connect(Address(server))));
        var buffer = new byte[server.MaxDatagramSize];
        Assert.True(Until(() =>
        {
            server.TryReceive(buffer, out _, out _);
            return server.RemoteAddress(new EndpointId(2)) is null;
        }));
        Assert.NotNull(server.RemoteAddress(new EndpointId(1)));
        Assert.True(Reaches(server, player, playerId));
    }

    [Fact]
    public void LoadingBeatsAreCountedAndNotHandedOn()
    {
        using LiteNetLibTransport server = LiteNetLibTransport.Listen(0, 4, loopbackOnly: true);
        using LiteNetLibTransport client = LiteNetLibTransport.CreateClient(loopbackOnly: true);
        EndpointId id = client.Connect(Address(server));
        Assert.True(Reaches(server, client, id));
        var buffer = new byte[server.MaxDatagramSize];
        Thread.Sleep(200);
        while (server.TryReceive(buffer, out _, out _))
        {
        }

        Action send = client.LoadingBeatSender(id)!;
        var loader = new Thread(() => send());
        loader.Start();
        loader.Join();
        int handedOn = 0;
        Assert.True(Until(() =>
        {
            handedOn += server.TryReceive(buffer, out _, out _) ? 1 : 0;
            return server.LoadingBeats(new EndpointId(1)) == 1;
        }));
        Assert.Equal(0, handedOn);
    }

    [Fact]
    public void AHostNameIsLookedUpWithoutHoldingTheCaller()
    {
        using LiteNetLibTransport server = LiteNetLibTransport.Listen(0, 4, loopbackOnly: true);
        using LiteNetLibTransport client = LiteNetLibTransport.CreateClient(loopbackOnly: true);
        Assert.True(Reaches(server, client, client.Connect("localhost:" + server.LocalPort)));

        EndpointId bad = client.Connect("no-such-host.invalid:5555");
        Assert.True(Until(() => { client.Poll(); return client.EndpointFailure(bad) is not null; }, 20_000));
    }

    [Fact]
    public void TheLinkRoundTripIsTheSocketsOwn()
    {
        using LiteNetLibTransport server = LiteNetLibTransport.Listen(0, 4, loopbackOnly: true);
        using LiteNetLibTransport client = LiteNetLibTransport.CreateClient(loopbackOnly: true);
        EndpointId id = client.Connect(Address(server));
        Assert.True(Reaches(server, client, id));

        // Both ends poll every 40 ms, as a slow frame does; the link itself takes no time.
        Assert.True(Until(() => { Thread.Sleep(40); server.Poll(); client.Poll(); return client.LinkRoundTripMicros(id) >= 0; }));
        Assert.True(client.LinkRoundTripMicros(id) < 30_000, client.LinkRoundTripMicros(id) + " us");
    }

    /// <summary>The other end as builds before the check are: LiteNetLib with the key string and nothing else.</summary>
    private static (LiteNetManager Manager, EventBasedLiteNetListener Events) OldBuild()
    {
        var events = new EventBasedLiteNetListener();
        events.ConnectionRequestEvent += request => request.AcceptIfKey(LiteNetLibTransport.DefaultConnectionKey);
        var manager = new LiteNetManager(events);
        Assert.True(manager.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, 0));
        return (manager, events);
    }

    [Fact]
    public void AnOldBuildStillGetsInFarEnoughToBeToldButOnlyAFew()
    {
        using LiteNetLibTransport server = LiteNetLibTransport.Listen(0, 1, loopbackOnly: true);
        var old = new List<LiteNetManager>();
        try
        {
            for (int i = 0; i < LiteNetLibTransport.MaxLegacyPeers + 2; i++)
            {
                LiteNetManager manager = OldBuild().Manager;
                old.Add(manager);
                manager.Connect("127.0.0.1", server.LocalPort, LiteNetLibTransport.DefaultConnectionKey);
            }

            int Connected()
            {
                server.Poll();
                old.ForEach(m => m.PollEvents());
                int n = 0;
                old.ForEach(m => n += m.ConnectedPeersCount);
                return n;
            }

            Assert.True(Until(() => Connected() == LiteNetLibTransport.MaxLegacyPeers && server.Guards[NetGuard.LegacyPeers] >= 2));

            // They hold no slot of a player: the only one is still free.
            using LiteNetLibTransport client = LiteNetLibTransport.CreateClient(loopbackOnly: true);
            Assert.True(Reaches(server, client, client.Connect(Address(server))));
        }
        finally
        {
            old.ForEach(m => m.Stop());
        }
    }

    [Fact]
    public void AnOldServerIsRecognizedAndNothingIsSentToItReadable()
    {
        (LiteNetManager server, EventBasedLiteNetListener events) = OldBuild();
        int datagrams = 0;
        events.NetworkReceiveEvent += (_, _, _) => datagrams++;
        try
        {
            using LiteNetLibTransport client = LiteNetLibTransport.CreateClient(loopbackOnly: true);
            EndpointId id = client.Connect("127.0.0.1:" + server.LocalPort);
            client.Send(id, "?Password=secret"u8);
            bool other = false;
            Assert.True(Until(() => { server.PollEvents(); client.Poll(); return client.EndpointFailure(id, out other) is not null; }));
            Assert.Equal(ControlMessage.VersionMismatchText, client.EndpointFailure(id));
            Assert.True(other);
            Assert.Equal(0, datagrams);
        }
        finally
        {
            server.Stop();
        }
    }
}
