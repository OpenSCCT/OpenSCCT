using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Server.Online;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>A made-up dashboard for the menu checks: news, activity and an announcement.</summary>
internal static class FixtureDashboard
{
    /// <summary>Deterministic display data; the preview service accepts it only in isolated smoke runs.</summary>
    internal static MenuDashboardSnapshot PreviewSnapshot() => new()
    {
        Status = new(new MasterStatus
        {
            PlayersOnline = 17,
            Announcement = "Community night: meet in the hub before joining a match. " +
                "Players of every experience level are welcome, and the tutorial pages explain the spy and mercenary controls. " +
                "This deliberately long announcement also checks that the complete notice remains readable in a small window.",
        }),
        Games = new(new ServerListResponse
        {
            Servers = [new ServerEntry { Players = 4, MaxPlayers = 4 }, new ServerEntry { Players = 2, MaxPlayers = 4 }],
        }, Unavailable: true),
        Hubs = new(new ServerListResponse
        {
            Servers = [new ServerEntry { Players = 12, MaxPlayers = 50, Kind = ServerKind.Hub }],
        }),
        Changelog = new(new ChangelogResponse
        {
            Unavailable = true,
            Entries = Enumerable.Range(0, 6).Select(i => new ChangelogEntry
            {
                Tag = "v0.9." + (6 - i),
                Name = "A clearer main menu, community information, and improvements for returning players",
                Published = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero).AddDays(-i),
                Notes = "## Improvements\n\n" +
                    "- Read recent release notes and community notices without leaving the game.\n" +
                    "- See progress toward your next level and cosmetic unlock, with clearer account details.\n" +
                    "- Keep using the main menu when the server is temporarily unavailable.\n\n" +
                    "### Fixes\n\nLong release notes wrap inside the page at every supported window size. " +
                    "[Project](https://github.com/OpenSCCT/OpenSCCT) and `inline code` remain readable.",
                Url = "https://github.com/OpenSCCT/OpenSCCT/releases/tag/v0.9." + (6 - i),
            }).ToArray(),
        }),
        Account = new AccountInfo
        {
            Id = 1,
            Name = "Long Display Name For Layout",
            RecentResults = ["W", "L", "W", "L", "L", "L", "W", "W", "W"],
            Progress = new ProgressInfo { Level = 12, BestLevel = 12, Xp = PlayerRank.XpToReach(12) + 375 },
            Stats = new AccountStats { Matches = 23, SpyWins = 10, MercWins = 8, Kills = 42 },
            Achievements =
            [
                new AchievementInfo
                {
                    Id = "matches_25", Title = "Regular", Description = "Finish 25 matches.", Category = "General",
                    Current = 23, Target = 25, Rewards = ["spy.body.sand", "merc.body.sand"],
                },
            ],
        },
    };
}
