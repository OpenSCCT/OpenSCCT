using System;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Update;

/// <summary>What a check found, for the line the player reads.</summary>
public enum CheckResult
{
    /// <summary>GitHub could not be asked; the last known releases are shown.</summary>
    Problem,

    /// <summary>Nothing has been published on this channel.</summary>
    NoRelease,

    /// <summary>The newest release has no download for this system.</summary>
    NoBuild,

    /// <summary>Nothing is installed and there is something to install.</summary>
    ReadyToInstall,

    UpdateAvailable,

    UpToDate,
}

/// <summary>
/// The one wording of a check's outcome, for every product and both launchers. Show it after a check the player asked for
/// and after one in the background alike, so that the line always follows the newest check.
/// </summary>
public sealed record CheckLine(CheckResult Result, string Text)
{
    /// <param name="feed">The release list the check read.</param>
    /// <param name="product">The product's name, as in "OpenSCCT".</param>
    /// <param name="installed">Whether the product is installed.</param>
    /// <param name="released">Whether the check found a release this system can install.</param>
    /// <param name="updateAvailable">Whether that release is newer than the installed one, or nothing is installed.</param>
    /// <param name="withoutBuild">A newer release that has no download for this system, or null.</param>
    public static CheckLine For(ReleaseFeed feed, string product, bool installed, bool released, bool updateAvailable, SemVersion? withoutBuild = null)
    {
        ArgumentNullException.ThrowIfNull(feed);
        return feed.Problem is { } problem ? new(CheckResult.Problem, problem)
            : released && updateAvailable ? installed ? new(CheckResult.UpdateAvailable, "An update is available.") : new(CheckResult.ReadyToInstall, "Ready to install.")
            : withoutBuild is not null ? new(CheckResult.NoBuild, $"{product} {withoutBuild} is out, but it has no download for this system yet.")
            : installed ? new(CheckResult.UpToDate, $"{product} is up to date.")
            : new(CheckResult.NoRelease, $"No {product} release is available yet. Try again later.");
    }

    /// <summary>
    /// Why an install has nothing to install. Offline or rate limited, that is GitHub's problem and not a missing release.
    /// </summary>
    public static string NothingToInstall(ReleaseFeed feed, string product, SemVersion? withoutBuild = null) =>
        For(feed, product, installed: false, released: false, updateAvailable: false, withoutBuild).Text;
}
