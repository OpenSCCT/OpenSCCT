using System;
using System.Collections.Generic;
using System.Linq;
using OpenScctGame.Options;

namespace OpenScctGame.Audio;

/// <summary>A sound's caption. <paramref name="Movement"/> marks another player's movement, never one's own.</summary>
public sealed record SoundCaption(string Text, bool Important, bool Movement = false);

/// <summary>
/// The words for the game's sounds (spec/additions/accessibility.md). A caption says what was heard and never who made
/// it. <see cref="SoundDirection"/> says where it came from.
/// </summary>
public static class SoundCaptions
{
    // The first match by the sound's name counts, so longer names stand before their beginnings.
    private static readonly (string Start, SoundCaption Caption)[] s_table = Build();

    /// <summary>Every caption's words, once each.</summary>
    public static IEnumerable<string> Words => s_table.Select(row => row.Caption.Text).Distinct();

    public static SoundCaption? Of(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        foreach ((string start, SoundCaption caption) in s_table)
            if (path.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return caption;
        return null;
    }

    private static (string, SoundCaption)[] Build()
    {
        var table = new List<(string, SoundCaption)>();
        string package = "";
        void Important(string text, params string[] names) => Add(new SoundCaption(text, true), names);
        void Other(string text, params string[] names) => Add(new SoundCaption(text, false), names);
        void Movement(string text, params string[] names) => Add(new SoundCaption(text, false, Movement: true), names);
        void Add(SoundCaption caption, string[] names)
        {
            foreach (string name in names) table.Add((package + name, caption));
        }

        package = "Interface.Objectifs.";
        Important("Alarm", "Alarme", "Jingl_alarm");
        Important("Objective taken", "Jingl_objectifTaken");
        Important("Objective dropped", "Jingl_AsomDrop");
        Important("Objective update", "Objectif_Jingle", "Jingl_objectif", "Jingl_Def", "Jingl_Attac");
        Important("Victory music", "Jingle_Victoire");
        Important("Defeat music", "Jingl_YouLose");
        Important("Camera destroyed", "Cam_Surveillance_EXPLO");
        package = "Interface.Menu.";
        Important("Message received", "bip_message");

        package = "Armes_impacts.Armes.";
        Important("Mine about to explode", "ProxMine_BIP_EXPLO", "LaserMine_BipExplo");
        Important("Mine explodes", "ProxMine_EXPLO", "RA_ProxMine_Explo", "LaserMine_Explo");
        Other("Mine armed", "ProxMine_ACTI", "RA_ProxMine_Active", "LaserMine_Active");
        Other("Mine switched off", "LaserMine_Desactive");
        Other("Mine placed", "Mine_FIX");
        Other("Mine picked up", "Mine_TAKE");
        Important("Poison mine released", "MinePoison");
        Important("Shotgun fire", "RA_ShotGun", "SE_ShotGun", "ShotGun");
        Important("Gunfire", "RA_GunDef", "Gun_Def", "SE_Uzi", "UZIShot");
        Important("Electric shock", "RA_electrocution", "StikyShok_electrocute");
        Important("Shocker fired", "StikyShok_SShot", "StikyShok_Flash");
        Other("Shocker hit", "StikyShok_Paf");
        Other("Weapon empty", "ClicVide", "Ra_ClicVide", "StikyShok_vide", "Mine_vide");
        Other("Reloading", "RA_Reload", "Reload_", "UZIReload");
        Other("Ammunition picked up", "Munitions_caisses");

        package = "Armes_impacts.Grenade.";
        Important("Flashbang ringing", "GR_FlashBang_siffle");
        Important("Flashbang explodes", "GR_FlashBang_explo");
        Important("Chaff grenade explodes", "GR_Shaff");
        Important("Smoke grenade hisses", "GRsmok");
        Important("Grenade explodes", "RA_GrenExpl", "GRenEXPL", "GREXPL");
        Important("Grenade pin pulled", "RA_GrenDegoup");
        Important("Grenade bounces", "SW_GrenRebonds", "RA_impGren", "ImpGren", "ImpactGren");
        Other("Grenade thrown", "GR_envoi");

        package = "Armes_impacts.Gadgets.";
        Important("Security camera beeps", "Cam_Surveillance");
        Important("Movement detected", "Vision_movt_detect");
        Important("Presence detector scans", "PresenceCapt_scan", "GR_captPress");
        Important("Enemy communications", "ecouteJUM");
        Important("Spy bullet hit", "SpyBullet_Touch", "SpyBullet_Indic");
        Important("Vision systems shut down", "Hud_shutDown");
        Other("Spy bullet fired", "SpyBullet_shot");
        Other("Hacking", "RA_Hack_try", "Hack_try");
        // The "damage" sound is the suit's flicker: it plays each time the suit goes on or off, not only after a hit.
        Other("Camo suit", "Cape_InOut", "RA_Cape_damage", "Cape_damage");
        Other("Vision mode switched", "VisionSWIT");
        Other("Vision mode hums", "VisionRUN");
        Other("Camera network", "camNet_");
        Other("Sticky camera", "StickCam_");
        Other("Backpack used", "RA_BackPack_use", "BackPack_use");
        Other("Gas mask", "SE_masqGaz", "MasqGaz");
        Other("Sensor ping", "echo_indic");
        Important("Flare burst", "Flare_eclairExplo");
        Other("Flare launched", "Flare_eclairGo");
        Other("Flare burns", "Flare_loop");
        Other("Jammer", "JammCible");
        Other("Flashlight click", "Torche_inOut");

        package = "Armes_impacts.Impacts.";
        Important("Camera destroyed", "RA_camSurveil_EXPLO", "Cam_Surveillance_EXPLO");
        Important("Barrel explodes", "RA_Explo_Barril", "Barril_explo");
        Important("Fire extinguisher bursts", "RA_Explo_Extincteur", "Explo_extincteur");
        Important("Glass breaks", "RA_Break_Window", "Glass_break", "PlexiGlass_break", "RA_impactShot_BreakG");
        Important("Light broken", "RA_Break_light", "light_break");
        Important("HUD interference", "perturb_Hud");
        Other("Bullet impact", "SW_Impact_Shot", "RA_ImpactShot", "RA_TraceShot");
        package = "Armes_impacts.Manip.";
        Other("Medical kit opened", "RA_Medical_open", "Medical_open");
        Movement("Weapon drawn or holstered", "RA_Gun_Equip", "RA_Rengaine", "Rengaine");

        package = "Sound_Persos.divers.";
        Important("Heartbeat", "Heart_Beat");
        Important("Melee hit", "Coup_coude", "Coup_crosse");
        Important("Body falls", "RA_BodyFall", "SW_BodyFall");
        Important("Neck snaps", "Grab_os");
        Important("Struggle", "RA_Grab_Debat", "Grab_Debat");
        Other("Zip line", "Zline_");
        Other("Switch pressed", "RA_interrupteur", "Interrupteur");
        Movement("Sliding down a pipe", "TUBSLIDE", "RA_Gliss_Tube");
        Movement("Climbing", "SW_TubClimb", "RA_TubClimb");
        package = "Sound_Persos.FootSteps.";
        Movement("Landing", "SW_Landing", "RA_Landing", "RA_LAnd_", "RA_FootLA");
        Movement("Heavy footsteps", "RA_FootDefCharge");
        Movement("Footsteps", "SW_Foot", "RA_Foot");
        package = "Sound_Persos.Fence.";
        Movement("Fence rattles", "RA_fence");
        package = "Sound_Persos.onomatopees.";
        Important("Death cry", "RA_Death", "Dead", "ono_death");
        Important("Gas choking", "RA_etouff", "ono_Etouff", "SAMGAZ");
        Important("Coughing", "RA_Tousse");
        Important("Cry of pain", "RA_onoPaf", "ono_gemi", "SAMHIT");
        Movement("Breathing", "RA_breath", "breath_masqGaz", "RA_respiration", "Respi_Snipe");
        package = "Sound_Persos.vetements_materiel.";
        Movement("Rolling", "SW_Roll", "RA_Roll", "Roll", "RA_matos_Roll");
        return table.ToArray();
    }
}

/// <summary>
/// The captions on screen: the newest last, a repeated one kept rather than added again. A repeated one points to its
/// newest sound with a place. One without a place, such as the player's own shot, leaves the earlier place its time.
/// </summary>
public sealed class CaptionFeed
{
    public const int Lines = 4;
    public const double Seconds = 3d;

    /// <summary>A sound this quiet in the mix is not heard, so it is not told either.</summary>
    public const float HeardGain = 0.05f;

    private readonly record struct Line(string Text, double Until, HeardPlace? Place, double PlaceUntil);

    private readonly List<Line> _lines = [];

    public int Count => _lines.Count;

    public string this[int index] => _lines[index].Text;

    /// <summary>How visible a line is, fading over its last half second.</summary>
    public float Opacity(int index, double now) => (float)Math.Clamp((_lines[index].Until - now) / 0.5d, 0d, 1d);

    /// <summary>Where a line's sound was heard, or null when it has no place.</summary>
    public HeardPlace? Place(int index, double now) => _lines[index].PlaceUntil > now ? _lines[index].Place : null;

    /// <summary>Whether a sound gets a caption: by the chosen level, and never the player's own movement.</summary>
    public static SoundCaption? For(string path, string? leaf, bool own, string mode)
    {
        if (mode == AccessibilitySettings.CaptionsOff) return null;
        SoundCaption? caption = SoundCaptions.Of(path) ?? (leaf is null ? null : SoundCaptions.Of(leaf));
        if (caption is null || caption.Movement && own) return null;
        return caption.Important || mode == AccessibilitySettings.CaptionsAll ? caption : null;
    }

    public void Add(SoundCaption caption, double now, HeardPlace? place = null)
    {
        ArgumentNullException.ThrowIfNull(caption);
        Expire(now);
        int at = _lines.FindIndex(l => l.Text == caption.Text);
        var line = new Line(caption.Text, now + Seconds, place, now + Seconds);
        if (at >= 0)
        {
            _lines[at] = place is null ? line with { Place = _lines[at].Place, PlaceUntil = _lines[at].PlaceUntil } : line;
            return;
        }

        if (_lines.Count == Lines) _lines.RemoveAt(0);
        _lines.Add(line);
    }

    public void Expire(double now) => _lines.RemoveAll(l => l.Until <= now || l.Until > now + Seconds + 1d);

    public void Clear() => _lines.Clear();
}
