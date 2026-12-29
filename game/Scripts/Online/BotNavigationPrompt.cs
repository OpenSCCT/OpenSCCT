using System;
using System.Globalization;
using System.IO;
using Godot;
using OpenScct.Bots;
using OpenScct.Content;
using OpenScct.Game.AI;
using OpenScct.Maps;
using OpenScct.Server;
using OpenScctGame.UI;

namespace OpenScctGame.Online;

/// <summary>Offers the map's prebuilt navigation before a local host starts a game with bots.</summary>
internal sealed partial class BotNavigationPrompt : BotDialog
{
    private const string PromptName = "BotNavigationPrompt";
    private string _folder = null!;
    private SvMapManifest _map = null!;
    private string _title = string.Empty;
    private Action _launch = null!;
    private Func<bool> _stillValid = null!;
    private ContentBotNavigation? _navigation;
    private ContentPacks.DownloadJob? _job;
    private ulong _lookupDeadline;
    private bool _finished;
    private Label _text = null!;
    private LightBar _bar = null!;
    private LightButton _download = null!, _local = null!;

    private BotNavigationPrompt() : base(PromptName, "Bot navigation") { }

    protected override Vector2 LightSize => new(760f, 0f);

    public static bool Offer(Node parent, MapCatalog maps, string map, Action launch, Func<bool> stillValid)
    {
        if (parent.FindChild(PromptName, recursive: false, owned: false) is not null) return true;
        if (maps.FindFolder(map) is not { } folder) return false;

        SvMapManifest manifest;
        try
        {
            manifest = SvMapManifest.Load(Path.Combine(folder, SvMapHash.ManifestFile));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SvMapFormatException)
        {
            return false;
        }

        ContentIndex? index = ContentPacks.Index;
        ContentBotNavigation? nav = index?.FindBotNavigation(manifest.Map, manifest.SimHash, NavGraph.FormatVersion);
        if (nav is null ? index is not null || ContentPacks.IndexError is not null
            : AiNavCache.HasPreparedGraphs(folder, manifest.Map, nav.SimHash, nav.ActivationMask))
        {
            return false;
        }

        Open(parent, folder, manifest, MapTitles.Of(maps, map), nav, launch, stillValid);
        return true;
    }

    internal static BotNavigationPrompt Open(Node parent, string folder, SvMapManifest map, string title, ContentBotNavigation? navigation, Action launch, Func<bool> stillValid)
    {
        var prompt = new BotNavigationPrompt
        {
            _folder = folder, _map = map, _title = title, _launch = launch, _stillValid = stillValid, _navigation = navigation,
        };
        parent.AddChild(prompt);
        return prompt;
    }

    protected override void BuildLight(LightWindow window)
    {
        _text = LightWindow.Words("Offer", UiLight.Text, 20);
        window.Body.AddChild(_text);
        _bar = new LightBar("Progress", UiLight.Paper) { Visible = false };
        window.Body.AddChild(_bar);
        window.FootButton("BotNavigationCancel", "Cancel", RequestClose);
        _local = window.FootButton("BotNavigationLocal", "Build on this PC", () => Finish(launch: true));
        _download = window.FootButton("BotNavigationDownload", "Download and play", Download, main: true);
        window.Home = () => _download.Disabled ? _local : _download;
        _lookupDeadline = Time.GetTicksMsec() + 3000;
        UpdateOffer();
        window.Refit();
        window.Home()?.GrabFocus();
    }

    protected override void RequestClose() => Finish(launch: false);

    public override void _Process(double delta)
    {
        if (_finished) return;
        if (!_stillValid())
        {
            Finish(launch: false);
            return;
        }

        if (_job is { Done: true })
        {
            Finish(launch: true);
        }
        else if (_job is { Error: { } error })
        {
            if (!_download.Disabled) return;
            _bar.Visible = false;
            LightWindow.Write(_text, $"The download failed. {error}\nTry again, or build the routes on this PC.");
            _download.Text = "Try again";
            Enable(true);
            _download.GrabFocus();
        }
        else if (_job is { } job)
        {
            _bar.Visible = true;
            _bar.Value = (float)job.Fraction;
            LightWindow.Write(_text, job.Describe());
        }
        else if (_navigation is null)
        {
            if (ContentPacks.Index is { } index)
            {
                _navigation = index.FindBotNavigation(_map.Map, _map.SimHash, NavGraph.FormatVersion);
                if (_navigation is null || AiNavCache.HasPreparedGraphs(_folder, _map.Map, _map.SimHash, _navigation.ActivationMask))
                {
                    Finish(launch: true);
                    return;
                }

                UpdateOffer();
            }
            else if (ContentPacks.IndexError is not null || Time.GetTicksMsec() >= _lookupDeadline)
            {
                Finish(launch: true);
            }
        }
    }

    public override void _ExitTree()
    {
        base._ExitTree();
        if (_job is { Running: true } job) job.Cancel();
    }

    private void UpdateOffer()
    {
        bool focused = _local.HasFocus();
        Enable(_navigation is not null);
        LightWindow.Write(_text, _navigation is { } nav
            ? string.Create(CultureInfo.InvariantCulture,
                $"Download ready-made bot routes for {_title} ({nav.Download.Size / 1048576.0:0.0} MB)?\nBuilding them on this PC can take a few minutes.")
            : $"Looking for ready-made bot routes for {_title}…");
        if (focused && _navigation is not null) _download.GrabFocus();
    }

    private void Enable(bool on)
    {
        _download.Disabled = !on;
        _download.FocusMode = on ? FocusModeEnum.All : FocusModeEnum.None;
    }

    private void Download()
    {
        if (_navigation is not { } nav || _job is { Running: true } || _finished) return;
        Enable(false);
        _local.GrabFocus();
        _job = ContentPacks.DownloadBotNavigation(_map.Map, nav);
    }

    private void Finish(bool launch)
    {
        if (_finished) return;
        _finished = true;
        if (_job is { Running: true } job) job.Cancel();
        Close();
        if (launch && _stillValid()) _launch();
    }
}
