using Godot;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>Save as profile in the "In the light" look (docs/MENUS.md).</summary>
public partial class BotProfileNameDialog
{
    protected override Vector2 LightSize => new(760f, 0f);

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, "Keeps this bot in your profiles. You can use it for any bot of its side.");
        _name = new LineEdit
        {
            Name = "ProfileName", MaxLength = SavedBotProfile.MaxTitleLength, Text = _bot.Name, AccessibilityName = "Profile name", PlaceholderText = SavedBotProfile.DefaultTitle(_bot.Team),
        };
        UiLight.StyleField(_name);
        _name.TextSubmitted += _ => Save();
        window.Body.AddChild(_name);
        _status = window.Status;
        window.FootButton("SaveProfileCancel", "Cancel", RequestClose);
        window.FootButton("SaveProfileOk", "Save profile", Save, main: true);
        window.Groups = () => [(_name, [_name])];
        window.Home = () => _name;
        window.Fitted = size => FitField(_name, size);
        window.Refit();
        _name.Edit();
        _name.SelectAll();
    }

    internal static void FitField(LineEdit field, PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact;
        field.CustomMinimumSize = new Vector2(0f, compact ? 38f : 50f);
        field.AddThemeFontSizeOverride("font_size", compact ? 16 : 19);
    }
}
