using System;
using System.Collections.Generic;

namespace OpenScct.Launcher.Update;

/// <summary>
/// When a launcher left open reads a release list again. Every read counts against the 60 requests an hour GitHub allows
/// one address without a token, an unchanged list (304) included. So each list is read at most every
/// <see cref="Interval"/>, by the timer and by a return to the window together, and only for the product on screen. The
/// launcher's own updates come from the game's list. A player who switched off the check at start gets none of these
/// either, and a product the launcher does not show is left out the same way: nothing is read unless the caller asks for it.
/// Ask as often as you like: a tick or a window that comes to the front only reads a list that is due.
/// </summary>
public sealed class PollSchedule(TimeProvider? time = null)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, long> _read = new(StringComparer.Ordinal);
    private readonly long _start = (time ?? TimeProvider.System).GetTimestamp();

    /// <summary>Whether <paramref name="list"/> is due. Before its first read it is due one interval after the start, which has a check of its own.</summary>
    /// <param name="list">A name for the release list.</param>
    /// <param name="checksOn">Whether the list's product is shown and checks for updates at start.</param>
    public bool IsDue(string list, bool checksOn) =>
        checksOn && _time.GetElapsedTime(_read.TryGetValue(list, out long at) ? at : _start) >= Interval;

    /// <summary>Call for every read of <paramref name="list"/>, successful or not, by a poll or by the player.</summary>
    public void Read(string list) => _read[list] = _time.GetTimestamp();
}
