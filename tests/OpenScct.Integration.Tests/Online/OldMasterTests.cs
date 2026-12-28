using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Core.Engine;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>
/// This build's host and players with a master of an earlier release, which knows nothing of host keys and further
/// addresses. The master is that release's own program: SVM_OLD_MASTER names its svm-master.dll (build the
/// release's tag). Skipped without it.
/// </summary>
public sealed class OldMasterTests(ITestOutputHelper output)
{
    private const string Key = "key";

    private sealed class Scene : IDisposable
    {
        private readonly Process _master;
        private readonly string _folder;
        private int _players;

        public Scene(NatKind host)
        {
            string? program = Environment.GetEnvironmentVariable("SVM_OLD_MASTER");
            Assert.SkipWhen(string.IsNullOrEmpty(program), "SVM_OLD_MASTER names no earlier master.");
            Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "The TestBox fixture is not in this checkout.");
            using (var free = new TcpListener(IPAddress.Loopback, 0))
            {
                free.Start();
                Url = "http://127.0.0.1:" + OnlineRig.Port(((IPEndPoint)free.LocalEndpoint).Port);
            }

            _folder = Directory.CreateTempSubdirectory("openscct-old-master-").FullName;
            string config = Path.Combine(_folder, "svm-master.json");
            File.WriteAllText(config, JsonSerializer.Serialize(new
            {
                Master = new
                {
                    HttpUrl = Url, PublicHost = "127.0.0.1", UdpBind = "127.0.0.1", IntroducerPort = 0, RelayPort = 0, ProbePort = 0,
                    HeartbeatSeconds = 5, ExpirySeconds = 15, RegistrationSeconds = 15, InviteKeys = new[] { Key },
                    ProgressReportUrl = "http://127.0.0.1:9/",
                },
            }));
            _master = Process.Start(new ProcessStartInfo("dotnet", [program!, "--config", config])
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _folder,
            })!;
            using var http = new HttpClient();
            http.DefaultRequestHeaders.Add("X-Svm-Key", Key);
            string status = string.Empty;
            Assert.True(SpinWait.SpinUntil(() =>
            {
                try
                {
#pragma warning disable xUnit1031
                    status = http.GetStringAsync(Url + "/api/v1/status").GetAwaiter().GetResult();
#pragma warning restore xUnit1031
                    return true;
                }
                catch (HttpRequestException)
                {
                    Thread.Sleep(100);
                    return false;
                }
            }, 20_000), "the old master did not start");
            using JsonDocument parsed = JsonDocument.Parse(status);
            Version = parsed.RootElement.GetProperty("masterVersion").GetString()!;

            HostBox = new NatBox(host, 15);
            var clock = new WallClock();
            Udp = LiteNetLibTransport.Listen(0, 16, true, LiteNetLibTransport.DefaultConnectionKey, null, host == NatKind.None ? null : HostBox);
            HostBox.InsidePort = Udp.LocalPort;
            OnlineServerSettings settings = OnlineRig.Settings(MapCatalog.TestBox) with
            {
                AutoLaunch = false, Master = new MasterLinkSettings { Url = Url, InviteKey = Key },
            };
            settings = settings with { Setup = settings.Setup with { SpyLives = 5, MercLives = 5, RespawnSeconds = 5 } };
            Rig = new OnlineRig(new OnlineServer(Udp, settings, clock.NowMicroseconds, Udp), clock);
            Browser = new MasterClient(Url, Key);
        }

        public string Url { get; }

        public string Version { get; }

        public OnlineRig Rig { get; }

        public NatBox HostBox { get; }

        public LiteNetLibTransport Udp { get; }

        public MasterClient Browser { get; }

        public T Ask<T>(Task<T> task)
        {
            Assert.True(Rig.RunUntil(() => task.IsCompleted, 10), "the master did not answer");
#pragma warning disable xUnit1031
            return task.GetAwaiter().GetResult();
#pragma warning restore xUnit1031
        }

        /// <summary>Waits until the list has the host with the wanted reachability, and gives its id.</summary>
        public ServerEntry Listed(Reachability wanted)
        {
            ServerEntry? entry = null;
            for (long until = Rig.Now + 40_000_000; Rig.Now < until && entry?.Reachability != wanted;)
            {
                entry = Ask(Browser.ListAsync()).Servers.SingleOrDefault();
                Rig.RunUntil(() => false, 0.3);
            }

            Assert.Equal(wanted, entry?.Reachability);
            Assert.True(Rig.RunUntil(() => Udp.RelayAcknowledged, 15));
            return entry!;
        }

        public JoinTarget Route(string id, ConnectPath path = ConnectPath.Auto)
        {
            JoinResponse join = Ask(Browser.JoinAsync(id));
            Assert.Null(join.HostKey);
            Assert.Empty(join.Candidates);
            return JoinTarget.FromJoin(join with { SameNetwork = false }, path);
        }

        public OnlineClient Join(JoinTarget target, NatBox box, int team, Func<OnlineClientSettings, OnlineClientSettings>? edit = null)
        {
            OnlineClientSettings settings = OnlineRig.ClientSettings("P" + ++_players, team) with
            {
                SocketFactory = () =>
                {
                    LiteNetLibTransport socket = LiteNetLibTransport.CreateClient(true, LiteNetLibTransport.DefaultConnectionKey, box);
                    box.InsidePort = socket.LocalPort;
                    return socket;
                },
            };
            return Rig.Add(new OnlineClient(target, edit?.Invoke(settings) ?? settings, Rig.Now));
        }

        public void Dispose()
        {
            Rig?.Dispose();
            HostBox?.Dispose();
            Browser?.Dispose();
            _master.Kill(entireProcessTree: true);
            _master.WaitForExit();
            _master.Dispose();
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Theory]
    [InlineData(NatKind.None, NatKind.Restricted, Reachability.Direct, ConnectPath.Auto, ConnectKind.Direct)]
    [InlineData(NatKind.None, NatKind.Symmetric, Reachability.Direct, ConnectPath.Direct, ConnectKind.Direct)]
    [InlineData(NatKind.None, NatKind.Symmetric, Reachability.Direct, ConnectPath.Relay, ConnectKind.Relay)]
    [InlineData(NatKind.Restricted, NatKind.Restricted, Reachability.NeedsIntro, ConnectPath.Auto, ConnectKind.Intro)]
    [InlineData(NatKind.Restricted, NatKind.Restricted, Reachability.NeedsIntro, ConnectPath.Intro, ConnectKind.Intro)]
    [InlineData(NatKind.Restricted, NatKind.Symmetric, Reachability.NeedsIntro, ConnectPath.Auto, ConnectKind.Relay)]
    [InlineData(NatKind.Symmetric, NatKind.Symmetric, Reachability.RelayOnly, ConnectPath.Auto, ConnectKind.Relay)]
    public void PlayersGetInByTheListAndByTheServersId(NatKind host, NatKind player, Reachability reachability, ConnectPath path, ConnectKind way)
    {
        using var scene = new Scene(host);
        ServerEntry entry = scene.Listed(reachability);

        // By the list, then by the id someone was sent (which asks for the one server first).
        foreach (string id in new[] { entry.Id, scene.Ask(scene.Browser.ServerAsync(entry.Id, TestContext.Current.CancellationToken)).Id })
        {
            using var box = new NatBox(player, 15);
            long start = scene.Rig.Now;
            OnlineClient client = scene.Join(scene.Route(id, path), box, 0);
            Assert.True(scene.Rig.RunUntil(() => client.State is OnlineClientState.Lobby or OnlineClientState.Failed, 20));
            output.WriteLine($"master {scene.Version}, host {host}, player {player}, {path}: {client.State} after {(scene.Rig.Now - start) / 1e6:F2} s by {client.ConnectedVia?.Kind} {client.Error}");
            Assert.Equal(OnlineClientState.Lobby, client.State);
            Assert.True(scene.Rig.RunUntil(() => client.ConnectedVia!.Kind == way, 6), client.ConnectedVia!.Describe());
            client.Leave();
            Assert.True(scene.Rig.RunUntil(() => scene.Rig.Server.Players.Count == 0, 20));
        }
    }

    [Theory]
    [InlineData(NatKind.None, NatKind.Restricted, Reachability.Direct)]
    [InlineData(NatKind.Restricted, NatKind.Restricted, Reachability.NeedsIntro)]
    [InlineData(NatKind.Symmetric, NatKind.Symmetric, Reachability.RelayOnly)]
    public void APlayerWhoLosesHisLineInARoundRejoinsIt(NatKind host, NatKind player, Reachability reachability)
    {
        using var scene = new Scene(host);
        ServerEntry entry = scene.Listed(reachability);
        using NatBox box = new(player, 15), mateBox = new(player, 15), mercBox = new(player, 15);
        Task<JoinTarget> Again() => scene.Browser.JoinAsync(entry.Id, TestContext.Current.CancellationToken).ContinueWith(
            t => JoinTarget.FromJoin(t.GetAwaiter().GetResult() with { SameNetwork = false }), TaskScheduler.Default);
        OnlineClient client = scene.Join(scene.Route(entry.Id), box, 0, s => s with { ReconnectSeconds = 60, RefreshTarget = Again });
        scene.Join(scene.Route(entry.Id), mateBox, 0);
        scene.Join(scene.Route(entry.Id), mercBox, 1);
        Assert.True(scene.Rig.RunUntil(() => scene.Rig.Clients.All(c => c.State == OnlineClientState.Lobby && c.Lobby.Players.Count == 3), 20));
        foreach (OnlineClient c in scene.Rig.Clients)
        {
            c.SetReady(true);
        }

        Assert.True(scene.Rig.RunUntil(() => client.Lobby.Players.All(p => p.Ready), 10));
        client.Launch();
        bool Playing() => client.State == OnlineClientState.Match && client.Session?.LocalPlayer?.Pawn is not null;
        Assert.True(scene.Rig.RunUntil(() => Playing() && scene.Rig.Clients.All(c => c.State == OnlineClientState.Match), 40));
        box.Cut = true;
        Assert.True(scene.Rig.RunUntil(() => client.Reconnecting, 30));
        box.Cut = false;
        Assert.True(scene.Rig.RunUntil(() => !client.Reconnecting && client.State == OnlineClientState.Match, 50), client.State + " " + client.Error);
        Assert.Equal(3, scene.Rig.Server.Players.Count);
        Assert.All(scene.Rig.Clients, c => Assert.Equal(OnlineClientState.Match, c.State));
        output.WriteLine($"master {scene.Version}, host {host}: back in the round by {client.ConnectedVia?.Kind}");
    }
}
