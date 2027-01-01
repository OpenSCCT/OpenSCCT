using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Launcher.Unreal;

namespace OpenScct.Launcher.Shell;

/// <summary>The one set of words for products, buttons and sizes.</summary>
internal static class Wording
{
    public const string Install = "Install", Update = "Update", Play = "Play", Open = "Open", Cancel = "Cancel", Resume = "Resume", Repair = "Repair",
        TryAgain = "Try again", PlayOld = "Play without updating", OpenOld = "Open without updating", Waiting = "Waiting for the game to close";

    /// <summary>A game from a folder this launcher did not make.</summary>
    public const string OtherCopy = "Another copy of OpenSCCT is running.";

    public const string Game = "OpenSCCT", Editor = "OpenSCCT Editor", Unreal = UnrealService.Product, RetailPc = "Chaos Theory PC", Ps2 = "Chaos Theory PS2";

    public static string Name(LauncherProduct product) => product switch
    {
        LauncherProduct.Editor => Editor,
        LauncherProduct.Unreal => Unreal,
        LauncherProduct.RetailPc => RetailPc,
        LauncherProduct.Ps2 => Ps2,
        _ => Game,
    };

    /// <summary>"42 MB", and "3.4 MB" where whole numbers say too little.</summary>
    public static string Size(long bytes) => bytes < 10 * ByteSize.Megabyte ? ByteSize.Mb(bytes) : ByteSize.WholeMb(bytes);

    /// <summary>"23 of 48 MB".</summary>
    public static string Of(long received, long total)
    {
        string format = total < 10 * ByteSize.Megabyte ? "0.0" : "0";
        return (received / ByteSize.Megabyte).ToString(format, CultureInfo.CurrentCulture) + " of " + Size(total);
    }

    /// <summary>"23 of 48 MB, 12 MB/s".</summary>
    public static string Progress(long received, long total, double rate) =>
        (total > 0 ? Of(received, total) : Size(received)) + (rate > 0 ? ", " + Size((long)rate) + "/s" : string.Empty);

    public static string Maps(int count) => count == 1 ? "1 map" : count + " maps";

    public static string Clock(TimeSpan time) => time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    public static string List(IReadOnlyList<string> names) => names.Count switch
    {
        0 => string.Empty,
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };
}
