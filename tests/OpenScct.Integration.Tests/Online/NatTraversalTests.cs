using System;
using System.Linq;
using System.Threading.Tasks;
using OpenScct.Master;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>
/// Joining a listed server through routers of every kind, with a real master, introducer and relay: whoever sits
/// behind what, the player gets in, directly when the routers allow it.
/// </summary>
public sealed class NatTraversalTests(ITestOutputHelper output)
{
    private const string Key = "key";

    /// <summary>The server's first connection.</summary>
    private static readonly EndpointId s_first = new(1);

    private sealed class Scene : IDisposable
    {
        public required MasterHost Master { get; init; }

        public required OnlineRig Rig { get; init; }

        public required NatBox HostBox { get; init; }

        public required MasterClient Browser { get; init; }

        public required LiteNetLibTransport Udp { get; init; }

        public void Dispose()
        {
            Rig.Dispose();
            HostBox.Dispose();
            Browser.Dispose();
        }
    }

    private static async Task<Scene> Host(NatKind kind, double loss, int seed)
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "The TestBox fixture is not in this checkout.");
        MasterHost master = await MasterHost.StartAsync(MasterTests.LocalOptions(Key), cancellationToken: TestContext.Current.CancellationToken);
        var clock = new WallClock();
        var box = new NatBox(kind, 15, loss, seed);
        LiteNetLibTransport udp = LiteNetLibTransport.Listen(0, 16, true, LiteNetLibTransport.DefaultConnectionKey, null, kind == NatKind.None ? null : box);
        box.InsidePort = udp.LocalPort;
        OnlineServerSettings settings = OnlineRig.Settings(MapCatalog.TestBox) with
        {
            AutoLaunch = false, Master = new MasterLinkSettings { Url = master.HttpAddress, InviteKey = Key },
        };
        var rig = new OnlineRig(new OnlineServer(udp, settings, clock.NowMicroseconds, udp), clock);
        Assert.True(rig.RunUntil(() => udp.RelayAcknowledged && master.Registry.Snapshot() is [{ NatExternal: not null, ProbePending: false }], 25), "not registered");
        return new Scene { Master = master, Rig = rig, HostBox = box, Browser = new MasterClient(master.HttpAddress, Key), Udp = udp };
    }

    private static (OnlineClient Client, NatBox Box) Join(Scene scene, NatKind kind, double loss, int seed)
    {
        ServerRecord record = Assert.Single(scene.Master.Registry.Snapshot());
        Task<JoinResponse> asked = scene.Browser.JoinAsync(record.Id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(scene.Rig.RunUntil(() => asked.IsCompleted, 10));

        // Everything is on 127.0.0.1 here; in the world the two would have different public addresses.
        JoinResponse join = asked.Result with { SameNetwork = false };
        var box = new NatBox(kind, 15, loss, seed);
        OnlineClientSettings settings = OnlineRig.ClientSettings("P" + seed, 0) with
        {
            SocketFactory = () =>
            {
                LiteNetLibTransport socket = LiteNetLibTransport.CreateClient(true, LiteNetLibTransport.DefaultConnectionKey, box);
                box.InsidePort = socket.LocalPort;
                return socket;
            },
        };
        return (scene.Rig.Add(new OnlineClient(JoinTarget.FromJoin(join), settings, scene.Rig.Now)), box);
    }

    [Theory]
    [InlineData(NatKind.None, NatKind.Restricted, 0.0, ConnectKind.Direct)]
    [InlineData(NatKind.None, NatKind.Symmetric, 0.05, ConnectKind.Direct)]
    [InlineData(NatKind.Open, NatKind.Restricted, 0.0, ConnectKind.Direct)]
    [InlineData(NatKind.Open, NatKind.Symmetric, 0.0, ConnectKind.Direct)]
    [InlineData(NatKind.Restricted, NatKind.Open, 0.0, ConnectKind.Intro)]
    [InlineData(NatKind.Restricted, NatKind.Restricted, 0.0, ConnectKind.Intro)]
    [InlineData(NatKind.Restricted, NatKind.Restricted, 0.05, ConnectKind.Intro)]
    [InlineData(NatKind.Restricted, NatKind.Symmetric, 0.0, ConnectKind.Relay)]
    [InlineData(NatKind.Symmetric, NatKind.Open, 0.0, ConnectKind.Intro)]
    [InlineData(NatKind.Symmetric, NatKind.Restricted, 0.0, ConnectKind.Relay)]
    [InlineData(NatKind.Symmetric, NatKind.Symmetric, 0.0, ConnectKind.Relay)]
    [InlineData(NatKind.Symmetric, NatKind.Symmetric, 0.05, ConnectKind.Relay)]
    public async Task EveryPairOfRoutersGetsTogether(NatKind host, NatKind player, double loss, ConnectKind way)
    {
        using Scene scene = await Host(host, loss, 3);
        await using MasterHost master = scene.Master;
        long start = scene.Rig.Now;
        (OnlineClient client, NatBox box) = Join(scene, player, loss, 5);
        using (box)
        {
            long asked = scene.Rig.Now;
            Assert.True(scene.Rig.RunUntil(() => client.State is OnlineClientState.Lobby or OnlineClientState.Failed, 40));
            output.WriteLine($"host {host}, player {player}, loss {loss:P0}: in the lobby after {(scene.Rig.Now - asked) / 1e6:F2} s by {client.ConnectedVia?.Kind}; {string.Join(" / ", client.ConnectLog)}");
            Assert.Equal(OnlineClientState.Lobby, client.State);

            // The relay may be first; the better way takes over soon after.
            // A punch and the outside address the master saw are the same way for a client: whichever it learns first names it.
            bool Is() => client.ConnectedVia!.Kind == way || (way != ConnectKind.Relay && client.ConnectedVia!.Kind != ConnectKind.Relay);
            Assert.True(scene.Rig.RunUntil(Is, 6), client.ConnectedVia!.Describe());
            scene.Rig.RunUntil(() => false, 1);
            Assert.Equal(OnlineClientState.Lobby, client.State);
            Assert.True(Is());
            Assert.Equal(way == ConnectKind.Relay, scene.Udp.RemoteAddress(s_first)!.StartsWith("relay ", StringComparison.Ordinal));
        }
    }

    /// <summary>The router restarts (or the phone leaves the Wi-Fi) in the middle of a visit, directly and over the relay.</summary>
    [Theory]
    [InlineData(NatKind.None, NatKind.Restricted)]
    [InlineData(NatKind.Symmetric, NatKind.Symmetric)]
    public async Task ANewAddressInTheMiddleOfAVisitIsNotNoticed(NatKind host, NatKind player)
    {
        using Scene scene = await Host(host, 0, 3);
        await using MasterHost master = scene.Master;
        (OnlineClient client, NatBox box) = Join(scene, player, 0, 5);
        using (box)
        {
            Assert.True(scene.Rig.RunUntil(() => client.State == OnlineClientState.Lobby, 20));
            scene.Rig.RunUntil(() => false, 1);
            string? before = scene.Udp.RemoteAddress(s_first);
            long heard = client.Session!.Connection!.Stats.InPackets;
            box.Rebind();
            Assert.True(scene.Rig.RunUntil(() => client.Session!.Connection!.Stats.InPackets > heard + 5, 4));
            scene.Rig.RunUntil(() => false, 1);
            Assert.Equal(OnlineClientState.Lobby, client.State);
            Assert.Single(scene.Rig.Server.Players);
            if (host == NatKind.None)
            {
                Assert.NotEqual(before, scene.Udp.RemoteAddress(s_first));
            }
        }
    }

    [Fact]
    public async Task AServerWithAnotherKeyThanTheListedOneIsNotJoined()
    {
        using Scene scene = await Host(NatKind.None, 0, 3);
        await using MasterHost master = scene.Master;
        ServerRecord record = Assert.Single(scene.Master.Registry.Snapshot());
        Assert.Equal(scene.Udp.Identity!.Fingerprint, record.Last.HostKey);
        Task<JoinResponse> asked = scene.Browser.JoinAsync(record.Id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(scene.Rig.RunUntil(() => asked.IsCompleted, 10));
        JoinResponse join = await asked;
        Assert.Equal(record.Last.HostKey, join.HostKey);
        OnlineClient client = scene.Rig.Add(new OnlineClient(JoinTarget.FromJoin(join with { HostKey = HostIdentity.Create().Fingerprint }),
            OnlineRig.ClientSettings("P", 0) with { Password = "secret" }, scene.Rig.Now));
        Assert.True(scene.Rig.RunUntil(() => client.State == OnlineClientState.Failed, 15));
        Assert.Contains("Another server answered", client.Error, StringComparison.Ordinal);
        Assert.Empty(scene.Rig.Server.Players);

        // A master from before the key was handed out: the player gets in as he always did.
        client = scene.Rig.Add(new OnlineClient(JoinTarget.FromJoin(join with { HostKey = null, Candidates = [] }), OnlineRig.ClientSettings("Q", 0), scene.Rig.Now));
        Assert.True(scene.Rig.RunUntil(() => client.State == OnlineClientState.Lobby, 15), client.Error);
    }
}
