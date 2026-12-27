using System;
using System.Linq;
using OpenScct.Game.AI;
using OpenScct.Server.Online;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>The Bot profiles page's rules.</summary>
public sealed class BotLibraryModelTests
{
    [Fact]
    public void Profiles_are_made_changed_renamed_and_deleted()
    {
        var model = new BotLibraryModel(BotProfileLibrary.Empty);
        Assert.Null(model.Selected);
        model.Set(new BotProfile(0, 1) { Name = "Nobody" });
        model.Remove();
        Assert.False(model.IsChanged);

        model.New(1);
        model.New(1);
        Assert.Equal(["Mercenary profile", "Mercenary profile 2"], model.Library.Profiles.Select(p => p.Title));
        Assert.Equal("Another profile has this name.", model.Rename("MERCENARY profile"));
        Assert.Equal("A profile needs a name.", model.Rename(" ?#= "));
        Assert.Null(model.Rename("Door guard"));
        model.ChooseWeapon("SBase.SWeaponDefense_Uzi");
        model.Set(model.Bot with { Name = "Slate", Style = AiStyle.Support });
        Assert.Equal("Door guard", model.Selected!.Title);
        Assert.Empty(model.Replaced(model.Bot));

        model.Duplicate();
        Assert.Equal("Door guard 2", model.Selected!.Title);
        Assert.Equal(model.Library.Find("Door guard")!.Bot, model.Bot);
        model.SetSide(0);
        Assert.Equal(new BotProfile(0, 1) { Name = "Slate", Style = AiStyle.Support }, model.Bot);
        Assert.Equal("Door guard 2", model.Library.Profiles[0].Title); // Spies first.

        model.Remove();
        Assert.Equal(2, model.Library.Profiles.Count);
        Assert.NotNull(model.Selected);
        model.Remove();
        model.Remove();
        Assert.Null(model.Selected);
        Assert.True(model.Bot.IsDefault);
        Assert.False(model.IsChanged);
    }

    [Fact]
    public void Deleting_stays_on_the_side()
    {
        var model = new BotLibraryModel(BotProfileLibrary.Examples, side: 1);
        Assert.Equal("Trapper", model.Selected!.Title);
        model.Remove();
        Assert.Equal("Breacher", model.Selected!.Title);
        model.Select("Runner");
        model.Remove();
        Assert.Equal("Shadow", model.Selected!.Title);
    }

    [Fact]
    public void An_import_is_told_in_plain_words()
    {
        var model = new BotLibraryModel(BotProfileLibrary.Examples);
        SavedBotProfile shadow = model.Library.Find("Shadow")!;
        BotLibraryImport import = model.Import([shadow, new("Runner", new BotProfile(0, 1) { Name = "Other" }), new("Fresh", new BotProfile(1, 1))]);
        Assert.Equal(["Runner 2", "Fresh"], import.Added);
        Assert.Equal("Runner 2", model.Selected!.Title);
        Assert.Equal("2 profiles added. 1 profile got a number because its name was taken. You already have 1 profile of these.", BotLibraryModel.Tell(import));
        Assert.Equal("Nothing was added. You already have 1 profile of these.", BotLibraryModel.Tell(model.Import([shadow])));
    }

    [Fact]
    public void A_random_profile_can_be_used_as_it_is()
    {
        var model = new BotLibraryModel(BotProfileLibrary.Examples, side: 1);
        for (int seed = 0; seed < 20; seed++)
        {
            model.Randomize(new Random(seed));
            Assert.Equal(model.Bot, model.Bot.Checked());
            Assert.Equal(4, model.Bot.Gadgets.Count);
            Assert.Equal("Trapper", model.Selected!.Title);
        }
    }
}
