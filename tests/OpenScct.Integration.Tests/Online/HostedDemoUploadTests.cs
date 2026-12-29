using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using OpenScct.Bots;
using OpenScct.Game.AI;
using OpenScct.Master;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>Demos of player-hosted rounds: up to the bucket from the host's game, down from the guests' Match history.</summary>
public sealed class HostedDemoUploadTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASignedInGuestIsSentTheDemoOnlyWhenTheUploadFails(bool works)
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "TestBox fixture is unavailable.");
        string folder = Path.Combine(Path.GetTempPath(), "openscct-hosted-demo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var upload = new TaskCompletionSource<bool>();
            string? uploaded = null;
            var settings = OnlineRig.Settings(MapCatalog.TestBox, timeLimit: 1) with
            {
                Dedicated = false, HostKey = "k", Bots = OnlineServerBots.Factory(new AiNavCache(string.Empty)), Profile = NetProfile.Enhanced,
                Master = new MasterLinkSettings { Url = "http://127.0.0.1:9" },
                UploadHostedDemo = path => { uploaded = path; return upload.Task; },
            };
            settings = settings with { Setup = settings.Setup with { Bots = BotFill.Fill, BotSkill = AiSkill.Easy } };
            var clock = new VirtualClock();
            var network = new SimLinkNetwork(clock, 27, SimLinkProfile.A);
            using var rig = new OnlineRig(new OnlineServer(network.Bind("server"), settings, clock.NowMicroseconds), clock);
            int visit = 0;
            OnlineClient Join(string name, int team, string? hostKey) => rig.Add(new OnlineClient(
                JoinTarget.Custom("Hosted demo", () => network.Bind(name + "-" + visit++), "server"),
                OnlineRig.ClientSettings(name, team) with
                {
                    HostKey = hostKey, RecordDemos = true, FetchesDemosOnline = true, DemoFolder = Path.Combine(folder, name),
                }, rig.Now));
            var host = Join("Host", 0, "k");
            var guest = Join("Guest", 1, null);
            var stranger = Join("NoAccount", 1, null);
            string State() => rig.Server.Status() + " | " + host.DemoRecordingStatus + " | " + guest.DemoRecordingStatus + " | " + stranger.DemoRecordingStatus;
            Assert.True(rig.RunUntil(() => new[] { host, guest, stranger }.All(c => c.State == OnlineClientState.Lobby &&
                c.DemoRecordingStatus.Contains("next match", StringComparison.Ordinal)), 15), State());
            // Without an account the server adds a tag to the name.
            bool Is(string player, string name) => player.StartsWith(name, StringComparison.Ordinal);
            rig.Server.Players.Single(player => Is(player.Name, "Guest")).AccountId = 7;
            guest.SetReady(true);
            stranger.SetReady(true);
            Assert.True(rig.RunUntil(() => host.Lobby.Players.Count(player => player.Ready && (Is(player.Name, "Guest") || Is(player.Name, "NoAccount"))) == 2, 5), State());
            host.Launch();

            Assert.True(rig.RunUntil(() => uploaded is not null, 140), State());
            // The host has his copy at once. Who has no account to fetch it with gets it from the server.
            Assert.True(rig.RunUntil(() => host.LastDemoPath is not null && stranger.LastDemoPath is not null, 60), State());
            Assert.StartsWith("Your match demo is going online", guest.DemoRecordingStatus, StringComparison.Ordinal);
            Assert.False(guest.PendingDemoSave);
            Assert.Null(guest.LastDemoPath);
            Assert.True(File.Exists(uploaded), "The file went before the upload was done.");

            upload.SetResult(works);
            if (works)
            {
                Assert.True(rig.RunUntil(() => guest.DemoRecordingStatus.Contains("Download it from Match history", StringComparison.Ordinal), 5), State());
                rig.RunUntil(() => false, 2);
                Assert.Null(guest.LastDemoPath);
            }
            else
            {
                Assert.True(rig.RunUntil(() => guest.LastDemoPath is not null, 60), State());
                Assert.Equal(File.ReadAllBytes(host.LastDemoPath!), File.ReadAllBytes(guest.LastDemoPath!));
                rig.RunUntil(() => false, 1);
            }

            Assert.False(File.Exists(uploaded), "The temporary recording was left behind.");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task ARoundsPlayersFindItsDemoByTheRoundAlone()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        try
        {
            using var store = AccountStore.Open(path);
            MasterOptions options = MasterTests.LocalOptions();
            options.Introducer = options.Relay = options.Probe = false;
            options.Database = path;
            options.TicketKeyFile = path + ".pem";
            options.Discord.ClientId = "fixture-client";
            options.Discord.ClientSecret = "fixture-secret";
            options.Demos.Bucket = "fixture-bucket";
            options.Demos.AccessKey = "fixture";
            options.Demos.SecretKey = "fixture";
            await using var master = await MasterHost.StartAsync(options, cancellationToken: ct);
            MasterClient As(string name) => new(master.HttpAddress) { SessionToken = store.CreateSession(store.GetOrCreate(name).Id) };
            using MasterClient host = As("host"), guest = As("guest"), nobody = new(master.HttpAddress);
            Guid id = Guid.NewGuid();
            string round = id.ToString("N");
            var request = new DemoUploadRequest { RoundId = id.ToString("D"), Size = 1234, Sha256 = new string('A', 64), DurationSeconds = 90, NetVersion = "1f" };

            Assert.Equal(401, (await Assert.ThrowsAsync<MasterException>(() => nobody.RequestRoundDemoUploadAsync(request, ct))).StatusCode);
            Assert.Equal(400, (await Assert.ThrowsAsync<MasterException>(() => host.RequestRoundDemoUploadAsync(request with { RoundId = "../x" }, ct))).StatusCode);
            Assert.Equal(413, (await Assert.ThrowsAsync<MasterException>(() => host.RequestRoundDemoUploadAsync(request with { Size = options.Demos.MaxBytes + 1 }, ct))).StatusCode);

            DemoUploadResponse link = await host.RequestRoundDemoUploadAsync(request, ct);
            Assert.Contains("/demos/", link.UploadUrl, StringComparison.Ordinal);
            Assert.Contains(round, link.UploadUrl, StringComparison.Ordinal);
            Assert.Null(await guest.RoundDemoAsync(round, ct)); // not there until the upload is done
            Assert.Equal(410, (await Assert.ThrowsAsync<MasterException>(() => guest.RoundDemoDoneAsync(round, ct))).StatusCode);
            await host.RequestRoundDemoUploadAsync(request, ct); // a second try replaces the first
            await host.RoundDemoDoneAsync(round, ct);

            DemoEntry demo = (await guest.RoundDemoAsync(round, ct))!;
            Assert.Equal((round, 0L, 1234L, new string('a', 64), "1f", 90), (demo.RoundId, demo.MatchId, demo.Size, demo.Sha256, demo.NetVersion, demo.DurationSeconds));
            Assert.True(demo.Expires > DateTimeOffset.UtcNow.AddDays(6));
            DemoDownloadResponse download = await guest.RoundDemoDownloadAsync(round, ct);
            Assert.Contains(round, download.Url, StringComparison.Ordinal);
            Assert.Equal(409, (await Assert.ThrowsAsync<MasterException>(() => guest.RequestRoundDemoUploadAsync(request, ct))).StatusCode);
            Assert.Null(await guest.RoundDemoAsync(Guid.NewGuid().ToString("N"), ct));
            Assert.Equal(401, (await Assert.ThrowsAsync<MasterException>(() => nobody.RoundDemoAsync(round, ct))).StatusCode);
            Assert.Empty((await guest.DemosAsync(cancellationToken: ct)).Demos); // in nobody's list
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (string suffix in new[] { "", "-wal", "-shm", ".pem" }) File.Delete(path + suffix);
        }
    }

    [Fact]
    public async Task ThePacedUploadSendsTheWholeFileWithItsLength()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string path = Path.GetTempFileName();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var bucket = new HttpListener();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        bucket.Prefixes.Add($"http://127.0.0.1:{port}/");
        bucket.Start();
        try
        {
            byte[] file = [.. Enumerable.Range(0, 100_000).Select(i => (byte)(i * 7))];
            await File.WriteAllBytesAsync(path, file, ct);
            Task put = DemoUploads.PutAsync(new DemoUploadResponse { UploadUrl = $"http://127.0.0.1:{port}/demo?sig=1" }, path, file.Length, 1_000_000, ct);
            HttpListenerContext request = await bucket.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10), ct);
            using var received = new MemoryStream();
            await request.Request.InputStream.CopyToAsync(received, ct);
            Assert.Equal(("PUT", (long)file.Length, "application/octet-stream"), (request.Request.HttpMethod, request.Request.ContentLength64, request.Request.ContentType));
            Assert.Equal(file, received.ToArray());
            request.Response.Close();
            await put;
        }
        finally { File.Delete(path); }
    }
}
