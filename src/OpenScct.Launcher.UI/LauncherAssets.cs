using System;
using System.IO;

namespace OpenScct.Launcher.UI;

/// <summary>What a host adds to the pictures that come with the window.</summary>
public sealed class LauncherAssets
{
    /// <summary>
    /// A picture of a map that the launcher has none of, such as the menu picture of an installed map. Called away from
    /// the UI thread. Null when there is none.
    /// </summary>
    public Func<string, Stream?>? MapPicture { get; init; }
}
