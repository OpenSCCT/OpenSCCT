using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Game.Equipment;
using OpenScct.Server.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Bot profiles page's draft (docs/MENUS.md): the player's library with one profile being edited. A profile is
/// made for any session, so its kit is chosen with everything allowed. Godot-free: <see cref="BotLibraryPanel"/> draws it.
/// </summary>
public sealed class BotLibraryModel : BotEditModel
{
    private static readonly LobbySetup s_everything = new() { Rifles = true, Sidearms = true };

    private string? _selected;

    public BotLibraryModel(BotProfileLibrary library, byte side = 0)
    {
        ArgumentNullException.ThrowIfNull(library);
        Original = Library = library;
        _selected = (library.Of(side).FirstOrDefault() ?? library.Profiles.FirstOrDefault())?.Title;
    }

    public BotProfileLibrary Original { get; private set; }

    public BotProfileLibrary Library { get; private set; }

    public bool IsChanged => !Library.Equals(Original);

    /// <summary>The profile being edited, or null when there is none.</summary>
    public SavedBotProfile? Selected => Library.Find(_selected);

    public override LobbySetup Rules => s_everything;

    public override BotProfile Bot => Selected?.Bot ?? new BotProfile(0, 1);

    public override string OffMark => "not available";

    public override string NameHint => "Usual name";

    public override string KitRule => "Each session's rules decide what is allowed. What is off is replaced when the bot spawns.";

    public override object? EditKey => _selected;

    /// <summary>The added guns depend on the host, and the profile should say so before a session does.</summary>
    public override IReadOnlyList<string> Replaced(BotProfile bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        if (!MercPrimarySelection.RequiresRifleOption(bot.Weapon)) return [];
        GearMenuModel original = GearMenuModel.ForLobby(1, s_everything with { Rifles = false }, new LoadoutSettings { MercWeapon = bot.Weapon }, unrestricted: true)!;
        return [$"{GearMenuModel.NameOf(bot.Weapon)} is an added gun. Where the host leaves those out, the bot carries the {GearMenuModel.NameOf(original.ChosenWeapon)} instead."];
    }

    public void MarkSaved() => Original = Library;

    public void Select(string title)
    {
        if (Library.Find(title) is { } profile && profile.Title != _selected)
        {
            _selected = profile.Title;
            Notify();
        }
    }

    public override void Set(BotProfile bot)
    {
        if (Selected is { } profile) Put(new SavedBotProfile(profile.Title, bot));
    }

    /// <summary>Renames the selected profile. Returns why it keeps its name, or null.</summary>
    public string? Rename(string text)
    {
        if (Selected is not { } profile) return null;
        string title = SavedBotProfile.CleanTitle(text);
        if (title.Length == 0) return "A profile needs a name.";
        if (Library.Find(title) is { } holder && holder != profile) return "Another profile has this name.";
        if (title != profile.Title) Put(new SavedBotProfile(title, profile.Bot));
        return null;
    }

    /// <summary>Moves the profile to the other side. Its kit and cosmetics belong to the side it leaves.</summary>
    public void SetSide(byte team)
    {
        BotProfile bot = Bot;
        if (team != bot.Team) Set(new BotProfile(team, 1) { Name = bot.Name, Skill = bot.Skill, Style = bot.Style });
    }

    public void New(byte team) => Add(new SavedBotProfile(null, new BotProfile(team, 1)));

    public void Duplicate()
    {
        if (Selected is { } profile) Add(profile);
    }

    /// <summary>Removes the selected profile; the one after it on its side is selected, else the one before.</summary>
    public void Remove()
    {
        if (Selected is not { } profile) return;
        List<SavedBotProfile> all = [.. Library.Profiles];
        int at = all.IndexOf(profile);
        Library = Library.Remove(profile.Title);
        SavedBotProfile? next = at + 1 < all.Count && all[at + 1].Bot.Team == profile.Bot.Team || at == 0 ? all.ElementAtOrDefault(at + 1) : all[at - 1];
        _selected = next?.Title;
        Notify();
    }

    public BotLibraryImport Import(IEnumerable<SavedBotProfile> profiles)
    {
        BotLibraryImport result = Library.Import(profiles);
        Library = result.Library;
        if (result.Added.Count > 0) _selected = result.Added[0];
        Notify();
        return result;
    }

    public void Randomize(Random random) => Set(RandomBot(Bot, Library.Profiles.Select(p => p.Bot.Name), random));

    /// <summary>One line about an import, for the page.</summary>
    public static string Tell(BotLibraryImport import)
    {
        ArgumentNullException.ThrowIfNull(import);
        static string Count(int n) => n == 1 ? "1 profile" : n + " profiles";
        var parts = new List<string> { import.Added.Count == 0 ? "Nothing was added." : Count(import.Added.Count) + " added." };
        if (import.Renamed > 0) parts.Add(Count(import.Renamed) + (import.Renamed == 1 ? " got a number because its name was taken." : " got a number because their names were taken."));
        if (import.Known > 0) parts.Add("You already have " + Count(import.Known) + " of these.");
        if (import.NoRoom > 0) parts.Add($"There was no room for {Count(import.NoRoom)}. The most is {BotProfileLibrary.MaxProfiles}.");
        return string.Join(" ", parts);
    }

    private void Add(SavedBotProfile profile)
    {
        if (Library.IsFull) return;
        Library = Library.Add(profile, out string title);
        _selected = title;
        Notify();
    }

    private void Put(SavedBotProfile profile)
    {
        Library = Library.Replace(_selected!, profile);
        _selected = profile.Title;
        Notify();
    }
}
