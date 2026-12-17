using Orake.Client.Graphics;
using Orake.Common.Game;

namespace Orake.Client.Rendering;

/// <summary>Per-sprite animation counters VB6 kept in <c>TempPlayer</c>, <c>TempMapNpc</c> and <c>Player().Pet</c>.</summary>
public sealed class SpriteAnimation
{
    /// <summary>The walking frame shown at the start of a step, alternating 1 and 3 (VB6 <c>step</c>).</summary>
    public int Step;

    /// <summary>The idle frame of an always-animated sprite (VB6 <c>Anim</c>, 0 or 1) and when it last changed.</summary>
    public int Anim;

    public long AnimTimer;

    /// <summary>The attack frame (VB6 <c>SlashAnim</c>) and when it advances next (VB6 <c>NextAnim</c>).</summary>
    public int SlashAnim;

    public long NextAnim;
}

/// <summary>A source rectangle in a sprite sheet.</summary>
public readonly record struct SpriteFrame(int Left, int Top, int Width, int Height);

/// <summary>
/// The renderer-independent rules of the VB6 entity drawing and movement code, kept apart so they can be tested:
/// movement speeds and offsets (VB6 <c>ProcessMovement</c>, <c>ProcessNpcMovement</c>, <c>ProcessPetMovement</c>),
/// sprite frame selection (<c>DrawPlayer</c>, <c>DrawNpc</c>, <c>DrawPet</c>), elastic bars (<c>SetBarWidth</c>),
/// name colours (<c>GetPlayerRankColor</c>, <c>DrawNpcName</c>, <c>DrawPetName</c>) and word wrapping.
/// </summary>
public static class EntityRules
{
    /// <summary>
    /// How often the walk timer moves everything (VB6 <c>WalkTimer = tick + 30</c>). VB6's <c>GetTickCount</c> ticks in
    /// 15.6 ms steps, so the timer really fired every second tick: about every 31 ms.
    /// </summary>
    public const double WalkIntervalMs = 31.25;

    /// <summary>
    /// The frame time VB6 multiplied the speeds by (<c>ElapsedTime</c>): the loop ran many times per timer tick, so the
    /// iteration that ran the walk timer saw one tick of <c>GetTickCount</c>, 16 ms.
    /// </summary>
    public const int VbElapsedMs = 16;

    /// <summary>VB6 <c>WALK_SPEED</c>, <c>RUN_SPEED</c> (tiles per second) and <c>SIZE_X</c>.</summary>
    public const int WalkSpeed = 8, RunSpeed = 12, NpcSpeed = 6, SizeX = 32;

    /// <summary>VB6 NPC behaviours (<c>NPC_BEHAVIOUR_*</c>).</summary>
    public const int BehaviourAttackOnSight = 0, BehaviourAttackWhenAttacked = 1, BehaviourFriendly = 2,
        BehaviourShopkeeper = 3, BehaviourGuard = 4;

    /// <summary>VB6 pet attack behaviours (<c>PET_ATTACK_BEHAVIOUR_ATTACKONSIGHT</c>, <c>_GUARD</c>).</summary>
    public const int PetAttackOnSight = 1, PetGuard = 2;

    /// <summary>VB6 assigned Singles to Longs, rounding half to even (<c>CLng</c>).</summary>
    public static int VbLong(double value) => (int)Math.Round(value, MidpointRounding.ToEven);

    /// <summary>
    /// Pixels a player moves per walk-timer tick (VB6 <c>ProcessMovement</c>'s <c>MovementSpeed</c>, a Long):
    /// walking 4, running 6, crawling 2.
    /// </summary>
    public static int PlayerStepPixels(MovementType moving) => moving switch
    {
        MovementType.Walking => VbLong(VbElapsedMs / 1000.0 * (WalkSpeed * SizeX)),
        MovementType.Running => VbLong(VbElapsedMs / 1000.0 * (RunSpeed * SizeX)),
        MovementType.Crawling => VbLong(VbElapsedMs / 1000.0 * (WalkSpeed * 0.5 * SizeX)),
        _ => 0,
    };

    /// <summary>NPCs walk at 6 tiles a second (VB6 <c>ProcessNpcMovement</c>): 3 pixels per tick.</summary>
    public static int NpcStepPixels => VbLong(VbElapsedMs / 1000.0 * (NpcSpeed * SizeX));

    /// <summary>Pets walk like players (VB6 <c>ProcessPetMovement</c>): 4 pixels per tick.</summary>
    public static int PetStepPixels => VbLong(VbElapsedMs / 1000.0 * (WalkSpeed * SizeX));

    /// <summary>
    /// One walk-timer tick of an entity stepping into its tile: moves the offset towards 0 by <paramref name="pixels"/>
    /// and, once it is there, ends the move and swaps the step frame between 1 and 3. Returns true when the step ended.
    /// </summary>
    public static bool Advance(Direction dir, int pixels, ref int xOffset, ref int yOffset, ref MovementType moving, SpriteAnimation anim)
    {
        if (moving == 0)
        {
            return false;
        }

        switch (dir)
        {
            case Direction.Up:
                yOffset = Math.Max(0, yOffset - pixels);
                break;
            case Direction.Down:
                yOffset = Math.Min(0, yOffset + pixels);
                break;
            case Direction.Left:
                xOffset = Math.Max(0, xOffset - pixels);
                break;
            case Direction.Right:
                xOffset = Math.Min(0, xOffset + pixels);
                break;
        }

        var arrived = dir is Direction.Right or Direction.Down
            ? xOffset >= 0 && yOffset >= 0
            : xOffset <= 0 && yOffset <= 0;
        if (!arrived)
        {
            return false;
        }

        moving = 0;
        anim.Step = anim.Step == 1 ? 3 : 1;
        return true;
    }

    /// <summary>
    /// Where to draw an entity stepping into its tile (not VB6): its offset moved on by the part of the next walk tick
    /// that has already passed (<paramref name="fraction"/>, 0 to 1), never past the tile. The walk tick moves it only
    /// 32 times a second, so drawing just the offset shows no movement in half of the frames at 60 fps.
    /// </summary>
    public static int DrawnOffset(int offset, int pixels, double fraction)
    {
        var ahead = (int)Math.Round(pixels * Math.Clamp(fraction, 0, 1));
        return offset > 0 ? Math.Max(0, offset - ahead) : Math.Min(0, offset + ahead);
    }

    /// <summary>VB6 <c>isAnimated</c>: sprites that play their first two frames all the time.</summary>
    public static bool IsAnimated(int sprite) => sprite is 28 or 30 or 31 or 32 or 33 or 35 or 137 or 213 or 282 or 284;

    /// <summary>VB6 <c>hasShadow</c>.</summary>
    public static bool HasShadow(int sprite) => sprite is not (31 or 33 or 37 or 38 or 66 or 67);

    /// <summary>The sheet row for a direction (VB6 <c>spritetop</c>): down 0, left 1, right 2, up 3.</summary>
    public static int DirectionRow(Direction dir) => dir switch
    {
        Direction.Up => 3,
        Direction.Right => 2,
        Direction.Left => 1,
        _ => 0,
    };

    /// <summary>The walking frame: the step frame during the first quarter of a step into the tile, else standing (0).</summary>
    public static int WalkFrame(Direction dir, int xOffset, int yOffset, int step) => dir switch
    {
        Direction.Up when yOffset > 8 => step,
        Direction.Down when yOffset < -8 => step,
        Direction.Left when xOffset > 8 => step,
        Direction.Right when xOffset < -8 => step,
        _ => 0,
    };

    /// <summary>
    /// The frame to draw (VB6 <c>DrawPlayer</c>/<c>DrawNpc</c>/<c>DrawPet</c>): sheets are 8 frames across and 4
    /// directions down. Walking frames start at the left; the attack frames start half way across for players
    /// (<paramref name="slashStartEighths"/> 4) and a quarter across for NPCs and pets (2).
    /// </summary>
    public static SpriteFrame Frame(int sheetWidth, int sheetHeight, Direction dir, int frame, bool slashing, int slashAnim, int slashStartEighths)
    {
        var width = VbLong(sheetWidth / 8.0);
        var height = VbLong(sheetHeight / 4.0);
        var left = slashing ? VbLong(sheetWidth * slashStartEighths / 8.0) + (slashAnim * width) : frame * width;
        return new SpriteFrame(left, DirectionRow(dir) * height, width, height);
    }

    /// <summary>
    /// Advances an always-animated sprite's idle frame every 100 ms between 0 and 1 (VB6 <c>Anim</c>/<c>AnimTimer</c>).
    /// </summary>
    public static int IdleFrame(SpriteAnimation anim, long now)
    {
        if (anim.AnimTimer + 100 <= now)
        {
            anim.Anim++;
            if (anim.Anim >= 2)
            {
                anim.Anim = 0;
            }

            anim.AnimTimer = now;
        }

        return anim.Anim;
    }

    /// <summary>
    /// Advances the attack frame: players cycle 0-3 every eighth of their weapon speed, NPCs and pets 0-5 every 90 ms
    /// (VB6 <c>SlashAnim</c>/<c>NextAnim</c>).
    /// </summary>
    public static int SlashFrame(SpriteAnimation anim, long now, int lastFrame, int interval)
    {
        if (now > anim.NextAnim)
        {
            anim.SlashAnim = anim.SlashAnim > lastFrame - 1 ? 0 : anim.SlashAnim + 1;
            anim.NextAnim = now + interval;
        }

        return anim.SlashAnim;
    }

    /// <summary>
    /// VB6 <c>SetBarWidth</c>: moves a bar's drawn width a tenth of the way to its target (at least a pixel) per call;
    /// returns the new width.
    /// </summary>
    public static int SetBarWidth(int target, int width)
    {
        if (target < width)
        {
            var difference = VbLong((width - target) / 100.0 * 10);
            return width - Math.Max(1, difference);
        }

        if (target > width)
        {
            var difference = VbLong((target - width) / 100.0 * 10);
            return width + Math.Max(1, difference);
        }

        return width;
    }

    /// <summary>VB6 <c>GetPlayerRankColor</c>: staff by access level, members cyan, everyone else white.</summary>
    public static int RankColor(byte access, bool isMember) => (AccessLevel)access switch
    {
        AccessLevel.Player => isMember ? VbColors.Cyan : VbColors.White,
        AccessLevel.Monitor => VbColors.Magenta,
        AccessLevel.Mapper => VbColors.Green,
        AccessLevel.Developer => VbColors.Orange,
        AccessLevel.Creator => VbColors.Yellow,
        _ => VbColors.Black,
    };

    /// <summary>VB6 <c>DrawPlayerName</c>: player killers are bright red, others the rank colour.</summary>
    public static int PlayerNameColor(byte pk, byte access, bool isMember) => pk == 0 ? RankColor(access, isMember) : VbColors.BrightRed;

    /// <summary>VB6 <c>DrawNpcName</c>: the name's colour by behaviour.</summary>
    public static int NpcBehaviourColor(int behaviour) => behaviour switch
    {
        BehaviourAttackOnSight => VbColors.BrightRed,
        BehaviourAttackWhenAttacked => VbColors.Yellow,
        BehaviourGuard => VbColors.Grey,
        _ => VbColors.BrightGreen,
    };

    /// <summary>Hostile NPCs (attack on sight, when attacked, guards) show their level.</summary>
    public static bool IsHostileBehaviour(int behaviour) =>
        behaviour is BehaviourAttackOnSight or BehaviourAttackWhenAttacked or BehaviourGuard;

    /// <summary>
    /// VB6 <c>DrawNpcName</c>: the level's colour compared with ours. VB6 tested "+1 or more" before "+3" and "+5", so
    /// those two (dark yellow, bright red) never showed; that order is kept.
    /// </summary>
    public static int NpcLevelColor(int behaviour, int npcLevel, int myLevel)
    {
        if (!IsHostileBehaviour(behaviour))
        {
            return VbColors.White;
        }

        if (npcLevel <= myLevel - 5)
        {
            return VbColors.Grey;
        }

        if (npcLevel <= myLevel - 3)
        {
            return VbColors.Green;
        }

        if (npcLevel <= myLevel - 1)
        {
            return VbColors.Cyan;
        }

        return npcLevel >= myLevel + 1 ? VbColors.Yellow : VbColors.White;
    }

    /// <summary>VB6 <c>DrawPetName</c>: fighting pets are coloured by level compared with ours.</summary>
    public static int PetNameColor(int attackBehaviour, int petLevel, int myLevel)
    {
        if (attackBehaviour is not (PetAttackOnSight or PetGuard))
        {
            return VbColors.White;
        }

        if (petLevel <= myLevel - 3)
        {
            return VbColors.Grey;
        }

        if (petLevel <= myLevel - 2)
        {
            return VbColors.Green;
        }

        return petLevel > myLevel ? VbColors.Red : VbColors.White;
    }

    /// <summary>VB6 <c>DrawMapItem</c>: the name colour of an item on the ground by rarity.</summary>
    public static int RarityColor(int rarity) => rarity switch
    {
        1 => VbColors.Grey,
        3 => VbColors.Green,
        4 => VbColors.Yellow,
        5 => VbColors.Magenta,
        _ => VbColors.White,
    };

    /// <summary>
    /// VB6 <c>Engine_GetAngle</c>: the compass bearing in degrees (0/360 up, 90 right) from one point to another. VB6
    /// worked it out with the law of cosines against the point (centerX, 0), which is the same bearing.
    /// </summary>
    public static double Bearing(double centerX, double centerY, double targetX, double targetY)
    {
        if (centerY == targetY)
        {
            return centerX < targetX ? 90 : 270;
        }

        if (centerX == targetX)
        {
            return centerY > targetY ? 360 : 180;
        }

        var degrees = Math.Atan2(targetX - centerX, centerY - targetY) * 180 / Math.PI;
        return degrees < 0 ? degrees + 360 : degrees;
    }

    /// <summary>
    /// VB6 <c>WordWrap_Array</c>: splits text into lines no wider than <paramref name="maxWidth"/> pixels, preferring
    /// breaks at spaces, underscores and hyphens up to 12 characters back. VB6 dropped a last single character left
    /// after a break; it is kept here.
    /// </summary>
    public static List<string> WordWrap(string text, int maxWidth, Func<char, int> charWidth)
    {
        var lines = new List<string>();
        if (text.Length < 2)
        {
            lines.Add(text);
            return lines;
        }

        // 1-based positions, like VB6 Mid$.
        string Mid(int start, int length) =>
            start > text.Length || length <= 0 ? string.Empty : text.Substring(start - 1, Math.Min(length, text.Length - start + 1));

        var b = 1;
        var lastSpace = 1;
        var size = 0;
        for (var i = 1; i <= text.Length; i++)
        {
            if (text[i - 1] is ' ' or '_' or '-')
            {
                lastSpace = i;
            }

            size += charWidth(text[i - 1]);
            if (size > maxWidth)
            {
                if (i - lastSpace > 12)
                {
                    lines.Add(Mid(b, i - 1 - b).Trim());
                    b = i - 1;
                    size = 0;
                }
                else
                {
                    lines.Add(Mid(b, lastSpace - b).Trim());
                    b = lastSpace + 1;
                    size = 0;
                    foreach (var c in Mid(lastSpace, i - lastSpace))
                    {
                        size += charWidth(c);
                    }
                }
            }

            if (i == text.Length && b <= i)
            {
                lines.Add(Mid(b, i));
            }
        }

        return lines;
    }
}
