using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.State;

/// <summary>
/// NPC conversations and the event system as the client sees it (VB6 <c>modEvents</c>: <c>Events()</c>,
/// <c>CurrentEvent</c>, <c>CurrentEventIndex</c>; <c>Switches()</c>, <c>Variables()</c>; <c>Player(MyIndex).EventGraphic()</c>).
/// </summary>
public sealed class EventState
{
    public EventState()
    {
        for (var i = 0; i < Definitions.Length; i++)
        {
            Definitions[i] = new EventDefinition();
        }

        Array.Fill(SwitchNames, string.Empty);
        Array.Fill(VariableNames, string.Empty);
    }

    /// <summary>Event definitions sent with EventData (VB6 <c>Events()</c>), 1-based.</summary>
    public EventDefinition[] Definitions { get; } = new EventDefinition[MaxEvents + 1];

    /// <summary>The conversation step being shown (VB6 <c>CurrentEvent</c>); null when no conversation is open.</summary>
    public SubEvent? Current { get; set; }

    /// <summary>The step number of <see cref="Current"/> in its event (VB6 <c>CurrentEventIndex</c>).</summary>
    public int CurrentIndex { get; set; }

    /// <summary>The event chat window is open (VB6 <c>GUIWindow(GUI_EVENTCHAT).visible</c> / <c>inChat</c> for events).</summary>
    public bool InConversation => Current is not null;

    /// <summary>Switch names from the event editor (VB6 <c>Switches()</c>), 1-based.</summary>
    public string[] SwitchNames { get; } = new string[MaxEventSwitches + 1];

    /// <summary>Variable names from the event editor (VB6 <c>Variables()</c>), 1-based.</summary>
    public string[] VariableNames { get; } = new string[MaxEventVariables + 1];

    /// <summary>The graphic each event shows for our character (VB6 <c>Player(MyIndex).EventGraphic()</c>), 1-based.</summary>
    public byte[] Graphics { get; } = new byte[MaxEvents + 1];

    /// <summary>
    /// Our threshold flag, toggled by threshold tiles (VB6 <c>Player(MyIndex).Threshold</c>; the VB6 client read it
    /// but its assignment was commented out).
    /// </summary>
    public byte Threshold { get; set; }

    /// <summary>The menu choices of the current step (its text lines after the first); option n is at index n - 1.</summary>
    public IReadOnlyList<string> MenuOptions =>
        Current is { Command: EventCommand.Menu, Text.Length: > 2 } menu ? menu.Text[2..] : [];
}
