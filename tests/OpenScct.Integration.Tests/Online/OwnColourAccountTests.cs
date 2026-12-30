using System.Linq;
using OpenScct.Master;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

public sealed class OwnColourAccountTests
{
    [Fact]
    public void TheMasterOpensAnyColourAtLevel55OfTheLastPrestige()
    {
        using var store = AccountStore.Open(":memory:");
        long id = store.GetOrCreate("own-colour").Id;
        AppearanceUpdateResult Wear() => store.UpdateAppearance(id, new AppearanceUpdateRequest
        {
            ExpectedRevision = store.Appearance(id).Revision, Spy = ["spy.body.own#33FF20", "spy.laser.own#FF00C8"], Merc = ["merc.light.own#00FFAA"],
        });
        store.SetRank(id, ProgressionK.MaxPrestige, ProgressionK.MaxLevel - 1);
        Assert.False(Wear().Success);
        store.SetRank(id, ProgressionK.MaxPrestige - 1, ProgressionK.MaxLevel);
        Assert.False(Wear().Success);
        store.SetRank(id, ProgressionK.MaxPrestige, ProgressionK.MaxLevel);
        Assert.True(Wear().Success);
        Assert.Equal(["spy.body.own#33FF20", "spy.laser.own#FF00C8"], store.Appearance(id).Spy);

        // The ticket's bits let a server take the colours.
        var unlocks = new CosmeticUnlocks(store.LiveAppearance(id).Unlocks);
        CosmeticLook look = CosmeticLook.FromIds(CosmeticSide.Merc, store.Appearance(id).Merc);
        Assert.Equal(look, look.Validate(CosmeticSide.Merc, unlocks));
        Assert.Equal(0x00FFAAu, look[CosmeticSlot.Light]!.Rgb);

        // An admin can give one alone.
        long given = store.GetOrCreate("own-colour-given").Id;
        store.SetGrants(given, ["spy.light.own"], unlock: true);
        Assert.Contains("spy.light.own", store.Unlocked(given));
        Assert.DoesNotContain("spy.body.own", store.Unlocked(given));
    }
}
