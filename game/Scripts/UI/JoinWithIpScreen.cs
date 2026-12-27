using System;
using System.Globalization;
using Godot;
using OpenScct.Net.Discovery;
using OpenScct.Server.Online;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>
/// Join with IP (the original's JoinWithIp page: "Server Address", "Server Port"; docs/MENUS.md). The port starts at
/// this game's port, 28888 (the original's was 8888); an address may carry its own port ("host:port"). The address is
/// kept for next time; the password, when the server needs one, is asked for here too.
/// </summary>
public partial class JoinWithIpScreen : MenuPage
{
    private Label? _status;

    public LineEdit? Address { get; private set; }

    public LineEdit? Port { get; private set; }

    public LineEdit? Password { get; private set; }

    public Button? JoinButton { get; private set; }

    /// <summary>
    /// An address to fill in instead of the last one, with the password box focused: a Discord Join to a friend's
    /// server that has a password (docs/DISCORD.md).
    /// </summary>
    public string? PresetAddress { get; init; }

    /// <summary>Opened from the Play page: Cancel goes back there.</summary>
    public bool FromSessions { get; init; }

    public override void _Ready()
    {
        Name = "JoinWithIp";
        BuildLight();
    }

    /// <summary>"host:port" into its parts (the game's port when there is none).</summary>
    public static (string Host, int Port) Split(string? address)
    {
        string text = (address ?? string.Empty).Trim();
        int colon = text.LastIndexOf(':');
        if (colon > 0 && text.IndexOf(':') == colon && int.TryParse(text[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int port))
        {
            return (text[..colon], port);
        }

        return (text, BuildInfo.DefaultGamePort);
    }

    private void Join()
    {
        string host = Address?.Text.Trim() ?? string.Empty;
        if (host.Length == 0)
        {
            ShowStatus("Enter the host's address.");
            return;
        }

        // A port in the address wins; otherwise the Server Port field's.
        (string h, int p) = Split(host);
        bool ownPort = h.Length != host.Length;
        if (!ownPort && int.TryParse(Port?.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int typed))
        {
            p = typed;
        }

        host = h;

        if (p is <= 0 or > 65535)
        {
            ShowStatus("The port is a number from 1 to 65535.");
            return;
        }

        string address = host + ":" + p.ToString(CultureInfo.InvariantCulture);
        OnlineSettings.Current.LastAddress = address;
        OnlineSettings.Current.Save();
        try
        {
            OnlineService.Get(GetTree()).Join(JoinTarget.FromAddress(address), Password?.Text.Length > 0 ? Password.Text : null);
        }
        catch (ArgumentException ex)
        {
            ShowStatus(ex.Message);
        }
    }

    private void ShowStatus(string text)
    {
        if (_status is not null)
        {
            _status.Text = text;
        }
    }
}
