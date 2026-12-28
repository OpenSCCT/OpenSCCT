using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>Readable in-game release notes and announcements, using the dashboard's cached data.</summary>
public partial class DashboardDetailsScreen : MenuPage
{
    private const string ReleasesUrl = "https://github.com/OpenSCCT/OpenSCCT/releases";
    private MenuDashboardService? _data;
    private IDisposable? _watch;
    private Label? _status, _announcement;
    private ChangelogResponse? _shown;
    private ScrollContainer? _scroll;
    private float _stickScroll;

    public bool IsAnnouncement { get; init; }
    public static DashboardDetailsScreen ShowChangelog(SceneTree tree) => FrontEnd.Show(tree, new DashboardDetailsScreen());
    public static DashboardDetailsScreen ShowAnnouncement(SceneTree tree) => FrontEnd.Show(tree, new DashboardDetailsScreen { IsAnnouncement = true });

    public override void _Ready()
    {
        Name = IsAnnouncement ? "AnnouncementDetails" : "ChangelogDetails";
        BuildLight();
    }

    private void Back() => FrontEnd.Show(GetTree(), new MainMenu { InitialFocus = IsAnnouncement ? "ReadAnnouncement" : "WhatsNew" });

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (_scroll is not null && IsVisibleInTree() && !IsQueuedForDeletion() && input is InputEventKey { Pressed: true } key)
        {
            int page = Math.Max(1, (int)(_scroll.Size.Y * 0.8f));
            switch (key.Keycode)
            {
                case Key.Pagedown: _scroll.ScrollVertical += page; break;
                case Key.Pageup: _scroll.ScrollVertical -= page; break;
                case Key.Home: _scroll.ScrollVertical = 0; break;
                case Key.End: _scroll.ScrollVertical = (int)_scroll.GetVScrollBar().MaxValue; break;
                default: base._UnhandledKeyInput(input); return;
            }
            GetViewport().SetInputAsHandled();
            return;
        }
        base._UnhandledKeyInput(input);
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
        if (_scroll is null || !IsVisibleInTree() || IsQueuedForDeletion() || !SettingsStore.Current.Pad.Enabled) return;
        int device = PadMenus.CurrentDevice();
        float axis = device < 0 ? 0f : Input.GetJoyAxis(device, JoyAxis.RightY);
        if (Math.Abs(axis) <= 0.25f) { _stickScroll = 0f; return; }
        _stickScroll += axis * 480f * (float)delta;
        int movement = (int)_stickScroll;
        _stickScroll -= movement;
        _scroll.ScrollVertical += movement;
    }

    private void Refresh()
    {
        if (_data is null) return;
        RefreshLight();
    }

    public override void _ExitTree()
    {
        if (_data is not null) _data.Changed -= Refresh;
        _watch?.Dispose();
    }
}
