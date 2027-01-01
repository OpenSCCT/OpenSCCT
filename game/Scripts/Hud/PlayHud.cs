using System;
using Godot;
using OpenScct.Net;
using OpenScctGame.Chat;
using OpenScctGame.Controls;
using OpenScctGame.Options;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Hud;

/// <summary>
/// Connects the HUD to a play scene: server calls, chat, HUD commands, the mission status page and the player's
/// settings. Call it after HudLayer.Attach. Settings and chat also work without the original HUD content.
/// </summary>
public static class PlayHud
{
    /// <summary>What <see cref="Attach"/> added.</summary>
    public sealed record Parts(HudLayer? Hud, ChatInput? Chat, HudCommands? Commands, GameStatusPage? Status, OptionsRuntime Options)
    {
        public ScoreboardOverlay? Scoreboard { get; init; }
    }

    public static Parts Attach(Node scene, PlaySession session, PlayInput? input, HudLayer? hud)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(session);
        OptionsRuntime options = OptionsRuntime.Attach(scene, session, input, hud);
        var chat = new ChatInput { Link = new SessionChatLink(session.Client), PlayInput = input };
        chat.Panel.SpeakFor = () => session.LocalController?.PlayerReplicationInfo?.PlayerID ?? 0;
        chat.CanOpen = () => !session.IsStopped &&
            (scene is not PlayRoot root || root.Config.Demo is null && root.Menu?.IsOpen != true);
        var statusLayer = new CanvasLayer { Name = "StatusLayer", Layer = HudLayer.DefaultLayer + 2 };
        var scoreboard = new ScoreboardOverlay { Session = session.Client, Fallback = hud?.Snapshot, Map = session.Settings.Map };
        statusLayer.AddChild(scoreboard);
        scene.AddChild(statusLayer);
        if (hud is null)
        {
            // The chat works without the converted HUD content.
            void Received(ChatLine line) => ChatNotifications.ReceiveChat(chat.Transcript, line, chat.Clock(), session.Client.LocalTeam);
            session.Client.ChatReceived += Received;
            chat.TreeExiting += () => session.Client.ChatReceived -= Received;
            scene.AddChild(chat);
            var fallbackCommands = new HudCommands { Scoreboard = scoreboard, PlayInput = input,
                Blocked = () => chat.IsOpen || session.IsStopped || (scene is PlayRoot play && play.Menu?.IsOpen == true) };
            scene.AddChild(fallbackCommands);
            return new Parts(null, chat, fallbackCommands, null, options) { Scoreboard = scoreboard };
        }

        hud.Options.KeyName = command => HudCommands.KeyOf(input?.Bindings, command) is { } key ? hud.Assets?.KeyDisplayName(key) ?? key : null;
        hud.Options.PadName = command => OpenScctGame.Options.GamepadInput.NameOf(command, merc: hud.Snapshot.Side == HudSide.Merc);
        hud.Options.PadActionName = action => OpenScctGame.Options.GamepadInput.NameOfAction(action, merc: hud.Snapshot.Side == HudSide.Merc);
        hud.MapName = () => session.Client.Map?.Name ?? session.Settings.Map;
        hud.Options.CurrentBindings = () => input?.Bindings;

        var status = new GameStatusPage { Source = hud.Snapshot, PlayInput = input };
        statusLayer.AddChild(status);

        chat.CanOpen = () => !session.IsStopped && !status.IsOpen &&
            (scene is not PlayRoot root || root.Config.Demo is null && root.Menu?.IsOpen != true);
        chat.VisibilityAllowed = () =>
        {
            chat.Panel.Side = hud.Snapshot.Side;
            return hud.Visible && hud.Snapshot.Valid && !hud.Snapshot.HideHud;
        };
        hud.Receiver.ModernChat = chat;
        hud.Console.Clear();
        hud.Connect(session.Client);
        scene.AddChild(chat);

        var commands = new HudCommands { Hud = hud, Status = status, Scoreboard = scoreboard, PlayInput = input,
            Blocked = () => chat.IsOpen || session.IsStopped || (scene is PlayRoot play && play.Menu?.IsOpen == true) };
        scene.AddChild(commands);
        return new Parts(hud, chat, commands, status, options) { Scoreboard = scoreboard };
    }
}
