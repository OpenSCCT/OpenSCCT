using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Game.AI;
using OpenScct.Net.Cosmetics;

namespace OpenScct.Server.Online;

/// <summary>What adding imported profiles did: the titles added, how many had to be renamed, were there already or did not fit.</summary>
public sealed record BotLibraryImport(BotProfileLibrary Library, IReadOnlyList<string> Added, int Renamed, int Known, int NoRoom);

/// <summary>
/// The player's saved bot profiles, spies first, each side in the order they were made. No two share a title, whatever
/// its case. Immutable, like <see cref="BotLineup"/>.
/// </summary>
public sealed class BotProfileLibrary : IEquatable<BotProfileLibrary>
{
    public const int MaxProfiles = 200;

    private readonly SavedBotProfile[] _profiles;

    private BotProfileLibrary(IEnumerable<SavedBotProfile> profiles) => _profiles = profiles.OrderBy(p => p.Bot.Team).ToArray();

    public static BotProfileLibrary Empty { get; } = new([]);

    /// <summary>What a player without a library starts from. They are ordinary profiles, free to change or delete.</summary>
    public static BotProfileLibrary Examples { get; } = From(
    [
        new("Shadow", new BotProfile(0, 1)
        {
            Style = AiStyle.Patient, Look = CosmeticLook.FromIds(CosmeticSide.Spy, ["spy.body.midnight", "spy.light.blue"]),
            GadgetText = "SBase.SGadSmokeGrenade+SBase.SGadStickyCam+SBase.SGadHeartBeatSensor+SBase.SGadChaffeGrenade",
        }),
        new("Runner", new BotProfile(0, 1)
        {
            Style = AiStyle.Aggressive, Look = CosmeticLook.FromIds(CosmeticSide.Spy, ["spy.body.crimson", "spy.light.red"]),
            GadgetText = "SBase.SGadFlashBang+SBase.SGadSmokeGrenade+SBase.SGadChaffeGrenade+SBase.SGadHeartBeatSensor",
        }),
        new("Trapper", new BotProfile(1, 1)
        {
            Style = AiStyle.Patient, Look = CosmeticLook.FromIds(CosmeticSide.Merc, ["merc.body.olive", "merc.light.green"]),
            GadgetText = "SBase.SGadMultiMinesLauncher+SBase.SGadMultiPresDetectorLauncher+SBase.SGadFragGrenade+SBase.SGadGasMask",
        }),
        new("Breacher", new BotProfile(1, 1)
        {
            Style = AiStyle.Aggressive, Weapon = OpenScct.Game.Equipment.MercPrimarySelection.Shotgun,
            Look = CosmeticLook.FromIds(CosmeticSide.Merc, ["merc.body.rust", "merc.light.red"]),
            GadgetText = "SBase.SGadFragGrenade+SBase.SGadGasMask+SBase.SGadMultiMinesLauncher+SBase.SGadMultiPresDetectorLauncher",
        }),
    ]);

    public IReadOnlyList<SavedBotProfile> Profiles => _profiles;

    public bool IsFull => _profiles.Length >= MaxProfiles;

    /// <summary>The profiles in order; one whose title is taken gets a number, and those past the limit are left out.</summary>
    public static BotProfileLibrary From(IEnumerable<SavedBotProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        BotProfileLibrary library = Empty;
        foreach (SavedBotProfile profile in profiles) library = library.Add(profile, out _);
        return library;
    }

    public SavedBotProfile? Find(string? title) => Array.Find(_profiles, p => Same(p.Title, title));

    public IEnumerable<SavedBotProfile> Of(byte team) => _profiles.Where(p => p.Bot.Team == team);

    /// <summary>The profile a bot was set from, as long as nothing in it was changed since.</summary>
    public SavedBotProfile? Matching(BotProfile bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        return bot.IsDefault ? null : Array.Find(_profiles, p => p.For(bot.Number) == bot);
    }

    /// <summary>Adds a profile under its title, or that title with a number when it is taken. Nothing changes when the library is full.</summary>
    public BotProfileLibrary Add(SavedBotProfile profile, out string title)
    {
        ArgumentNullException.ThrowIfNull(profile);
        title = FreeTitle(profile.Title);
        return IsFull ? this : new(_profiles.Append(new SavedBotProfile(title, profile.Bot)));
    }

    /// <summary>Puts <paramref name="profile"/> in the place of the one called <paramref name="title"/>. Nothing changes when its new title is another one's.</summary>
    public BotProfileLibrary Replace(string title, SavedBotProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Find(title) is not { } old || (Find(profile.Title) is { } holder && holder != old) ? this
            : new(_profiles.Select(p => p == old ? profile : p));
    }

    public BotProfileLibrary Remove(string title) => new(_profiles.Where(p => !Same(p.Title, title)));

    /// <summary>
    /// Adds shared profiles. One with the title and the settings of one already here is left out; one that only shares
    /// the title is added under a new title, so an import never changes a profile the player has.
    /// </summary>
    public BotLibraryImport Import(IEnumerable<SavedBotProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        BotProfileLibrary library = this;
        var added = new List<string>();
        int renamed = 0, known = 0, noRoom = 0;
        foreach (SavedBotProfile profile in profiles)
        {
            if (library.Find(profile.Title) is { } same && same.Bot == profile.Bot)
            {
                known++;
            }
            else if (library.IsFull)
            {
                noRoom++;
            }
            else
            {
                library = library.Add(profile, out string title);
                added.Add(title);
                if (title != profile.Title) renamed++;
            }
        }

        return new(library, added, renamed, known, noRoom);
    }

    private string FreeTitle(string title)
    {
        string free = title;
        for (int n = 2; Find(free) is not null; n++)
        {
            string suffix = " " + n.ToString(CultureInfo.InvariantCulture);
            free = title[..Math.Min(title.Length, SavedBotProfile.MaxTitleLength - suffix.Length)].TrimEnd() + suffix;
        }

        return free;
    }

    public bool Equals(BotProfileLibrary? other) => other is not null && _profiles.SequenceEqual(other._profiles);

    public override bool Equals(object? obj) => Equals(obj as BotProfileLibrary);

    public override int GetHashCode() => _profiles.Length;

    private static bool Same(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
