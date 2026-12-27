using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;

namespace OpenScctGame.UI;

/// <summary>The same read-only round details opened from results, lobby and the match library.</summary>
public partial class RoundScoreboardDialog : Window
{
    public static Node Open(Node owner, RoundScoreboard scoreboard, int localParticipantId = -1,
        Action? watch = null, string replayStatus = "No replay available", IReadOnlyList<MatchTimelineEvent>? timeline = null,
        OpenScct.Server.MapCatalog? maps = null)
    {
        return LightRoundPage.Open(owner, scoreboard, localParticipantId, watch, replayStatus, timeline, maps);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        { SetInputAsHandled(); QueueFree(); }
    }
}
