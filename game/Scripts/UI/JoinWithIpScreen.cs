using System;
using System.Globalization;
using Godot;
using OpenScct.Net.Discovery;
using OpenScct.Server.Online;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>Join with IP (the original's JoinWithIp). The port defaults to 28888, the original's to 8888.</summary>
public partial class JoinWithIpScreen : MenuPage
{
    private Label? _status;

    public LineEdit? Address { get; private set; }

    public LineEdit? Port { get; private set; }

    public LineEdit? Password { get; private set; }

    public Button? JoinButton { get; private set; }

    /// <summary>An address to fill in instead of the last one, for a Discord Join (docs/DISCORD.md).</summary>
    public string? PresetAddress { get; init; }

    /// <summary>Opened from the Play page so Cancel goes back there.</summary>
    public bool FromSessions { get; init; }

    public override void _Ready()
    {
        Name = "JoinWithIp";
        BuildLight();
    }

    /// <summary>Splits "host:port". Without a port it is the game's own.</summary>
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

        // A port in the address overrides the Server Port field.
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
