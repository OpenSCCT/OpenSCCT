using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Update;

/// <summary>What the launcher's own update button does.</summary>
public enum LauncherStep
{
    /// <summary>Nothing newer is known.</summary>
    None,

    /// <summary>A newer launcher can be downloaded and staged.</summary>
    Download,

    /// <summary>A newer launcher is out, and this one cannot replace itself: its folder is read only.</summary>
    DownloadByHand,

    /// <summary>A newer launcher is staged; a restart finishes the update.</summary>
    Restart,
}

/// <summary>
/// The launcher's own update, for both launchers. A staged launcher does not stand in the way of a newer one: without that,
/// a player who leaves one unused has to restart twice.
/// </summary>
public static class LauncherUpdate
{
    public static LauncherStep Next(UpdateCheck? check, LauncherSwap? swap)
    {
        SemVersion? offered = check is { LauncherUpdateAvailable: true } ? check.LatestLauncher : null;
        bool staged = swap is { HasStaged: true };
        return staged && (offered is null || swap!.StagedVersion() >= offered) ? LauncherStep.Restart
            : offered is null ? LauncherStep.None
            : swap?.CanWriteFolder() == true ? LauncherStep.Download
            : staged ? LauncherStep.Restart
            : LauncherStep.DownloadByHand;
    }
}
