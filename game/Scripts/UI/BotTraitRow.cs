using System.Collections.Generic;
using System.Linq;
using OpenScct.Game.AI;

namespace OpenScctGame.UI;

/// <summary>A trait of a bot as its slider shows it (docs/MENUS.md, "Traits").</summary>
/// <param name="Group">The heading it stands under.</param>
/// <param name="Spy">What it does for a spy, from the left end to the right. Empty where it does nothing.</param>
/// <param name="Merc">The same for a mercenary.</param>
public sealed record BotTraitRow(AiTrait Trait, string Name, string Group, string Spy, string Merc)
{
    private const string Skill = "Skill", Personality = "Personality", Play = "Play style";

    /// <summary>All of them, in the order of the page.</summary>
    public static IReadOnlyList<BotTraitRow> All { get; } =
    [
        new(AiTrait.Aim, "Aim", Skill, "How true its throws and shots are.", "How true its shots are and how well it leads a running spy."),
        new(AiTrait.Reaction, "Reaction", Skill, "How fast it reacts, turns and thinks again.", "How fast it reacts, turns and thinks again."),
        new(AiTrait.Awareness, "Awareness", Skill, "How far it sees and hears. How long it remembers.", "How far it sees and hears. How long it remembers."),
        new(AiTrait.Aggression, "Aggression", Personality, "How readily it takes on a mercenary.", "How hard it presses a fight and goes after a spy."),
        new(AiTrait.Patience, "Patience", Personality, "How long it hides and keeps away before it tries again.", "How long it stays at a post and searches for a lost spy."),
        new(AiTrait.Caution, "Caution", Personality, "How much danger makes it wait or turn back.", "How much distance it keeps from a spy. A careful one does not charge."),
        new(AiTrait.Composure, "Nerve under fire", Personality, "How long it keeps at its work when it is hit.", "How steady its aim stays when it is hit."),
        new(AiTrait.Teamwork, "Teamwork", Personality, "How much it plans with its teammates.", "How much it shares the work with its teammates and answers their calls."),
        new(AiTrait.Curiosity, "Curiosity", Personality, "How often it looks around and leaves its way for something.", "How often it looks into noises and leaves its way for something."),
        new(AiTrait.Objective, "Objective focus", Play, "How much the objectives come before everything else.", "How fast it answers an alarm and how close it stays to the objectives."),
        new(AiTrait.Hunting, "Hunting", Play, "How often it goes for the mercenaries.", "How far it chases a spy and how often it cuts one off."),
        new(AiTrait.Holding, "Roam or hold", Play, "", "Low walks from place to place. High stays at one post."),
        new(AiTrait.Stealth, "Stealth", Play, "How much it keeps to the dark and moves quietly.", ""),
        new(AiTrait.Gadgets, "Gadget use", Play, "How often it uses its gadgets.", "How often it uses its gadgets."),
        new(AiTrait.Vision, "Vision modes", Play, "How often it uses night and thermal vision. At 0 never.", "How often it uses motion and EMF vision. At 0 never."),
        new(AiTrait.CloseCombat, "Close combat", Play, "How often it tries to grab or strike.", "How often it strikes or charges."),
        new(AiTrait.Traps, "Mines", Play, "", "How many mines and trackers it places. At 0 none."),
        new(AiTrait.BlindFire, "Blind fire", Play, "", "How often it fires at a spy it no longer sees. At 0 never."),
    ];

    public static IEnumerable<BotTraitRow> Of(int team) => All.Where(r => AiTraits.Applies(r.Trait, team));

    public string Note(int team) => team == 0 ? Spy : Merc;
}
