namespace OpenScct.Game.AI;

public sealed partial class MercAi
{
    protected override int Achieved(int goal) => goal switch
    {
        GFinish => Terminates + GunFinishes,
        GFrag => FragsThrown,
        GErrand => ErrandsDoneInAll,
        GCutOff => CutOffs,
        GFeint => Feints,
        _ => 0,
    };
}
