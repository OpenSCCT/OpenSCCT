using System;
using System.Globalization;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// Words for a place that a player understands: the map's own name for it, else the nearest objective.
public sealed partial class AiWorld
{
    /// <summary>"at" an objective, "near" one, and a floor over or under it (uu).</summary>
    private const float PlaceAt = 300f, PlaceNear = 1500f, PlaceFloor = 250f;

    /// <summary>
    /// Where <paramref name="at"/> is, with its preposition ("near Vault chamber"), or null when the map has nothing to
    /// name it by. <paramref name="seen"/> is the pawn seen there: the zone or volume he stands in names the place.
    /// </summary>
    public string? PlaceName(FVector at, Pawn? seen = null)
    {
        if (seen is not null && ZoneName(seen) is { } zone) return "in " + zone;
        GatherTriggers();
        SObjectiveTrigger? best = null;
        float bestDistance = float.MaxValue;
        bool bestNamed = false;
        foreach (SObjectiveTrigger t in _triggers)
        {
            if (t.bDeleteMe || t is SFlagDropZone) continue;
            float d = (t.Location - at).Size();
            bool named = Named(t.TriggerName);
            // An unnamed one ("the disk", "a terminal") only serves close by.
            if (!named && d > PlaceNear || d >= bestDistance && (bestNamed || !named)) continue;
            if (!named && bestNamed && bestDistance < PlaceNear) continue;
            best = t;
            bestDistance = d;
            bestNamed = named;
        }

        if (best is null) return null;
        string what = bestNamed ? best.TriggerName.Trim() : best switch
        {
            SComputerObjectiveTrigger => "a terminal",
            SBombTargetObjectiveTrigger => "a bomb site",
            SDisk or SFlag => "the disk",
            _ => "an objective",
        };
        if (bestDistance > PlaceNear)
            return "about " + (MathF.Round(bestDistance / 1000f) * 10f).ToString("F0", CultureInfo.InvariantCulture) + " m from " + what;
        float up = at.Z - best.Location.Z;
        return (up > PlaceFloor ? "above " : up < -PlaceFloor ? "below " : bestDistance < PlaceAt ? "at " : "near ") + what;
    }

    private static string? ZoneName(Pawn pawn)
    {
        Volume? best = null;
        foreach (Actor a in pawn.Touching)
            if (a is Volume v && Named(v.LocationName) && (best is null || v.LocationPriority > best.LocationPriority)) best = v;
        string? name = best?.LocationName ?? pawn.Region.Zone?.LocationName;
        return Named(name) ? name!.Trim() : null;
    }

    /// <summary>
    /// A name meant for players. Left out: the classes' defaults, and the working names of the maps' makers, which are
    /// written as one word with capitals, digits or underscores inside ("Lobby2ndGauche").
    /// </summary>
    internal static bool Named(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string text = name.Trim();
        if (text.Equals("unspecified", StringComparison.OrdinalIgnoreCase) || text.Equals("Unnamed trigger", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("Disk", StringComparison.OrdinalIgnoreCase) || text.Length > 40) return false;
        if (text.Contains(' ')) return true;
        for (int i = 1; i < text.Length; i++)
            if (text[i] == '_' || char.IsDigit(text[i]) || char.IsUpper(text[i]) && char.IsLower(text[i - 1])) return false;
        return true;
    }
}
