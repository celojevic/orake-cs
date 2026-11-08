using System.Globalization;
using Orake.Client.Ui.Windows;

namespace Orake.Client.Ui;

/// <summary>Opening windows by name, for <c>--open-window</c> (screenshots of windows without clicking).</summary>
public sealed partial class Hud
{
    /// <summary>
    /// Opens a window by its <see cref="GuiWindowId"/> name (case-insensitive) or one of the forms ("keybinds",
    /// "bugreport"). A ":n" suffix turns a paged window's pages n times (e.g. "character:2" for the equipment). The
    /// chat-area windows open with a sample question. Returns false for an unknown name.
    /// </summary>
    public bool OpenWindowByName(string spec)
    {
        var parts = spec.Split(':', 2);
        var name = parts[0].Trim();
        var turns = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        switch (name.ToLowerInvariant())
        {
            case "keybinds":
                RequestKeybindEditor();
                return true;
            case "bugreport":
                RequestBugReport();
                return true;
            case "currency":
                Window<CurrencyWindow>()?.Open(CurrencyMenu.Drop, 1);
                return true;
            case "changename":
                Window<ChangeNameWindow>()?.Open();
                return true;
            case "dialogue":
                Window<DialogueWindow>()?.Show("Trade Request", "Someone has requested a trade. Would you like to accept?", DialogueType.Notice, true);
                return true;
            case "news":
                if (Window<NewsWindow>() is { } news && news.Text.Length == 0)
                {
                    news.Text = "Welcome to Orake Classic!";
                }

                break;
        }

        if (!Enum.TryParse<GuiWindowId>(name, ignoreCase: true, out var id) || !Enum.IsDefined(id))
        {
            return false;
        }

        SetVisible(id, true);
        for (var i = 0; i < turns; i++)
        {
            (Window(id) as ICyclePages)?.CyclePage();
        }

        return true;
    }
}
