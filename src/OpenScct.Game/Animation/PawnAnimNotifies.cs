using System;
using System.Collections.Generic;
using System.Text.Json;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Animation;

/// <summary>
/// The script notifies (AnimNotify_Script) of a level, a level service. Only footsteps run by default.
/// </summary>
public sealed class AnimNotifyHandlers
{
    private readonly Dictionary<Name, Action<Actor>> _handlers = new();

    /// <summary>Runs <paramref name="handler"/> for a script notify. Replaces a default.</summary>
    public AnimNotifyHandlers Register(Name notifyName, Action<Actor> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handlers[notifyName] = handler;
        return this;
    }

    public bool TryRun(Actor owner, Name notifyName)
    {
        if (!_handlers.TryGetValue(notifyName, out Action<Actor>? handler))
        {
            return false;
        }

        handler(owner);
        return true;
    }

    /// <summary>The level's handlers, made and installed on first use.</summary>
    public static AnimNotifyHandlers Of(Level level)
    {
        ArgumentNullException.ThrowIfNull(level);
        if (level.GetService<AnimNotifyHandlers>() is not { } handlers)
        {
            handlers = new AnimNotifyHandlers();
            level.SetService(handlers);
        }

        return handlers;
    }
}

/// <summary>
/// The notifies of the pawn clips (spec/native/ANSWERS-anim.md A2.6), read from the converted <c>svm.anim/1</c>
/// sequences.
/// </summary>
public static class PawnAnimNotifies
{
    private static readonly Name PlayFootStepLeft = new("PlayFootStepLeft");
    private static readonly Name PlayFootStepRight = new("PlayFootStepRight");
    private static readonly Name Spine1 = new("B Spine1");

    [UcNative("UAnimNotify::Notify")]
    [PortOf("eng:USkeletalMeshInstance::UpdateAnimation", Spec = "spec/native/ANSWERS-anim.md#a2-updateanimation-0x111056c0-complete")]
    [Provenance(ProvenanceKind.Estimated, "AnimNotify_Script calls the owner's function NotifyName; AnimNotify_StopSound stops the sound on the owner (the native bodies are not decoded)")]
    public static void Fire(Actor owner, int channel, UAnimNotify notify)
    {
        if (owner.XLevel.World.IsReplaying) return;
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(notify);
        switch (notify)
        {
            case UAnimNotify_Sound sound when owner is SPawnAttaque spy &&
                channel == SBasePawn.DRAWCHANNEL && spy.PawnAnim[channel].StartBone == Spine1 &&
                sound.Sound.Path?.StartsWith("Sound_Persos.FootSteps.", StringComparison.Ordinal) == true:
                // DrawStSpBg2 is a full-body clip with its own footsteps. Walking plays it only above the spine, where
                // the leg channels already supply the footsteps.
                break;
            case UAnimNotify_Sound sound when owner is SBasePawn pawn &&
                pawn.PawnAnim[channel].Sequence.ToString().StartsWith("Relo", StringComparison.Ordinal) &&
                sound.Sound.Path?.StartsWith("Armes_impacts.Armes.", StringComparison.Ordinal) == true:
                // Handling sounds of the third-person reload. In first person the weapon's own reload sound has them
                // all.
                var pc = pawn.Level.GetLocalPlayerController();
                if (pc is { bBehindView: false } && ReferenceEquals(pc.Pawn, pawn) &&
                    ReferenceEquals(pc.ViewTarget ?? pc.Pawn, pawn)) break;
                pawn.PlayOwnedSound(sound.Sound, ESoundSlot.SLOT_None, sound.Volume, false,
                    sound.Radius, 1f, true, sound.BoneName);
                break;
            case UAnimNotify_Sound sound when owner is SBasePawn pawn:
                // The owner runs its own notifies. Other players hear the server's sound.
                pawn.PlayOwnedSound(sound.Sound, ESoundSlot.SLOT_None, sound.Volume, false,
                    sound.Radius, 1f, true, sound.BoneName);
                break;
            case UAnimNotify_Script script:
                RunScript(owner, script.NotifyName);
                break;
            case UAnimNotify_StopSound stop:
                if (!stop.Sound.IsNone)
                {
                    owner.StopSound(stop.Sound);
                }

                break;
            default:
                notify.Notify(owner);
                break;
        }
    }

    /// <summary>A script notify: the level's registered handler, else the ported default.</summary>
    public static void RunScript(Actor owner, Name notifyName)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (owner.XLevel?.GetService<AnimNotifyHandlers>() is { } handlers && handlers.TryRun(owner, notifyName))
        {
            return;
        }

        if (owner is not SBasePawn pawn)
        {
            return;
        }

        if (notifyName == PlayFootStepLeft)
        {
            pawn.PlayFootStepLeft();
        }
        else if (notifyName == PlayFootStepRight)
        {
            pawn.PlayFootStepRight();
        }
        else
        {
            Equipment.PawnVision.RunGoggleNotify(pawn, notifyName);
        }
    }

    /// <summary>The notifies of one converted sequence (its <c>notifies</c> array), in package order.</summary>
    public static IReadOnlyList<PawnClipNotify> Read(JsonElement sequence)
    {
        if (!sequence.TryGetProperty("notifies", out JsonElement list) || list.ValueKind != JsonValueKind.Array ||
            list.GetArrayLength() == 0)
        {
            return [];
        }

        var result = new List<PawnClipNotify>(list.GetArrayLength());
        foreach (JsonElement n in list.EnumerateArray())
        {
            if (!n.TryGetProperty("time", out JsonElement t) || !n.TryGetProperty("class", out JsonElement c))
            {
                continue;
            }

            JsonElement props = n.TryGetProperty("props", out JsonElement p) ? p : default;
            UAnimNotify? notify = c.GetString() switch
            {
                "Engine.AnimNotify_Sound" => new UAnimNotify_Sound
                {
                    Sound = Asset(props, "Sound"),
                    Volume = Num(props, "Volume", 1f),
                    Radius = (int)Num(props, "Radius", 0f),
                    BoneName = new Name(Str(props, "BoneName")),
                },
                "Engine.AnimNotify_StopSound" => new UAnimNotify_StopSound { Sound = Asset(props, "Sound") },
                "Engine.AnimNotify_Script" => new UAnimNotify_Script { NotifyName = new Name(Str(props, "NotifyName")) },
                _ => null,
            };
            if (notify is not null)
            {
                result.Add(new PawnClipNotify(t.GetSingle(), notify));
            }
        }

        return result;
    }

    private static AssetRef Asset(JsonElement props, string key) =>
        props.ValueKind == JsonValueKind.Object && props.TryGetProperty(key, out JsonElement v) &&
        v.ValueKind == JsonValueKind.Object && v.TryGetProperty("$asset", out JsonElement a)
            ? new AssetRef(a.GetString())
            : default;

    private static float Num(JsonElement props, string key, float fallback) =>
        props.ValueKind == JsonValueKind.Object && props.TryGetProperty(key, out JsonElement v) &&
        v.ValueKind == JsonValueKind.Number
            ? v.GetSingle()
            : fallback;

    private static string? Str(JsonElement props, string key) =>
        props.ValueKind == JsonValueKind.Object && props.TryGetProperty(key, out JsonElement v) &&
        v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
