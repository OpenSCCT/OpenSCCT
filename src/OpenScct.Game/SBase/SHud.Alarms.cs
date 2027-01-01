using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The simulation side of HUD alarms and map messages (spec/devices/alarm.md rules 12 and 13,
// spec/devices/message-trigger.md). The HUD pages draw AlarmsList and the message stacks.
public partial class SHud
{
    /// <summary>Volume, radius and pitch of the high-priority alarm loop.</summary>
    [Provenance(ProvenanceKind.Decoded, "ASHud::execAddAlarm game 0x10a91a60: Audio->PlaySound(PlayerOwner, 0, Snd_HiPrioAlarm, Location, 1.0, 100.0, 1.0, 0x12)")]
    public const float HiPrioAlarmVolume = 1f;

    [Provenance(ProvenanceKind.Decoded, "ASHud::execAddAlarm game 0x10a91a60: radius 100.0")]
    public const float HiPrioAlarmRadius = 100f;

    /// <summary>Alarms above this priority count as high priority (the loop, the HUD alarm box).</summary>
    [Provenance(ProvenanceKind.Decoded, "ASHud::execAddAlarm / execRemoveAlarm: MessagePriority > 4")]
    public const byte HiPrioAlarmAbove = 4;

    /// <summary>Adds an alarm once. The first of priority above 4 starts the looping high-priority sound.</summary>
    [UcNative("ASHud::execAddAlarm", Exe = 0x10a91a60)]
    [PortOf("nat:SBase.SHud.AddAlarm", Spec = "spec/devices/alarm.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "game 0x10a91a60: dedupe, first None slot or Insert(0,1), sound when no other alarm above 4 was listed")]
    [Provenance(ProvenanceKind.Estimated, "The play flags 0x12 (loop, 2D) go as a flat sound; the loop comes from the Sound's own flags")]
    public void AddAlarm(SAlarm? Al)
    {
        List<SAlarm?> list = AlarmsList;
        if (list.Contains(Al))
        {
            return;
        }

        bool firstHigh = true;
        foreach (SAlarm? a in list)
        {
            if (a is not null && a.MessagePriority > HiPrioAlarmAbove)
            {
                firstHigh = false;
                break;
            }
        }

        int empty = list.IndexOf(null);
        if (empty >= 0)
        {
            list[empty] = Al;
        }
        else
        {
            list.Insert(0, Al);
        }

        if (firstHigh && Al is { MessagePriority: > HiPrioAlarmAbove } && PlayerOwner is { XLevel: not null } owner)
        {
            owner.XLevel.World.Events.PlaySound(owner, new Name(Snd_HiPrioAlarm.Path), 0, HiPrioAlarmVolume,
                HiPrioAlarmRadius, 1f, flat: true);
        }
    }

    /// <summary>Removes an alarm. The high-priority sound stops when none above priority 4 is left.</summary>
    [UcNative("ASHud::execRemoveAlarm", Exe = 0x10a91b90)]
    [PortOf("nat:SBase.SHud.RemoveAlarm", Spec = "spec/devices/alarm.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "game 0x10a91b90: Remove(index), then StopSound(PlayerOwner, Snd_HiPrioAlarm) when none above 4 is left")]
    public void RemoveAlarm(SAlarm? Al)
    {
        List<SAlarm?> list = AlarmsList;
        int i = list.IndexOf(Al);
        if (i >= 0)
        {
            list.RemoveAt(i);
        }

        foreach (SAlarm? a in list)
        {
            if (a is not null && a.MessagePriority > HiPrioAlarmAbove)
            {
                return;
            }
        }

        PlayerOwner?.StopSound(Snd_HiPrioAlarm);
    }

    /// <summary>
    /// Clears the alarms and object markers at death or while spectating. A merc's markers in Neutralization only clear
    /// on the host, because the mode is read from the game.
    /// </summary>
    [Uc("SBase.SHud.EmptyAlarmsList", Sha1 = "d0d9657399e06aad068a2588d09884da78a2909e")]
    [PortOf("uc:SBase.SHud:EmptyAlarmsList", Spec = "spec/hud/counters-and-prompts.md#rules")]
    public void EmptyAlarmsList()
    {
        PlayerOwner?.StopSound(Snd_HiPrioAlarm);
        AlarmsList.Clear();
        MalfunctionGamePlayObjects.Clear();
        if (Level.Game is SGameInfo { MatchInfo.GameMode: EGameMode.GM_Neutralization } && P is { SPawnType: PawnType.SPAWNDEFENSE })
        {
            ActorToDraw.Clear();
        }
    }

    /// <summary>
    /// SHud.AddInfoMessageToStack (the zone message area, one entry). A repeated text only stays longer. The client
    /// HUD's copy is HudMessages.AddInfoMessageToStack.
    /// </summary>
    [PortOf("uc:SBase.SHud:AddInfoMessageToStack", Spec = "spec/hud/messages.md#rules")]
    public void AddInfoMessageToStack(string? Message, int Time, byte prio = 0)
    {
        if (string.IsNullOrEmpty(Message))
        {
            return;
        }

        float now = Level.TimeSeconds;
        int stay = SvmMath.Max(Time, SvmMath.Trunc(MessageMustStayTime));
        List<FStackedMessage> stack = InfoMessageStack;
        for (int i = 0; i < stack.Count; i++)
        {
            if (stack[i].Message == Message)
            {
                stack[i] = stack[i] with { StayInStackTime = SvmMath.Trunc(now + stay - stack[i].StartedTime) };
                return;
            }
        }

        stack.Add(new FStackedMessage { Message = Message, StartedTime = now, StayInStackTime = stay, prio = prio });
        if (stack.Count > 1)
        {
            int lowest = 0;
            for (int i = 0; i < stack.Count; i++)
            {
                if (stack[i].prio < stack[lowest].prio)
                {
                    lowest = i;
                }
            }

            stack.RemoveAt(lowest);
        }
    }

    /// <summary>The numbered HUD texts. The client HUD's copy is HudMessages.AddHudNumberMessageToStack.</summary>
    [PortOf("uc:SBase.SHud:AddHudNumberMessageToStack", Spec = "spec/hud/messages.md#rules")]
    public void AddHudNumberMessageToStack(int Message, int Time, byte prio = 0)
    {
        string text = Message switch
        {
            1 => DetectedMessage,
            2 => PlayerOwner?.GameReplicationInfo is { } gri && gri.GameMode != EGameMode.GM_Multi ? DetectedMessage : AreaIsolatedMessage,
            3 => MineOppositeWall,
            4 => TextMineLaunched,
            5 => TextNoiseEmitterOn,
            6 => TextNoiseEmitterOff,
            7 => TextMalfunction,
            8 => TextRebooting,
            _ => "",
        };
        Equipment.GadgetHud.AddMessageToStack(PlayerOwner as SPlayerController, text, Time, prio);
    }

    /// <summary>
    /// SHud.AddReticuleMessage: an empty text clears it, the same text extends its time and a different one replaces it
    /// unless the current one has a higher priority. The original's page clears a text that has run out. This HUD only
    /// hides it, so a text past its time counts as none here.
    /// </summary>
    [PortOf("uc:SBase.SHud:AddReticuleMessage", Spec = "spec/hud/messages.md#rules")]
    public void AddReticuleMessage(string? Text, int Time, byte prio = 0)
    {
        float now = Level.TimeSeconds;
        bool shown = !string.IsNullOrEmpty(ReticuleMessage.Message) &&
            ReticuleMessage.StartedTime + ReticuleMessage.StayInStackTime > now;
        if (string.IsNullOrEmpty(Text))
        {
            ReticuleMessage = ReticuleMessage with { Message = "" };
        }
        else if (shown && ReticuleMessage.Message == Text)
        {
            ReticuleMessage = ReticuleMessage with { StayInStackTime = Time };
        }
        else if (!shown || ReticuleMessage.prio <= prio)
        {
            ReticuleMessage = new FStackedMessage { Message = Text, StayInStackTime = Time, StartedTime = now, prio = prio };
        }
    }
}
