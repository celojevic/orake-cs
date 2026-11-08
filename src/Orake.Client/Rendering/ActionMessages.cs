using Orake.Common.Game;

namespace Orake.Client.Rendering;

/// <summary>VB6 <c>ActionMsgRec</c>: floating text on the map; X and Y are map pixels (screen pixels for screen/boss messages).</summary>
public sealed class ActionMessageSlot
{
    public string Message = string.Empty;
    public int Color;
    public ActionMessageType Type;

    /// <summary>When it was made (0 = free slot).</summary>
    public long Created;

    public int Scroll;
    public int X;
    public int Y;
    public int Alpha;

    public bool IsUsed => Created != 0;
}

/// <summary>What one frame of an action message draws: where (before the camera for map messages) and how opaque.</summary>
public readonly record struct ActionMessageFrame(int Slot, int X, int Y, int Alpha, bool OnMap, bool WithBanner);

/// <summary>
/// The VB6 action message ring (<c>ActionMsg()</c>, <c>ActionMsgIndex</c>, <c>CreateActionMsg</c>,
/// <c>ClearActionMsg</c>) and the per-frame part of <c>DrawActionMsg</c>: lifetimes, scrolling and fading.
/// </summary>
public sealed class ActionMessages
{
    /// <summary>VB6 <c>MAX_BYTE</c>.</summary>
    public const int Size = 255;

    private const int TileSize = 32;

    private readonly Random _random;

    public ActionMessages(Random? random = null)
    {
        _random = random ?? Random.Shared;
        for (var i = 0; i < Slots.Length; i++)
        {
            Slots[i] = new ActionMessageSlot();
        }
    }

    /// <summary>The ring, 1-based.</summary>
    public ActionMessageSlot[] Slots { get; } = new ActionMessageSlot[Size + 1];

    /// <summary>The last slot used (VB6 <c>ActionMsgIndex</c>).</summary>
    public int Index { get; private set; }

    /// <summary>How long each type shows (VB6 <c>DrawActionMsg</c>'s <c>Time</c>).</summary>
    public static int Lifetime(ActionMessageType type) => type switch
    {
        ActionMessageType.Screen => 3000,
        ActionMessageType.Boss => 15000,
        _ => 1500,
    };

    /// <summary>VB6 <c>CreateActionMsg</c>; scrolling messages start a little off their spot, at random.</summary>
    public void Create(string message, int color, ActionMessageType type, int x, int y, long now)
    {
        Index++;
        if (Index >= Size)
        {
            Index = 1;
        }

        var slot = Slots[Index];
        slot.Message = message;
        slot.Color = color;
        slot.Type = type;
        slot.Created = now;
        slot.Scroll = 1;
        slot.X = x;
        slot.Y = y;
        slot.Alpha = 255;
        if (type == ActionMessageType.Scroll)
        {
            slot.Y += _random.Next(-2, 7);
            slot.X += _random.Next(-8, 9);
        }
    }

    /// <summary>VB6 <c>ClearActionMsg</c>.</summary>
    public void Clear(int index) => Slots[index] = new ActionMessageSlot();

    public void ClearAll()
    {
        for (var i = 1; i <= Size; i++)
        {
            Clear(i);
        }
    }

    /// <summary>
    /// One frame of VB6 <c>DrawActionMsg</c> for a slot: works out where it goes, scrolls and fades scrolling
    /// messages (per frame, as VB6 did), keeps only the newest screen/boss message and clears expired ones. Returns
    /// null when nothing is drawn. <paramref name="textWidth"/> measures boss messages (default font).
    /// </summary>
    public ActionMessageFrame? Step(int index, long now, int screenWidth, Func<string, int> textWidth)
    {
        var msg = Slots[index];
        if (!msg.IsUsed)
        {
            return null;
        }

        int x, y;
        var onMap = true;
        var banner = false;
        var halfLength = msg.Message.Trim().Length / 2 * 8;
        switch (msg.Type)
        {
            case ActionMessageType.Static:
                x = msg.X + (TileSize / 2) - halfLength;
                y = msg.Y > 0 ? msg.Y - (TileSize / 2) - 2 : msg.Y - (TileSize / 2) + 18;
                break;

            case ActionMessageType.Scroll:
                x = msg.X + (TileSize / 2) - halfLength;
                y = msg.Y > 0
                    ? msg.Y - (TileSize / 2) - 2 - EntityRules.VbLong(msg.Scroll * 0.6)
                    : msg.Y - (TileSize / 2) + 18 + EntityRules.VbLong(msg.Scroll * 0.6);
                msg.Scroll++;
                msg.Alpha -= 5;
                if (msg.Alpha <= 0)
                {
                    Clear(index);
                    return null;
                }

                break;

            case ActionMessageType.Screen:
            case ActionMessageType.Boss:
                // Only the newest of these stays (VB6 cleared this one and drew the highest slot of the type).
                for (var i = Size; i >= 1; i--)
                {
                    if (Slots[i].IsUsed && Slots[i].Type == msg.Type && i != index)
                    {
                        Clear(index);
                        index = i;
                        msg = Slots[i];
                        break;
                    }
                }

                // VB6 also passed these screen positions through ConvertMapX/Y, shifting them with the camera; they
                // are drawn at their screen position here.
                onMap = false;
                if (msg.Type == ActionMessageType.Screen)
                {
                    x = (screenWidth / 2) - (msg.Message.Trim().Length / 2 * 8);
                    y = 425;
                }
                else
                {
                    x = (screenWidth / 2) - EntityRules.VbLong(textWidth(msg.Message.Trim()) / 2.0);
                    y = 114;
                    banner = true;
                }

                break;

            default:
                return null;
        }

        if (now >= msg.Created + Lifetime(msg.Type))
        {
            Clear(index);
            return null;
        }

        return new ActionMessageFrame(index, x, y, msg.Alpha, onMap, banner);
    }
}
