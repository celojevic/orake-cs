using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Orake.Client.Core;
using Orake.Client.Core.Features;
using Orake.Client.Core.State;
using Orake.Client.Input;
using Orake.Client.Ui;
using Orake.Client.Ui.Windows;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;

namespace Orake.Tests;

/// <summary>
/// The MonoGame client's HUD logic without a window: the VB6 <c>InitialiseGUI</c> layout, chat wrapping and scrolling,
/// the chat command parser (checked on the wire), movement and attack rules, and key bindings.
/// </summary>
public sealed class ClientHudTests
{
    // ---- GuiLayout (VB6 InitialiseGUI) ----

    [Fact]
    public void LayoutMatchesVb6At800x600()
    {
        var layout = new GuiLayout(800, 600);
        AssertWindow(layout, GuiWindowId.Chat, 0, 453, 457, 147, true);
        AssertWindow(layout, GuiWindowId.Hotbar, 305, 13, 495, 36, true);
        AssertWindow(layout, GuiWindowId.Menu, 474, 552, 326, 48, true);
        AssertWindow(layout, GuiWindowId.Bars, 0, 0, 800, 80, true);
        AssertWindow(layout, GuiWindowId.Inventory, 549, 350, 251, 202, false);
        AssertWindow(layout, GuiWindowId.QuestLog, 549, 350, 251, 202, false);
        AssertWindow(layout, GuiWindowId.Party, 660, 60, 140, 202, false);
        AssertWindow(layout, GuiWindowId.Shop, 274, 142, 252, 317, false); // 300 - 158.5 rounds to even
        AssertWindow(layout, GuiWindowId.Bank, 88, 108, 480, 384, false); // moved left of the inventory
        AssertWindow(layout, GuiWindowId.Trade, 160, 108, 480, 384, false);
        AssertWindow(layout, GuiWindowId.Currency, 0, 453, 457, 147, false);
        AssertWindow(layout, GuiWindowId.Market, 274, 45, 252, 317, false);
        AssertWindow(layout, GuiWindowId.MarketList, 102, 78, 596, 444, false);
        AssertWindow(layout, GuiWindowId.MarketTrade, 32, 167, 486, 266, false); // overlaps the inventory: x = 32
        AssertWindow(layout, GuiWindowId.TipsAndTricks, 0, 0, 800, 600, false);
        AssertWindow(layout, GuiWindowId.NewClass, 196, 202, 408, 196, false);
    }

    [Fact]
    public void LayoutFollowsTheScreenSize()
    {
        var layout = new GuiLayout(1024, 768);
        AssertWindow(layout, GuiWindowId.Chat, 0, 621, 457, 147, true);
        AssertWindow(layout, GuiWindowId.Menu, 698, 720, 326, 48, true);
        AssertWindow(layout, GuiWindowId.Inventory, 773, 518, 251, 202, false);
        AssertWindow(layout, GuiWindowId.Bank, 272, 192, 480, 384, false); // fits beside the inventory
        Assert.Equal(1024 - (12 * 41), layout.HotbarSlotX(1));
    }

    [Fact]
    public void ButtonTableMatchesVb6()
    {
        var layout = new GuiLayout(800, 600);
        AssertButton(layout, 1, 46, 6, 36, 36, 1);
        AssertButton(layout, 6, 246, 6, 36, 36, 6);
        AssertButton(layout, 9, 80, 42, 12, 11, 9); // VB6: 147 + ((I - 16) * 15)
        AssertButton(layout, 13, 165, 57, 12, 11, 9);
        AssertButton(layout, 21, 425, 15, 19, 19, 15);
        AssertButton(layout, 22, 425, 104, 19, 19, 16);
        AssertButton(layout, 25, 325, 443, 69, 31, 13); // trade window + (165, 335)
        AssertButton(layout, 44, 286, 6, 36, 36, 26);
        AssertButton(layout, 62, 187, 180, 12, 11, 9);
        AssertButton(layout, 74, 141, 220, 90, 22, 36);
        Assert.False(layout.Buttons[38].Visible);
        Assert.Equal(0, layout.Buttons[55].PicNum);
    }

    [Fact]
    public void ButtonsAndWindowsUseVb6InclusiveHitTests()
    {
        var layout = new GuiLayout(800, 600);
        var chat = layout[GuiWindowId.Chat];
        Assert.True(chat.Contains(457, 600));
        Assert.False(chat.Contains(458, 600));

        // menu button 1 sits at the screen's bottom right: (800 - 326 + 46, 600 - 48 + 6)
        Assert.Equal(new Microsoft.Xna.Framework.Point(520, 558), layout.MenuButtonPosition(1));
        Assert.Equal(1, layout.MenuButtonAt(520, 558));
        Assert.Equal(1, layout.MenuButtonAt(556, 594));
        Assert.Equal(0, layout.MenuButtonAt(557, 558));
        Assert.Equal(44, layout.MenuButtonAt(800 - 326 + 286 + 1, 560));
        Assert.Equal(0, layout.MenuButtonAt(800 - 326 + 6 + 1, 560)); // 38 (friends) is hidden

        // hotbar slots: 32x32 icons from x = 308, 41 apart, two pixels below the window top
        Assert.Equal(308, layout.HotbarSlotX(1));
        Assert.Equal(1, layout.HotbarSlotAt(308, 15));
        Assert.Equal(1, layout.HotbarSlotAt(340, 47));
        Assert.Equal(0, layout.HotbarSlotAt(341, 20));
        Assert.Equal(2, layout.HotbarSlotAt(349, 20));
        Assert.Equal(12, layout.HotbarSlotAt(308 + (11 * 41) + 5, 20));
        Assert.Equal(0, layout.HotbarSlotAt(320, 14));
    }

    [Fact]
    public void ResettingButtonsKeepsTheOptionToggles()
    {
        var layout = new GuiLayout();
        layout.Buttons[3].State = GuiButton.Clicked;
        layout.Buttons[18].State = GuiButton.Clicked;
        layout.Buttons[61].State = GuiButton.Clicked;
        layout.ResetClickedButtons();
        Assert.Equal(GuiButton.Normal, layout.Buttons[3].State);
        Assert.Equal(GuiButton.Clicked, layout.Buttons[18].State);
        Assert.Equal(GuiButton.Clicked, layout.Buttons[61].State);
    }

    // ---- ChatBuffer (VB6 AddText, ScrollChatBox, UpdateShowChatText) ----

    private static int SixPixels(string s) => s.Length * 6;

    [Fact]
    public void ChatLinesWrapAtTheLastSpaceAndNewestIsFirst()
    {
        var chat = new ChatBuffer(SixPixels);
        var words = string.Join(' ', Enumerable.Range(1, 30).Select(i => $"word{i:00}"));
        chat.Add(words, ChatColor.Yellow);

        // 416 pixels hold 69 characters; every line breaks after a whole word.
        Assert.Equal(3, chat.TotalLines);
        var lines = new[] { chat.Lines[3].Text, chat.Lines[2].Text, chat.Lines[1].Text };
        Assert.All(lines, l => Assert.True(l.Length * 6 <= ChatBuffer.ChatWidth, l));
        Assert.All(lines, l => Assert.StartsWith("word", l));
        Assert.Equal(words, string.Join(' ', lines));
        Assert.Equal(ChatColor.Yellow, chat.Lines[1].Color);

        chat.Add("newest", ChatColor.Red);
        Assert.Equal("newest", chat.Lines[1].Text);
        Assert.Equal(4, chat.TotalLines);
    }

    [Fact]
    public void ChatBreaksLongWordsAndKeepsShortMessages()
    {
        var chat = new ChatBuffer(SixPixels);
        var word = new string('a', 100);
        chat.Add(word, ChatColor.White);
        Assert.Equal(2, chat.TotalLines);
        Assert.Equal(68, chat.Lines[2].Text.Length); // VB6 broke one character before the overflow
        Assert.Equal(word, chat.Lines[2].Text + chat.Lines[1].Text);

        chat.Add("k", ChatColor.White); // VB6 lost one-character messages
        Assert.Equal("k", chat.Lines[1].Text);
        chat.Add("one\r\ntwo", ChatColor.White);
        Assert.Equal("one", chat.Lines[2].Text);
        Assert.Equal("two", chat.Lines[1].Text);
    }

    [Fact]
    public void ChatScrollsLikeVb6()
    {
        var chat = new ChatBuffer(SixPixels);
        for (var i = 1; i <= 5; i++)
        {
            chat.Add($"line {i}", ChatColor.White);
        }

        chat.ScrollBy(up: true);
        Assert.Equal(ChatBuffer.VisibleLines, chat.Scroll); // fewer than 8 lines: no scrolling

        // The bottom line is the newest, 14 pixels apart, 110 pixels below the box top (44 + 7 * 14 - 32).
        var visible = chat.VisibleWithOffsets().ToList();
        Assert.Equal(5, visible.Count);
        Assert.Equal(("line 5", 110), (visible[^1].Line.Text, visible[^1].Y));
        Assert.Equal(("line 1", 110 - (4 * 14)), (visible[0].Line.Text, visible[0].Y));

        for (var i = 6; i <= 20; i++)
        {
            chat.Add($"line {i}", ChatColor.White);
        }

        chat.ScrollBy(up: true);
        chat.ScrollBy(up: true);
        Assert.Equal(10, chat.Scroll);
        Assert.Equal("line 18", chat.VisibleWithOffsets().Last().Line.Text);

        // While scrolled up a new line keeps the same lines in view.
        chat.Add("line 21", ChatColor.White);
        Assert.Equal(11, chat.Scroll);
        Assert.Equal("line 18", chat.VisibleWithOffsets().Last().Line.Text);

        for (var i = 0; i < 50; i++)
        {
            chat.ScrollBy(up: true);
        }

        Assert.Equal(21, chat.Scroll); // up to the total line count
        for (var i = 0; i < 50; i++)
        {
            chat.ScrollBy(up: false);
        }

        Assert.Equal(8, chat.Scroll);
    }

    [Fact]
    public void ChatInputShowsTheEndThatFits()
    {
        var typed = new string('x', 100);
        Assert.Equal("short", ChatBuffer.VisibleInput("short", 457, SixPixels));

        // 457 - 52 = 405 pixels; VB6 kept the character that crossed the limit (68 * 6 = 408).
        Assert.Equal(68, ChatBuffer.VisibleInput(typed, 457, SixPixels).Length);
    }

    [Fact]
    public void DescriptionsWrapLikeVb6WordWrap()
    {
        var text = string.Join(' ', Enumerable.Repeat("lorem", 12));
        var wrapped = ChatBuffer.WordWrap(text, 170, SixPixels);
        var lines = wrapped.Split("\r\n");
        Assert.True(lines.Length > 1);
        Assert.All(lines, l => Assert.True(l.Length * 6 <= 170, l));
        Assert.Equal(text, string.Join(' ', lines));
        Assert.Equal("nospaces", ChatBuffer.WordWrap("nospaces", 10, SixPixels));
    }

    // ---- ChatCommands (VB6 HandleKeyPresses), checked on the wire ----

    [Fact]
    public async Task ChatLinesAndCommandsSendTheVb6Packets()
    {
        await using var wire = await PacketSniffer.StartAsync();
        var client = wire.Client;
        var commands = new ChatCommands(client);
        var battle = new List<string>();
        commands.BattleMessage += (text, _) => battle.Add(text);

        commands.Submit("hello map");
        var p = await wire.NextAsync();
        Assert.Equal(ClientPacket.SayMsg, p.Id);
        Assert.Equal("hello map", p.Reader.ReadString());

        commands.Submit("'to everyone");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.BroadcastMsg, p.Id);
        Assert.Equal("to everyone", p.Reader.ReadString());

        commands.Submit("/w bob hello there");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.PlayerMsg, p.Id);
        Assert.Equal("bob", p.Reader.ReadString());
        Assert.Equal("hello there", p.Reader.ReadString());

        commands.Submit("/w bob");
        Assert.Equal("Usage: /w (player name) (message)", battle[^1]);

        commands.Submit("/p party time");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.PartyChatMsg, p.Id);

        commands.Submit(";guild talk");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.SayGuild, p.Id);
        Assert.Equal("guild talk", p.Reader.ReadString());

        commands.Submit("-waves");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.EmoteMsg, p.Id);

        commands.SwitchChannel(ChatChannel.Broadcast);
        Assert.Equal("Chat channel: Broadcast", client.State.Chat.Lines[^1].Text);
        commands.Submit("loud");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.BroadcastMsg, p.Id);

        commands.Submit("/who");
        Assert.Equal(ClientPacket.WhosOnline, (await wire.NextAsync()).Id);

        commands.Submit("/guild invite bob");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.GuildCommand, p.Id);
        Assert.Equal((short)GuildCommandType.Invite, p.Reader.ReadInt16());
        Assert.Equal("bob", p.Reader.ReadString());

        commands.Submit("/hs att");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.GetHighscore, p.Id);
        Assert.Equal("Attack", p.Reader.ReadString());

        commands.Submit("/addblock John Smith");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.AddBlock, p.Id);
        Assert.Equal("John Smith", p.Reader.ReadString());

        // Staff commands need the access level; the reason is the rest of the line.
        commands.Submit("/kick bob");
        commands.Submit("/nonsense");
        Assert.Equal("Not a valid command!", battle[^1]);
        client.State.Players[1].Access = (byte)AccessLevel.Mapper;
        commands.Submit("/kick bob spamming chat");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.KickPlayer, p.Id);
        Assert.Equal("bob", p.Reader.ReadString());
        Assert.Equal("spamming chat", p.Reader.ReadString());

        commands.Submit("/warpto 999");
        Assert.Equal("Invalid map number.", battle[^1]);
        commands.Submit("/warpto 5");
        p = await wire.NextAsync();
        Assert.Equal(ClientPacket.WarpTo, p.Id);
        Assert.Equal(5, p.Reader.ReadInt32());

        commands.RollDice = () => 42;
        commands.Submit("/roll");
        Assert.Equal("is rolling the Dice!", (await wire.NextAsync()).Reader.ReadString());
        Assert.Equal("...", (await wire.NextAsync()).Reader.ReadString());
        Assert.Equal("42", (await wire.NextAsync()).Reader.ReadString());

        commands.Submit("/fps");
        Assert.True(commands.ShowFps);
        Assert.False(wire.HasMore);
    }

    [Fact]
    public void HighscoreNamesMatchVb6()
    {
        Assert.Equal("Woodcutting", ChatCommands.HighscoreName("wood"));
        Assert.Equal("Total Stats", ChatCommands.HighscoreName("tot"));
        Assert.Equal("Combat Level", ChatCommands.HighscoreName("combat level"));
    }

    // ---- MovementRules (VB6 CanMove, CheckDirection, CheckAttack) ----

    private static ClientState WorldState(byte moral = (byte)MapMoral.None)
    {
        var state = new ClientState { MyIndex = 1, MapNumber = 7 };
        var map = new MapDefinition { MaxX = 9, MaxY = 9, Moral = moral };
        map.Tiles = new MapTile[10, 10];
        for (var x = 0; x <= 9; x++)
        {
            for (var y = 0; y <= 9; y++)
            {
                map.Tiles[x, y] = new MapTile();
            }
        }

        state.Map = map;
        var me = state.Players[1];
        me.Name = "me";
        me.Map = 7;
        me.Level = 20;
        me.X = 5;
        me.Y = 5;
        me.Dir = Direction.Down;
        return state;
    }

    [Fact]
    public void StepsAreBlockedByTilesAndDirectionBlocks()
    {
        var state = WorldState();
        Assert.Equal(new StepCheck(true, false, false), MovementRules.CheckStep(state, Direction.Up, false));
        Assert.Equal(Direction.Up, state.Me!.Dir);

        state.Map.Tiles[5, 4].Type = (byte)TileType.Blocked;
        state.Me.Dir = Direction.Down;
        Assert.Equal(new StepCheck(false, true, false), MovementRules.CheckStep(state, Direction.Up, false)); // turned: send the direction
        Assert.Equal(new StepCheck(false, false, false), MovementRules.CheckStep(state, Direction.Up, false)); // already facing it

        // the direction block on our own tile: bit (direction + 1)
        state.Map.Tiles[5, 5].DirBlock = 1 << ((int)Direction.Left + 1);
        Assert.False(MovementRules.CheckStep(state, Direction.Left, false).CanMove);
        Assert.True(MovementRules.CheckStep(state, Direction.Right, false).CanMove);

        state.Map.Tiles[5, 6].Type = (byte)TileType.Resource;
        Assert.False(MovementRules.CheckStep(state, Direction.Down, false).CanMove);

        // a skill door needs the stat level
        state.Map.Tiles[5, 6] = new MapTile { Type = (byte)TileType.SkillDoor, Data1 = (int)Stat.Mining, Data2 = 10 };
        Assert.False(MovementRules.CheckStep(state, Direction.Down, false).CanMove);
        state.Me.Stats[(int)Stat.Mining] = 10;
        Assert.True(MovementRules.CheckStep(state, Direction.Down, false).CanMove);

        // a closed event, unless it can be walked through or we opened it
        state.Map.Tiles[5, 6] = new MapTile { Type = (byte)TileType.Event, Data1 = 3 };
        Assert.False(MovementRules.CheckStep(state, Direction.Down, false).CanMove);
        state.Items.EventOpen[3] = 1;
        Assert.True(MovementRules.CheckStep(state, Direction.Down, false).CanMove);

        // a threshold never blocks
        var crossed = 0;
        state.Map.Tiles[5, 6] = new MapTile { Type = (byte)TileType.Threshold };
        Assert.True(MovementRules.CheckStep(state, Direction.Down, false, () => crossed++).CanMove);
        Assert.Equal(1, crossed);
    }

    [Fact]
    public void MapEdgesAskForTheNextMapOnlyWhenThereIsOne()
    {
        var state = WorldState();
        var me = state.Me!;
        me.Y = 0;
        Assert.Equal(new StepCheck(false, false, false), MovementRules.CheckStep(state, Direction.Up, false));

        // with a map above, the edge is one tile in (VB6 IsEdge)
        state.Map.Up = 12;
        me.Y = 1;
        Assert.Equal(new StepCheck(false, false, true), MovementRules.CheckStep(state, Direction.Up, false));
        me.Y = 2;
        Assert.True(MovementRules.CheckStep(state, Direction.Up, false).CanMove);

        me.X = 9;
        state.Map.Right = 3;
        Assert.True(MovementRules.CheckStep(state, Direction.Right, false).RequestNewMap);
        me.X = 8;
        Assert.True(MovementRules.CheckStep(state, Direction.Right, false).RequestNewMap);
        state.Map.Right = 0;
        Assert.True(MovementRules.CheckStep(state, Direction.Right, false).CanMove);
    }

    [Fact]
    public void NpcsAndPlayersInTheWayBlock()
    {
        var state = WorldState();
        state.Npcs[4].TailleFX = 1;
        state.Npcs[4].TailleFY = 1;
        var npc = state.MapNpcs[1];
        npc.Num = 4;
        npc.X = 5;
        npc.Y = 4;
        state.MapNpcs.UpdateHighIndex();
        Assert.False(MovementRules.CheckStep(state, Direction.Up, false).CanMove);

        // standing inside an NPC lets us walk out
        npc.Y = 5;
        Assert.True(MovementRules.CheckStep(state, Direction.Up, false).CanMove);

        // a 3x3 NPC two tiles up covers the tile in front (VB6: within half its size), one three tiles up doesn't
        state.Npcs[4].TailleFX = 3;
        state.Npcs[4].TailleFY = 3;
        npc.X = 6;
        npc.Y = 2;
        npc.Dir = Direction.Down;
        Assert.True(MovementRules.CheckStep(state, Direction.Up, false).CanMove);
        npc.Y = 3;
        npc.Dir = Direction.Down;
        Assert.False(MovementRules.CheckStep(state, Direction.Up, false).CanMove);
        npc.Num = 0;

        var other = state.Players[2];
        other.Name = "other";
        other.Map = 7;
        other.Level = 25;
        other.X = 5;
        other.Y = 4;
        Assert.False(MovementRules.CheckStep(state, Direction.Up, false).CanMove);
        Assert.True(MovementRules.CheckStep(state, Direction.Up, walkThroughPlayers: true).CanMove);
        other.Level = 40; // beyond the PvP level range
        Assert.True(MovementRules.CheckStep(state, Direction.Up, false).CanMove);
        other.Level = 25;
        other.Invisible = true;
        Assert.True(MovementRules.CheckStep(state, Direction.Up, false).CanMove);
        other.Invisible = false;
        state.Map.Moral = (byte)MapMoral.Safe;
        Assert.True(MovementRules.CheckStep(state, Direction.Up, false).CanMove);
    }

    [Fact]
    public void OnePressAttackStopsWithNothingToHit()
    {
        var state = WorldState();
        var me = state.Me!;
        me.Dir = Direction.Up;
        Assert.True(MovementRules.ShouldStopAutoAttack(state)); // nothing in front, no target

        var npc = state.MapNpcs[2];
        npc.Num = 9;
        npc.X = 5;
        npc.Y = 4;
        Assert.Equal(2, MovementRules.NpcInFront(state, me));
        Assert.False(MovementRules.ShouldStopAutoAttack(state));
        state.Npcs[9].Behaviour = MovementRules.BehaviourShopkeeper;
        Assert.True(MovementRules.ShouldStopAutoAttack(state));

        state.Npcs[9].Behaviour = 0;
        state.Combat.Target = 2;
        state.Combat.TargetType = TargetType.Npc;
        Assert.False(MovementRules.ShouldStopAutoAttack(state));
        state.Npcs[9].StatReq[(int)Stat.Slayer] = 5; // a slayer requirement we don't meet
        Assert.True(MovementRules.ShouldStopAutoAttack(state));
    }

    [Fact]
    public void TargetKeyPicksTheNearestPlayerOutsideTheParty()
    {
        var state = WorldState();
        Assert.Equal(0, WorldInput.NearestPlayer(state));
        foreach (var (slot, x, y) in new[] { (2, 5, 9), (3, 6, 6), (4, 5, 6) })
        {
            var p = state.Players[slot];
            p.Name = "p" + slot;
            p.Map = 7;
            p.X = x;
            p.Y = y;
        }

        // VB6 rounded the diagonal's 1.41 to 1, so slot 3 is found first at range 1.
        Assert.Equal(3, WorldInput.NearestPlayer(state));
        state.Party.Members[1] = 3;
        Assert.Equal(4, WorldInput.NearestPlayer(state));
        state.Party.Members[2] = 4;
        Assert.Equal(2, WorldInput.NearestPlayer(state));
        Assert.True(MovementRules.IsInRange(1, 5, 5, 6, 6)); // VB6 rounded the distance
        Assert.False(MovementRules.IsInRange(1, 5, 5, 7, 6));
    }

    // ---- KeyBindings (VB6 modKeybinds) ----

    [Fact]
    public void DefaultKeyBindingsMatchVb6()
    {
        var keys = new KeyBindings();
        Assert.Equal(new int[] { 'W', KeyBindings.VkUp }, keys.MoveUpKey[1..]);
        Assert.Equal(new int[] { KeyBindings.VkControl, 'F' }, keys.AttackKey[1..]);
        Assert.Equal('1', keys.HotbarKey[1]);
        Assert.Equal('0', keys.HotbarKey[10]);
        Assert.Equal(KeyBindings.VkMinus, keys.HotbarKey[11]);
        Assert.Equal(KeyBindings.VkReturn, keys.ChatOnKey[1]);
        Assert.Equal(KeyBindings.VkF1 + 4, keys.GuildChatKey[1]);
        Assert.Equal(new[] { "Shift", "Alt" }, keys.WikiKey[1..].Select(KeyBindings.ToDisplay));
        Assert.Equal("-", KeyBindings.ToDisplay(keys.HotbarKey[11]));
        Assert.Equal("F1", KeyBindings.ToDisplay(112));
        Assert.Equal("Q", KeyBindings.ToDisplay('Q'));
        Assert.Equal(116, KeyBindings.FromDisplay("F5"));
        Assert.Equal('Q', KeyBindings.FromDisplay("q"));
        Assert.Equal(KeyBindings.VkBackslash, KeyBindings.FromDisplay("|"));
        Assert.Equal(
            new[] { Microsoft.Xna.Framework.Input.Keys.LeftShift, Microsoft.Xna.Framework.Input.Keys.RightShift },
            KeyBindings.ToKeys(KeyBindings.VkShift));
        Assert.Equal(new[] { Microsoft.Xna.Framework.Input.Keys.OemMinus }, KeyBindings.ToKeys(KeyBindings.VkMinus));
    }

    [Fact]
    public void KeyBindingsPersistInVb6IniFormat()
    {
        var folder = Path.Combine(Path.GetTempPath(), "orake-keybinds-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, "keybinds.ini");
        try
        {
            var created = KeyBindings.LoadOrCreate(path);
            Assert.True(File.Exists(path));
            Assert.Contains("Move Up Key 1=87", File.ReadAllLines(path));

            created.MoveUpKey[2] = 'K';
            created.HotbarKey[12] = 'Z';
            created.Save(path);
            var loaded = KeyBindings.LoadOrCreate(path);
            Assert.Equal('K', loaded.MoveUpKey[2]);
            Assert.Equal('Z', loaded.HotbarKey[12]);
            Assert.Equal('W', loaded.MoveUpKey[1]);

            // A VB6 file: str$() put a space before each number; missing keys keep their defaults.
            File.WriteAllLines(path, ["[Keybinds]", "Attack/Interact Key 1= 70", "Screenshot Key 2= 0", "bad line"]);
            var vb6 = KeyBindings.LoadOrCreate(path);
            Assert.Equal('F', vb6.AttackKey[1]);
            Assert.Equal('F', vb6.AttackKey[2]);
            Assert.Equal('S', vb6.MoveDownKey[1]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ---- small helpers ported from VB6 ----

    [Fact]
    public void BarsAndFormattingHelpersMatchVb6()
    {
        Assert.Equal(171, BarsWindow.TargetWidth(350, 350));
        Assert.Equal(86, BarsWindow.TargetWidth(50, 100)); // 85.5 rounds to even
        Assert.Equal(0, BarsWindow.TargetWidth(10, 0));
        Assert.Equal(17, BarsWindow.Ease(171, 0)); // 10% of the gap
        Assert.Equal(1, BarsWindow.Ease(5, 0)); // at least a pixel
        Assert.Equal(160, BarsWindow.Ease(100, 167));
        Assert.Equal(100, BarsWindow.Ease(100, 100));
        Assert.Equal("01:01:01", BarsWindow.SecondsToTime(3661));
        Assert.Equal("9999", Tooltips.ConvertCurrency(9999));
        Assert.Equal("10k", Tooltips.ConvertCurrency(10_500));
        Assert.Equal("2m", Tooltips.ConvertCurrency(2_500_000));
        Assert.Equal("- MDef", Tooltips.BuffName(20));
        Assert.Equal("+ HP", Tooltips.BuffName(1));
        Assert.Equal("Cape", Tooltips.ItemTypeName(ItemType.Aura));
    }

    private static void AssertWindow(GuiLayout layout, GuiWindowId id, int x, int y, int width, int height, bool visible)
    {
        var w = layout[id];
        Assert.Equal((id, x, y, width, height, visible), (id, w.X, w.Y, w.Width, w.Height, w.Visible));
    }

    private static void AssertButton(GuiLayout layout, int index, int x, int y, int width, int height, int pic)
    {
        var b = layout.Buttons[index];
        Assert.Equal((index, x, y, width, height, pic), (index, b.X, b.Y, b.Width, b.Height, b.PicNum));
    }

    /// <summary>A loopback "server" that records the packets a <see cref="GameClient"/> sends.</summary>
    private sealed class PacketSniffer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly ConcurrentQueue<byte[]> _packets = new();
        private readonly SemaphoreSlim _arrived = new(0);
        private readonly CancellationTokenSource _stop = new();
        private PacketConnection? _connection;

        private PacketSniffer(TcpListener listener, GameClient client)
        {
            _listener = listener;
            Client = client;
        }

        public GameClient Client { get; }

        public bool HasMore => !_packets.IsEmpty;

        public static async Task<PacketSniffer> StartAsync()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var client = new GameClient();
            client.State.MyIndex = 1;
            client.State.Players[1].Name = "me";
            var sniffer = new PacketSniffer(listener, client);
            var accept = listener.AcceptSocketAsync();
            await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
            var socket = await accept.WaitAsync(TimeSpan.FromSeconds(5));
            sniffer._connection = new PacketConnection(0, socket);
            _ = sniffer._connection.ReceiveLoopAsync(
                payload =>
                {
                    sniffer._packets.Enqueue(payload);
                    sniffer._arrived.Release();
                    return ValueTask.CompletedTask;
                },
                sniffer._stop.Token);
            return sniffer;
        }

        public async Task<(ClientPacket Id, PacketReader Reader)> NextAsync()
        {
            Assert.True(await _arrived.WaitAsync(TimeSpan.FromSeconds(5)), "No packet arrived.");
            Assert.True(_packets.TryDequeue(out var payload));
            var reader = new PacketReader(payload);
            return ((ClientPacket)reader.ReadInt32(), reader);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _stop.CancelAsync();
            _connection?.Dispose();
            _listener.Stop();
            _stop.Dispose();
            _arrived.Dispose();
        }
    }
}
