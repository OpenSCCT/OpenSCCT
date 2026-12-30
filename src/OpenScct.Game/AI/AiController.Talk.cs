using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// A bot tells the people on its side what it sees and hears, in the team chat, as a player would (docs/AI.md, "Playing
// with people"). Only its own eyes and ears count: nothing it was told, and nothing another bot found. What it asks for is
// in AiController.Requests.cs. A side of bots alone keeps quiet, except for a bot whose comms an enemy person has tapped: it
// says what it would tell a person on its side. Nothing the bots decide hangs on that.
public sealed partial class AiController
{
    private float _talkLookAt = -100f;
    private float _talkNext = -100f;

    private void Talk(SBasePawn pawn, float now)
    {
        if (now - _talkLookAt < AiK.TalkLookSeconds && now >= _talkLookAt) return;
        _talkLookAt = now;
        SeeToRequests(pawn, now);
        int team = Team & 1;
        AiTeamBoard board = World.Teams[team];
        if (now < _talkNext || World.FreeForAll || Route is not null || !board.MayTalk(now) ||
            !board.Requests.Quiet(now, AiK.TalkTeamSeconds) || !World.HumanListens(team) && !Tapped(pawn)) return;

        AiContact? tell = null;
        foreach (AiContact c in Memory.Contacts)
        {
            bool seen = c.BodyVisible && c.Confirmed && c.VisibleSince >= 0f && now - c.VisibleSince >= ReactionTime;
            bool heard = !c.Visible && c.Source == AiContactSource.Heard && now - c.Time < 1f && c.Confidence >= AiK.TalkHeardConfidence &&
                now - c.LastConfirmedAt > AiK.TalkSameEnemySeconds;
            if (!seen && !heard || !board.IsNews(c.Pawn, now) || tell is { BodyVisible: true } && !seen) continue;
            if (tell is null || seen && !tell.BodyVisible || (c.Position - pawn.Location).SizeSquared() < (tell.Position - pawn.Location).SizeSquared())
                tell = c;
        }

        if (tell is null) return;
        bool eyes = tell.BodyVisible;
        if (World.PlaceName(tell.Position, eyes ? tell.Pawn : null) is not { } place) return;
        // What he heard he cannot name. A clone passes for a spy.
        string line = (eyes ? tell.Pawn is SPAWNDEFENSE ? "Merc " : "Spy " : "Noise ") + place + ".";
        _talkNext = now + AiK.TalkGapSeconds + AiK.TalkShyness * SvmMath.Max(0f, 1f - Teamwork);
        if (!board.Tell(tell.Pawn, place, now)) return;
        board.Requests.NoteLine(now);
        World.Say(this, line);
    }

    /// <summary>An enemy person reads his words, and a mate is there to say them to.</summary>
    private bool Tapped(SBasePawn pawn) => World.IsTapped(this) && MateLives(pawn);
}
