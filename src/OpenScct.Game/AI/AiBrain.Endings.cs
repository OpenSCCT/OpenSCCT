namespace OpenScct.Game.AI;

public abstract partial class AiBrain
{
    private int _achievedBefore;
    private string? _failure;

    /// <summary>How the goals of this brain ended (diagnostics).</summary>
    public AiGoalLog Endings { get; } = new();

    /// <summary>A count that grows each time <paramref name="goal"/> does what it is for.</summary>
    protected virtual int Achieved(int goal) => 0;

    private protected int ErrandsDoneInAll
    {
        get
        {
            int all = 0;
            foreach (int n in ErrandsDone) all += n;
            return all;
        }
    }

    /// <summary>How far the goal has come, for the log.</summary>
    protected virtual string StageOf(int goal) => string.Empty;

    /// <summary>What made the brain turn from its goal to <paramref name="to"/>.</summary>
    protected virtual string WhyLeft(int to, float now) => GoalText(to);

    /// <summary>The goal under way could not go on because of <paramref name="why"/>.</summary>
    protected void NoteFailure(string why) => _failure = why;

    private void BeginGoalLog(int goal)
    {
        _achievedBefore = goal < 0 ? 0 : Achieved(goal);
        _failure = null;
    }

    /// <summary>Counts how the goal under way ended. Called before anything of it is reset.</summary>
    private AiGoalEnding? EndGoalLog(int to, float now)
    {
        if (Goal < 0) return null;
        bool died = to < 0 && Bot.Pawn is not { Health: > 0, bDeleteMe: false };
        AiGoalEnd end = died ? AiGoalEnd.Died : Achieved(Goal) > _achievedBefore ? AiGoalEnd.Done : _failure is not null ? AiGoalEnd.Failed : AiGoalEnd.Left;
        string reason = end switch
        {
            AiGoalEnd.Failed => _failure!,
            AiGoalEnd.Left => to < 0 ? "team play" : WhyLeft(to, now),
            _ => string.Empty,
        };
        var ending = new AiGoalEnding(Goal, end, StageOf(Goal), reason);
        Endings.Add(ending, now - GoalSince);
        return ending;
    }
}
