namespace OpenScct.Game.AI;

public sealed partial class SpyAi
{
    private int _objectivesUsed;
    private bool _objectiveInUse;

    protected override int Achieved(int goal) => goal switch
    {
        GHack => Hacked,
        GObjective => _objectivesUsed,
        GShock => ShockHits,
        GGrab => NeckBreaks,
        GDrop => DropAttacks,
        GErrand => ErrandsDoneInAll,
        GDivert => Plays.DiversionsDrawn,
        _ => 0,
    };

    protected override string StageOf(int goal) => goal switch
    {
        GHack => _hack switch
        {
            HackPhase.Walk => "on the way",
            HackPhase.Hacking => "hacking",
            _ => "at the terminal",
        },
        GObjective => _objectiveUseAt < 0f ? "on the way" : "at it",
        _ => string.Empty,
    };

    protected override string WhyLeft(int to, float now) =>
        now - Bot.HurtAt < 1.5f ? "hit" : to != GEvade ? GoalName(to) : _fromFrag ? "frag" : _exposure > 0.25f ? "seen" :
        HuntedAt(now) ? "hunted" : KeepsAway(now) ? "keeps away" : MercComing(now) ? "merc coming" : "rest";
}
