using static Orake.Common.Game.GameConstants;
using Orake.Common.Persistence;
using Orake.Common.Text;

namespace Orake.Common.Game;

/// <summary>
/// VB6 <c>EventWrapperRec</c> (data/events/eventN.dat). Written field by field; sub-events, their text lines and
/// data values are stored as an Int32 count followed by the items (1-based).
/// </summary>
public sealed class EventDefinition : IVb6Record
{
    public const int TextLength = 250;

    public string Name = VbString.NewFixed(NameLength);
    public byte CheckSwitch;
    public byte CheckVariable;
    public byte CheckHasItem;
    public int SwitchIndex;
    public byte SwitchCompare;
    public int VariableIndex;
    public byte VariableCompare;
    public int VariableCondition;
    public int HasItemIndex;
    /// <summary>1-based; index 0 unused. Empty when the event has no sub-events.</summary>
    public SubEvent[] SubEvents = [];
    public byte Trigger;
    public byte WalkThrough;
    public byte Animated;
    public readonly int[] Graphic = new int[3];

    public bool HasSubEvents => SubEvents.Length > 1;

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, NameLength);
        v.Byte(ref CheckSwitch);
        v.Byte(ref CheckVariable);
        v.Byte(ref CheckHasItem);
        v.Int32(ref SwitchIndex);
        v.Byte(ref SwitchCompare);
        v.Int32(ref VariableIndex);
        v.Byte(ref VariableCompare);
        v.Int32(ref VariableCondition);
        v.Int32(ref HasItemIndex);

        var count = Math.Max(SubEvents.Length - 1, 0);
        v.Int32(ref count);
        if (v.IsReading)
        {
            SubEvents = count > 0 ? OneBased<SubEvent>(count) : [];
        }

        v.Records(SubEvents, 1, count);
        v.Byte(ref Trigger);
        v.Byte(ref WalkThrough);
        v.Byte(ref Animated);
        v.Int32s(Graphic, 0, 2);
    }
}

public sealed class SubEvent : IVb6Record
{
    /// <summary>An <see cref="EventCommand"/> value (stored as a VB6 Long).</summary>
    public int Type;
    /// <summary>1-based; index 0 unused.</summary>
    public string[] Text = [];
    /// <summary>1-based; index 0 unused.</summary>
    public int[] Data = [];

    public EventCommand Command => (EventCommand)Type;

    public void Visit(IVb6Visitor v)
    {
        v.Int32(ref Type);

        var textCount = Math.Max(Text.Length - 1, 0);
        v.Int32(ref textCount);
        if (v.IsReading)
        {
            Text = textCount > 0 ? OneBasedStrings(textCount, VbString.NewFixed(EventDefinition.TextLength)) : [];
        }

        v.FixedStrings(Text, EventDefinition.TextLength, 1, textCount);

        var dataCount = Math.Max(Data.Length - 1, 0);
        v.Int32(ref dataCount);
        if (v.IsReading)
        {
            Data = dataCount > 0 ? new int[dataCount + 1] : [];
        }

        v.Int32s(Data, 1, dataCount);
    }
}

/// <summary>VB6 <c>EventType</c>.</summary>
public enum EventCommand
{
    Message = 0,
    Menu,
    Quit,
    OpenShop,
    OpenBank,
    GiveItem,
    ChangeLevel,
    PlayAnimation,
    Warp,
    GoTo,
    Switch,
    Variable,
    AddText,
    OpenMarket,
    ChatBubble,
    Branch,
    ChangeSkill,
    ChangeSprite,
    ChangePK,
    SpawnNpc,
    ChangeClass,
    ChangeSex,
    ChangeExp,
    SpecialEffect,
    PlaySound,
    PlayBgm,
    StopSound,
    FadeoutBgm,
    SetAccess,
    CustomScript,
    OpenEvent,
    GiveQuest,
    Checkpoint,
    ChangeGraphic,
    PlayVideo,
    ChangeVitals,
    OpenBankMember,
    MapRespawn,
}
