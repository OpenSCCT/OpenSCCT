using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Update;

/// <summary>What the main button of the game does next.</summary>
public enum GameStep
{
    Install,

    /// <summary>The installed game is too old to play and nothing newer is known: look for updates.</summary>
    Check,

    Update,

    /// <summary>
    /// An update is installed and the game still runs. The button is off: another start would be a second copy of the old
    /// version, and there is nothing left to download.
    /// </summary>
    WaitForGame,

    /// <summary>The game is installed, its maps and assets are not.</summary>
    GetFiles,

    Play,
}

public static class GameSteps
{
    /// <param name="installed">The current version, or null.</param>
    /// <param name="pending">An installed version that waits for the game to close, or null.</param>
    /// <param name="supported">Whether this launcher can start the current version.</param>
    /// <param name="updateAvailable">Whether a newer version can be downloaded.</param>
    /// <param name="filesReady">Whether the game files are there.</param>
    public static GameStep Next(SemVersion? installed, SemVersion? pending, bool supported, bool updateAvailable, bool filesReady) =>
        pending is not null ? GameStep.WaitForGame
        : installed is null ? GameStep.Install
        : updateAvailable ? GameStep.Update
        : !supported ? GameStep.Check
        : !filesReady ? GameStep.GetFiles
        : GameStep.Play;
}
