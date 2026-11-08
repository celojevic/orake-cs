using Orake.Client.Graphics;
using Orake.Client.Rendering;
using Orake.Common.Game;

namespace Orake.Tests;

/// <summary>
/// The renderer-independent rules of the MonoGame client's entity drawing, against the VB6 <c>ProcessMovement</c>,
/// <c>DrawPlayer</c>/<c>DrawNpc</c>, <c>SetBarWidth</c>, <c>DrawActionMsg</c> and name colour code.
/// </summary>
public sealed class ClientEntityRenderingTests
{
    [Fact]
    public void Movement_speeds_match_the_vb6_walk_timer()
    {
        Assert.Equal(4, EntityRules.PlayerStepPixels(MovementType.Walking));
        Assert.Equal(6, EntityRules.PlayerStepPixels(MovementType.Running));
        Assert.Equal(2, EntityRules.PlayerStepPixels(MovementType.Crawling));
        Assert.Equal(0, EntityRules.PlayerStepPixels(0));
        Assert.Equal(3, EntityRules.NpcStepPixels);
        Assert.Equal(4, EntityRules.PetStepPixels);
    }

    [Theory]
    [InlineData(MovementType.Walking, 8)]
    [InlineData(MovementType.Running, 6)]
    [InlineData(MovementType.Crawling, 16)]
    public void A_step_takes_a_tile_of_ticks_then_stops_and_swaps_the_step_frame(MovementType type, int ticks)
    {
        var anim = new SpriteAnimation();
        int x = -32, y = 0;
        var moving = type;
        for (var i = 1; i < ticks; i++)
        {
            Assert.False(EntityRules.Advance(Direction.Right, EntityRules.PlayerStepPixels(type), ref x, ref y, ref moving, anim));
            Assert.True(x < 0);
        }

        Assert.True(EntityRules.Advance(Direction.Right, EntityRules.PlayerStepPixels(type), ref x, ref y, ref moving, anim));
        Assert.Equal(0, x);
        Assert.Equal((MovementType)0, moving);
        Assert.Equal(1, anim.Step);

        // The next step uses the other foot.
        x = -32;
        moving = type;
        while (!EntityRules.Advance(Direction.Right, EntityRules.PlayerStepPixels(type), ref x, ref y, ref moving, anim))
        {
        }

        Assert.Equal(3, anim.Step);
    }

    [Fact]
    public void Walking_a_tile_takes_a_quarter_second()
    {
        Assert.Equal(250, 32 / EntityRules.PlayerStepPixels(MovementType.Walking) * EntityRules.WalkIntervalMs);
    }

    [Fact]
    public void Offsets_move_towards_zero_without_overshooting()
    {
        var anim = new SpriteAnimation();
        int x = 0, y = 5;
        var moving = MovementType.Running;
        Assert.True(EntityRules.Advance(Direction.Up, 6, ref x, ref y, ref moving, anim));
        Assert.Equal(0, y);

        x = 3;
        moving = MovementType.Walking;
        Assert.True(EntityRules.Advance(Direction.Left, 4, ref x, ref y, ref moving, anim));
        Assert.Equal(0, x);

        // Not moving: nothing happens.
        x = -32;
        moving = 0;
        Assert.False(EntityRules.Advance(Direction.Right, 4, ref x, ref y, ref moving, anim));
        Assert.Equal(-32, x);
    }

    [Theory]
    [InlineData(Direction.Right, -20, 0, 3)]
    [InlineData(Direction.Right, -8, 0, 0)]
    [InlineData(Direction.Left, 9, 0, 3)]
    [InlineData(Direction.Up, 0, 24, 3)]
    [InlineData(Direction.Down, 0, -4, 0)]
    [InlineData(Direction.Down, 0, -30, 3)]
    public void The_step_frame_shows_in_the_first_quarter_of_a_step(Direction dir, int xOffset, int yOffset, int expected)
    {
        Assert.Equal(expected, EntityRules.WalkFrame(dir, xOffset, yOffset, 3));
    }

    [Fact]
    public void Frames_come_from_an_eight_by_four_sheet()
    {
        // 256x192: 32x48 frames; rows down, left, right, up.
        Assert.Equal(new SpriteFrame(32, 144, 32, 48), EntityRules.Frame(256, 192, Direction.Up, 1, false, 0, 4));
        Assert.Equal(new SpriteFrame(0, 48, 32, 48), EntityRules.Frame(256, 192, Direction.Left, 0, false, 0, 4));
        Assert.Equal(new SpriteFrame(96, 96, 32, 48), EntityRules.Frame(256, 192, Direction.Right, 3, false, 0, 4));

        // Player attack frames start half way across, NPC and pet ones a quarter across.
        Assert.Equal(new SpriteFrame(192, 0, 32, 48), EntityRules.Frame(256, 192, Direction.Down, 0, true, 2, 4));
        Assert.Equal(new SpriteFrame(64, 0, 32, 48), EntityRules.Frame(256, 192, Direction.Down, 0, true, 0, 2));
    }

    [Fact]
    public void Attack_frames_cycle_on_their_timer()
    {
        var anim = new SpriteAnimation();
        var frames = new List<int>();
        for (var now = 1L; now <= 5 * 126; now += 126)
        {
            frames.Add(EntityRules.SlashFrame(anim, now, 3, 125));
        }

        Assert.Equal([1, 2, 3, 0, 1], frames);

        // NPCs and pets cycle 0-5.
        var npc = new SpriteAnimation { SlashAnim = 4 };
        Assert.Equal(5, EntityRules.SlashFrame(npc, 1, 5, 90));
        Assert.Equal(5, EntityRules.SlashFrame(npc, 50, 5, 90));
        Assert.Equal(0, EntityRules.SlashFrame(npc, 92, 5, 90));
    }

    [Fact]
    public void Animated_sprites_toggle_their_idle_frame_every_100_ms()
    {
        var anim = new SpriteAnimation();
        Assert.Equal(1, EntityRules.IdleFrame(anim, 1000));
        Assert.Equal(1, EntityRules.IdleFrame(anim, 1099));
        Assert.Equal(0, EntityRules.IdleFrame(anim, 1100));
        Assert.True(EntityRules.IsAnimated(28));
        Assert.False(EntityRules.IsAnimated(1));
        Assert.False(EntityRules.HasShadow(31));
        Assert.True(EntityRules.HasShadow(1));
    }

    [Fact]
    public void Elastic_bars_move_a_tenth_of_the_way_at_least_a_pixel()
    {
        Assert.Equal(10, EntityRules.SetBarWidth(100, 0));
        Assert.Equal(90, EntityRules.SetBarWidth(0, 100));
        Assert.Equal(51, EntityRules.SetBarWidth(52, 50));
        Assert.Equal(49, EntityRules.SetBarWidth(48, 50));
        Assert.Equal(50, EntityRules.SetBarWidth(50, 50));
    }

    [Fact]
    public void Player_names_are_coloured_by_rank_and_player_killers_red()
    {
        Assert.Equal(VbColors.White, EntityRules.PlayerNameColor(0, 0, false));
        Assert.Equal(VbColors.Cyan, EntityRules.PlayerNameColor(0, 0, true));
        Assert.Equal(VbColors.Magenta, EntityRules.PlayerNameColor(0, 1, false));
        Assert.Equal(VbColors.Green, EntityRules.PlayerNameColor(0, 2, false));
        Assert.Equal(VbColors.Orange, EntityRules.PlayerNameColor(0, 3, false));
        Assert.Equal(VbColors.Yellow, EntityRules.PlayerNameColor(0, 4, false));
        Assert.Equal(VbColors.BrightRed, EntityRules.PlayerNameColor(1, 4, true));
    }

    [Fact]
    public void Npc_names_are_coloured_by_behaviour_and_levels_against_ours()
    {
        Assert.Equal(VbColors.BrightRed, EntityRules.NpcBehaviourColor(EntityRules.BehaviourAttackOnSight));
        Assert.Equal(VbColors.Yellow, EntityRules.NpcBehaviourColor(EntityRules.BehaviourAttackWhenAttacked));
        Assert.Equal(VbColors.Grey, EntityRules.NpcBehaviourColor(EntityRules.BehaviourGuard));
        Assert.Equal(VbColors.BrightGreen, EntityRules.NpcBehaviourColor(EntityRules.BehaviourShopkeeper));

        Assert.Equal(VbColors.Grey, EntityRules.NpcLevelColor(0, 5, 10));
        Assert.Equal(VbColors.Green, EntityRules.NpcLevelColor(0, 7, 10));
        Assert.Equal(VbColors.Cyan, EntityRules.NpcLevelColor(0, 9, 10));
        Assert.Equal(VbColors.White, EntityRules.NpcLevelColor(0, 10, 10));
        Assert.Equal(VbColors.Yellow, EntityRules.NpcLevelColor(0, 30, 10));
        Assert.Equal(VbColors.White, EntityRules.NpcLevelColor(EntityRules.BehaviourFriendly, 30, 10));

        Assert.Equal(VbColors.Red, EntityRules.PetNameColor(EntityRules.PetAttackOnSight, 11, 10));
        Assert.Equal(VbColors.Grey, EntityRules.PetNameColor(EntityRules.PetGuard, 7, 10));
        Assert.Equal(VbColors.White, EntityRules.PetNameColor(0, 99, 10));
        Assert.Equal(VbColors.Magenta, EntityRules.RarityColor(5));
    }

    [Fact]
    public void Static_action_messages_last_a_second_and_a_half()
    {
        var messages = new ActionMessages(new Random(1));
        messages.Create("Miss", VbColors.White, ActionMessageType.Static, 320, 160, 10_000);
        Assert.Equal(1, messages.Index);

        var frame = messages.Step(1, 11_000, 800, s => s.Length * 8);
        Assert.NotNull(frame);
        Assert.Equal(320 + 16 - 16, frame.Value.X);
        Assert.Equal(160 - 16 - 2, frame.Value.Y);
        Assert.True(frame.Value.OnMap);

        Assert.Null(messages.Step(1, 11_500, 800, s => s.Length * 8));
        Assert.False(messages.Slots[1].IsUsed);
    }

    [Fact]
    public void Scrolling_action_messages_rise_and_fade_out_per_frame()
    {
        var messages = new ActionMessages(new Random(1));
        messages.Create("-10", VbColors.BrightRed, ActionMessageType.Scroll, 320, 160, 10_000);
        var first = messages.Step(1, 10_001, 800, _ => 0)!.Value;
        var second = messages.Step(1, 10_002, 800, _ => 0)!.Value;
        Assert.True(second.Y <= first.Y);
        Assert.Equal(250, first.Alpha);
        Assert.Equal(245, second.Alpha);

        // 255 / 5 = 51 frames in all.
        var frames = 2;
        while (messages.Step(1, 10_003, 800, _ => 0) is not null)
        {
            frames++;
        }

        Assert.Equal(50, frames);
        Assert.False(messages.Slots[1].IsUsed);
    }

    [Fact]
    public void Only_one_screen_message_shows_and_the_ring_wraps()
    {
        var messages = new ActionMessages(new Random(1));
        messages.Create("first", VbColors.White, ActionMessageType.Screen, 0, 0, 1000);
        messages.Create("second", VbColors.White, ActionMessageType.Screen, 0, 0, 1000);
        var frame = messages.Step(1, 1001, 800, _ => 0)!.Value;
        Assert.Equal(2, frame.Slot);
        Assert.False(frame.OnMap);
        Assert.Equal(400 - 24, frame.X);
        Assert.Equal(425, frame.Y);
        Assert.False(messages.Slots[1].IsUsed);

        for (var i = 0; i < ActionMessages.Size; i++)
        {
            messages.Create("x", 0, ActionMessageType.Static, 0, 0, 1000);
        }

        Assert.InRange(messages.Index, 1, ActionMessages.Size - 1);
    }

    [Theory]
    [InlineData(0, 0, 10, 0, 90)]
    [InlineData(0, 0, -10, 0, 270)]
    [InlineData(0, 10, 0, 0, 360)]
    [InlineData(0, 0, 0, 10, 180)]
    [InlineData(0, 0, 10, 10, 135)]
    [InlineData(10, 10, 0, 0, 315)]
    public void Projectile_bearing_is_clockwise_from_up(int cx, int cy, int tx, int ty, double expected)
    {
        Assert.Equal(expected, EntityRules.Bearing(cx, cy, tx, ty), 6);
    }

    [Fact]
    public void Chat_bubble_text_wraps_at_spaces()
    {
        var lines = EntityRules.WordWrap("hello there friend of mine", 80, _ => 8);
        Assert.All(lines, l => Assert.True(l.Length * 8 <= 80, l));
        Assert.Equal("hello there friend of mine", string.Join(" ", lines));

        Assert.Equal(["hi"], EntityRules.WordWrap("hi", 200, _ => 8));
        Assert.Equal(["x"], EntityRules.WordWrap("x", 200, _ => 8));
    }
}
