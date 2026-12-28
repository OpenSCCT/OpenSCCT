using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Server;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>
/// Joining a server and changing maps in the "In the light" look (docs/MENUS.md): what is happening, how long it has
/// taken and a way to stop. Going to a round shows that round's picture.
/// </summary>
public partial class ConnectingScreen
{
    private LightLoading? _view;
    private LightButton? _stop;
    private string? _lightPicture, _lightTip;
    private ulong _stateAt;
    private object? _timed;

    /// <summary>What the page shows instead of the visit's own state (tests).</summary>
    internal Func<LightConnecting>? Preview { get; init; }

    protected override Vector2 ResponsiveReference => _view is null ? base.ResponsiveReference : new(1600f, 900f);

    private void BuildLight()
    {
        _view = new LightLoading();
        BuildCanvas(responsive: true);
        PageCanvas.AddChild(_view);
        _stop = _view.Button("Leave", "Stop connecting", PressStop);
        // A second click on what opened this page does not stop it at once.
        _stop.Target("before");
        _stop.Target("page");
        RefreshLight();
        _stop.GrabFocus();
    }

    private void RefreshLight()
    {
        if (_view is null || _stop is null || (Preview?.Invoke() ?? Read()) is not { } now) return;
        // The time runs from the last thing that happened.
        (OnlineClientState, int, int) happening = (now.State, now.Log.Count, now.Log.Count > 0 ? now.Log[^1].GetHashCode(StringComparison.Ordinal) : 0);
        if (!happening.Equals(_timed))
        {
            _timed = happening;
            _stateAt = Time.GetTicksMsec();
        }

        int waited = (int)((Time.GetTicksMsec() - _stateAt) / 1000);
        string seconds = waited < 2 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $", {waited} seconds");
        string picture = now.Round ? $"{now.Map}/{now.Merc}/{now.Seed}" : string.Empty;
        if (picture != _lightPicture)
        {
            _lightPicture = picture;
            _view.SetPicture(now.Round ? MapImages.Loading(now.Maps, now.Map, now.Merc, now.Seed)
                : MainMenu.BackdropMaps.Select(m => MapImages.Loading(now.Maps, m, merc: false, seed: 0)).FirstOrDefault(p => p is not null));
            _lightTip = now.Round ? LoadingTip.Pick(now.Merc) : string.Empty;
        }

        bool unseen = now.State is OnlineClientState.Loading or OnlineClientState.Match && !now.CanShow;
        _view.Set(now.Round
            ? new LightLoadingWords
            {
                State = now.State switch
                {
                    OnlineClientState.Travelling => "Changing maps" + seconds,
                    OnlineClientState.Match => "The round is on",
                    _ => unseen ? "Waiting for the round" + seconds : "Loading the map",
                },
                Title = LightLoading.MapName(now.Maps, now.Map),
                Mode = now.Mode,
                Side = now.Merc ? 1 : 0,
                Task = now.Task.Trim(),
                Tip = _lightTip ?? string.Empty,
                Notice = unseen ? "This map cannot be shown with the content on this PC. The round goes on without a picture." : string.Empty,
            }
            : now.State == OnlineClientState.Travelling
                ? new LightLoadingWords { State = "Changing maps" + seconds, Title = "Back to the lobby" }
                : new LightLoadingWords
                {
                    State = now.Reconnecting ? "Connection lost. Reconnecting to" : "Connecting to",
                    Title = now.Server.Length > 0 ? now.Server : "The server",
                    Steps = LightConnecting.Steps(now.Log, "Waiting for an answer" + seconds),
                });

        // The load is about to hold every frame: a button that cannot answer is not shown.
        bool canStop = !(now.Round && now.State == OnlineClientState.Loading && now.CanShow);
        if (_stop.Visible != canStop) _stop.Visible = canStop;
        string stop = now.State == OnlineClientState.Connecting ? "Stop connecting" : "Leave the session";
        if (_stop.Text != stop) _stop.Text = stop;
        _stop.Target(stop);
        _view.Fit(LayoutSize);
        if (canStop && GetViewport().GuiGetFocusOwner() is null) _stop.GrabFocus();
    }

    /// <summary>Joining stops at once. A session the player is in asks first.</summary>
    private void PressStop()
    {
        if (_stop?.Text == "Stop connecting") Leave();
        else ConfirmBox.Open(this, new ConfirmBox { Name = "LeaveSession", Question = "Leave the session?", YesCaption = "Leave", NoCaption = "Stay", Yes = Leave, No = () => _stop?.GrabFocus() });
    }

    private void Leave()
    {
        if (Stopped is { } stopped) stopped();
        else Service?.Leave();
    }

    /// <summary>Runs instead of leaving the visit (tests).</summary>
    internal Action? Stopped { get; init; }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_view is null)
        {
            base._UnhandledKeyInput(@event);
            return;
        }

        if (!IsVisibleInTree() || IsQueuedForDeletion() || _stop is not { Visible: true } || @event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        PressStop();
    }

    private LightConnecting? Read()
    {
        if (Service?.Client is not { } client) return null;
        string map = client.TravellingTo ?? client.CurrentMap ?? client.Lobby.Setup.Map ?? string.Empty;
        return new LightConnecting
        {
            State = client.State,
            Reconnecting = client.Reconnecting,
            Map = map,
            Maps = client.Maps,
            Round = client.State is OnlineClientState.Loading or OnlineClientState.Match || (client.State == OnlineClientState.Travelling && !MapCatalog.IsMenuMap(map)),
            Merc = client.Lobby.Local?.Team == 1,
            Seed = client.LoadingPictureSeed,
            Mode = LobbySetup.ModeName(client.Lobby.Setup.Mode),
            Task = Explanation(client, client.Lobby.Setup.Mode),
            Server = client.Lobby.ServerName.Length > 0 ? client.Lobby.ServerName : client.Target.Name,
            Log = client.ConnectLog,
            CanShow = client.CurrentMap is not { } current || Service.Catalog.CanRender(current),
        };
    }
}

/// <summary>What the connecting page reads of a visit.</summary>
internal sealed record LightConnecting
{
    public bool Reconnecting { get; init; }

    public OnlineClientState State { get; init; }

    public bool Round { get; init; }

    public string Map { get; init; } = string.Empty;

    public MapCatalog? Maps { get; init; }

    public bool Merc { get; init; }

    /// <summary>The server's pick among the map's pictures.</summary>
    public int? Seed { get; init; }

    public string Mode { get; init; } = string.Empty;

    public string Task { get; init; } = string.Empty;

    public string Server { get; init; } = string.Empty;

    public IReadOnlyList<string> Log { get; init; } = [];

    public bool CanShow { get; init; } = true;

    /// <summary>The visit's log as steps: "Trying relay x..." starts one, an indented line says how it went.</summary>
    public static IReadOnlyList<(string Step, string Outcome)> Steps(IReadOnlyList<string> log, string waiting)
    {
        ArgumentNullException.ThrowIfNull(log);
        var steps = new List<(string Step, string Outcome)>();
        foreach (string line in log)
        {
            string text = line.Trim();
            if (text.Length == 0) continue;
            if (line[0] == ' ' && steps.Count > 0) steps[^1] = (steps[^1].Step, Sentence(text));
            else steps.Add((Name(text), string.Empty));
        }

        if (steps.Count > 0 && steps[^1].Outcome.Length == 0) steps[^1] = (steps[^1].Step, waiting);
        return steps;
    }

    private static string Name(string line)
    {
        const string trying = "Trying ";
        if (line.StartsWith(trying, StringComparison.Ordinal)) line = line[trying.Length..].TrimEnd('.');
        foreach ((string kind, string words) in new[] { ("direct ", "Directly at "), ("LAN ", "On the local network at "), ("relay ", "Through the relay at "), ("NAT punch via ", "Through the router with help from ") })
            if (line.StartsWith(kind, StringComparison.Ordinal)) return words + line[kind.Length..];
        return Sentence(line);
    }

    private static string Sentence(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
