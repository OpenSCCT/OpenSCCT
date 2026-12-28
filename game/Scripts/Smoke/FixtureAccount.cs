using System;
using System.Linq;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>Made-up accounts for the tests of the Account page.</summary>
internal static class FixtureAccount
{
    // Fixture data is passed to the page directly; it never signs in, polls or changes saved account settings.
    public static AccountScreen Page(string state)
    {
        var progress = new ProgressInfo
        {
            Level = 42, BestLevel = 55, Prestige = 3,
            Xp = PlayerRank.XpToReach(42) + 375, TotalXp = 123456789,
            Titles = TitleCatalog.All.Where(title => title.Source != TitleSource.Prestige || title.Value <= 3)
                .Select(title => title.Id).ToArray(),
        };
        var account = new AccountInfo
        {
            Id = 1, Name = "WideNameWWWWWWWW", Admin = true,
            NameChangeAllowed = DateTimeOffset.UtcNow.AddDays(30),
            Stats = new AccountStats
            {
                Matches = 123456, SpyWins = 45678, MercWins = 34567, Losses = 43211,
                Kills = 123456789, Deaths = 98765432,
            },
            Progress = progress,
        };
        AccountScreen.PreviewState preview = state switch
        {
            "no-master" => new(AccountScreen.View.NoMaster),
            "signed-out" => new(AccountScreen.View.SignedOut,
                Status: "The master server could not be reached. Check your connection and try signing in again."),
            "waiting" => new(AccountScreen.View.Waiting, Link: new LinkStartResponse
            {
                Code = "K7PX-29QD", Url = "https://accounts.example.invalid/sign-in/confirm?code=K7PX-29QD&source=OpenSCCT",
                ExpiresSeconds = 600,
            }),
            "pick-name" => new(AccountScreen.View.PickName, account with { Name = null, Admin = false }),
            "change-name" => new(AccountScreen.View.PickName, account with { NameChangeAllowed = null }, ChangingName: true),
            "loading" => new(AccountScreen.View.SignedIn),
            "legacy" => new(AccountScreen.View.SignedIn, account with { Progress = null, NameChangeAllowed = null }),
            "prestige" or "prestige-confirm" or "actions" => new(AccountScreen.View.SignedIn, account with
            {
                NameChangeAllowed = state == "actions" ? null : account.NameChangeAllowed,
                Progress = progress with { Level = ProgressionK.MaxLevel, Xp = PlayerRank.XpToReach(ProgressionK.MaxLevel) },
            }, PrestigeArmed: state == "prestige-confirm"),
            "master" => new(AccountScreen.View.SignedIn, account with
            {
                Progress = progress with
                {
                    Level = ProgressionK.MaxLevel, Prestige = ProgressionK.MaxPrestige,
                    Xp = PlayerRank.XpToReach(ProgressionK.MaxLevel), Titles = TitleCatalog.All.Select(title => title.Id).ToArray(),
                },
            }),
            "new" => new(AccountScreen.View.SignedIn, new AccountInfo
            {
                Id = 2, Name = "New_player", Progress = new ProgressInfo(),
            }),
            _ => new(AccountScreen.View.SignedIn, account),
        };
        return new AccountScreen { Preview = preview };
    }
}
