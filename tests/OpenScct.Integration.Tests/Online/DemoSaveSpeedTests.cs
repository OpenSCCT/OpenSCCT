using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OpenScct.Bots;
using OpenScct.Game.AI;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>How long a finished match's demo takes to reach the players: at once for the host, by the link for a guest.</summary>
public sealed class DemoSaveSpeedTests
{
    [Fact]
    public void HostSavesAtOnceAndAGuestIsNotHeldToTheOldWindow()
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder(MapCatalog.TestBox) is null, "TestBox fixture is unavailable.");
        string folder = Path.Combine(Path.GetTempPath(), "openscct-demo-speed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var settings = OnlineRig.Settings(MapCatalog.TestBox, timeLimit: 1) with
            {
                Dedicated = false, HostKey = "k", Bots = OnlineServerBots.Factory(new AiNavCache(string.Empty)),
                Profile = NetProfile.Enhanced,
            };
            settings = settings with { Setup = settings.Setup with { Bots = BotFill.Fill, BotSkill = AiSkill.Easy } };
            var clock = new VirtualClock();
            var network = new SimLinkNetwork(clock, 27, SimLinkProfile.A);
            using var rig = new OnlineRig(new OnlineServer(network.Bind("server"), settings, clock.NowMicroseconds), clock);
            int visit = 0;
            OnlineClient Join(string name, int team, string? hostKey) => rig.Add(new OnlineClient(
                JoinTarget.Custom("Demo speed", () =>
                {
                    string address = name + "-" + visit++;
                    if (hostKey is null)
                    {
                        var link = new SimLinkProfile("guest", 100, 0, 0f);
                        network.SetLinkProfile("server", address, link);
                        network.SetLinkProfile(address, "server", link);
                    }

                    return network.Bind(address);
                }, "server"),
                OnlineRig.ClientSettings(name, team) with
                {
                    HostKey = hostKey, RecordDemos = true, DemoFolder = Path.Combine(folder, name),
                }, rig.Now));
            var host = Join("Host", 0, "k");
            var guest = Join("Guest", 1, null);
            string State() => rig.Server.Status() + " | " + host.DemoRecordingStatus + " | " + guest.DemoRecordingStatus;
            Assert.True(rig.RunUntil(() => guest.State == OnlineClientState.Lobby && guest.Lobby.Players.Count == 4 &&
                guest.DemoRecordingStatus.Contains("next match", StringComparison.Ordinal), 15), State());
            guest.SetReady(true);
            Assert.True(rig.RunUntil(() => host.Lobby.Players.Any(player => player.Name == "Guest" && player.Ready), 5), State());

            long recorded = 0;
            rig.Server.DemoRecorded += (_, _) => recorded = rig.Now;
            host.Launch();
            Assert.True(rig.RunUntil(() => recorded > 0, 140), State());
            Assert.True(rig.RunUntil(() => host.LastDemoPath is not null, 0.5), State());

            Assert.True(rig.RunUntil(() => guest.DemoRecordingStatus.StartsWith("Saving", StringComparison.Ordinal), 5), State());
            long started = rig.Now;
            Assert.True(rig.RunUntil(() => guest.LastDemoPath is not null, 60), State());
            double rate = new FileInfo(guest.LastDemoPath!).Length / ((rig.Now - started) / 1_000_000.0);
            Assert.True(rate > 60_000, $"The guest's demo came at {rate:0} bytes a second.");

            byte[] own = File.ReadAllBytes(host.LastDemoPath!);
            Assert.Equal(own, File.ReadAllBytes(guest.LastDemoPath!));
            Assert.Empty(Directory.GetFiles(folder, "*.partial", SearchOption.AllDirectories));

            // Only the host's own server may name a file on this computer. From any other one the path means nothing.
            string saved = guest.LastDemoPath!;
            var slot = rig.Server.Host.Players.Single(player => player.Name == "Guest");
            slot.Connection.ControlChannel!.Send(ControlMessage.TextLine(SessionProtocol.Line("demooffer",
                Guid.NewGuid().ToString("N"), own.Length, Convert.ToHexString(SHA256.HashData(own)), false, host.LastDemoPath!)));
            rig.RunUntil(() => false, 1);
            Assert.Equal(saved, guest.LastDemoPath);
            Assert.Single(Directory.GetFiles(Path.Combine(folder, "Guest"), "*" + DemoFile.Extension));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
