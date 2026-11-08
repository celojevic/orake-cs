using Microsoft.Xna.Framework;
using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Client.Ui;
using Orake.Client.Ui.Windows;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Tests;

/// <summary>
/// The MonoGame client's NPC, event and social windows without a renderer: shop, bank and trade slot hit tests, the
/// trade texts, event menu choice hit tests, the quest log list and pages, the tracked-quest text and banner fade,
/// the friends list, guild scrolling and pet slots.
/// </summary>
public sealed class ClientWindowsW2Tests
{
    private static readonly GuiLayout Layout = new(800, 600);

    // ---- Shop (VB6 IsShopItem) ----

    [Fact]
    public void ShopSlotsAreFiveColumnsAndOnlyItemsCount()
    {
        var shop = Layout[GuiWindowId.Shop]; // (274, 142)
        Assert.Equal(new Point(312, 166), ShopWindow.SlotPosition(shop, 1));
        Assert.Equal(new Point(347, 166), ShopWindow.SlotPosition(shop, 2));
        Assert.Equal(new Point(312, 201), ShopWindow.SlotPosition(shop, 6));

        var definition = new ShopDefinition();
        definition.Trades[1].Item = 5;
        definition.Trades[6].Item = 7;
        Assert.Equal(1, ShopWindow.SlotAt(shop, definition, 312, 166));
        Assert.Equal(1, ShopWindow.SlotAt(shop, definition, 344, 198)); // the far edge counts, as in VB6
        Assert.Equal(0, ShopWindow.SlotAt(shop, definition, 347, 166)); // slot 2 is empty
        Assert.Equal(6, ShopWindow.SlotAt(shop, definition, 320, 210));
        Assert.Equal(0, ShopWindow.SlotAt(shop, null, 312, 166));
    }

    // ---- Bank (VB6 IsBankItem, Bank_MouseUp boxes) ----

    [Fact]
    public void BankSlotsAreElevenColumnsAndEmptySlotsAreHitToo()
    {
        var bank = Layout[GuiWindowId.Bank]; // (88, 108)
        Assert.Equal(new Point(130, 146), BankWindow.SlotPosition(bank, 1));
        Assert.Equal(new Point(166, 146), BankWindow.SlotPosition(bank, 2));
        Assert.Equal(new Point(130, 181), BankWindow.SlotPosition(bank, 12));
        Assert.Equal(1, BankWindow.SlotAt(bank, 130, 146));
        Assert.Equal(12, BankWindow.SlotAt(bank, 140, 190));
        Assert.Equal(0, BankWindow.SlotAt(bank, 163, 146)); // the 4-pixel gap
        Assert.Equal(MaxBank, BankWindow.SlotAt(bank, BankWindow.SlotPosition(bank, MaxBank).X, BankWindow.SlotPosition(bank, MaxBank).Y));
    }

    [Fact]
    public void BankDepositAllAndTabStripBoxes()
    {
        var bank = Layout[GuiWindowId.Bank];
        Assert.True(BankWindow.InDepositAll(bank, bank.X + 350, bank.Y + 354, 60));
        Assert.True(BankWindow.InDepositAll(bank, bank.X + 427, bank.Y + 366, 60));
        Assert.False(BankWindow.InDepositAll(bank, bank.X + 428, bank.Y + 360, 60));
        Assert.True(BankWindow.InTabSwitch(bank, bank.X + 437, bank.Y + 240));
        Assert.False(BankWindow.InTabSwitch(bank, bank.X + 453, bank.Y + 200));
    }

    // ---- Trade ----

    [Fact]
    public void TradeSlotsFollowTheDrawnOffers()
    {
        var trade = Layout[GuiWindowId.Trade]; // (160, 108)
        Assert.Equal(new Point(160 + 29 + 12, 108 + 31 + 10), TradeWindow.SlotPosition(trade, 1, yours: true));
        Assert.Equal(new Point(160 + 257 + 12, 108 + 31 + 10 - 2), TradeWindow.SlotPosition(trade, 1, yours: false));
        Assert.Equal(new Point(160 + 29 + 12, 108 + 41 + 35), TradeWindow.SlotPosition(trade, 6, yours: true));

        var economy = new EconomyState();
        var items = new ItemState();
        items.Inventory[4].ItemNum = 9;
        economy.YourOffer[2] = new TradeOffer { InventorySlot = 4, Value = 1 };
        economy.TheirOffer[1] = new TheirTradeOffer { ItemNum = 3, Value = 50 };
        Assert.Equal(9, TradeWindow.OfferedItem(economy, items, 2, yours: true));
        Assert.Equal(0, TradeWindow.OfferedItem(economy, items, 1, yours: true));

        var mine = TradeWindow.SlotPosition(trade, 2, yours: true);
        Assert.Equal(2, TradeWindow.SlotAt(trade, economy, items, mine.X + 5, mine.Y + 5, yours: true));
        Assert.Equal(0, TradeWindow.SlotAt(trade, economy, items, mine.X + 5, mine.Y + 5, yours: false));
        var theirs = TradeWindow.SlotPosition(trade, 1, yours: false);
        Assert.Equal(1, TradeWindow.SlotAt(trade, economy, items, theirs.X, theirs.Y, yours: false));
    }

    [Fact]
    public void TradeShowsWorthAndStatusLikeVb6()
    {
        var economy = new EconomyState { YourWorth = 1500, TheirWorth = 0 };
        Assert.Equal(("Your worth: 1500", "Their worth: 0"), TradeWindow.WorthText(economy));
        Assert.Equal(string.Empty, TradeWindow.StatusText(TradeStatus.None));
        Assert.Equal("Other player has accepted.", TradeWindow.StatusText(TradeStatus.PartnerAccepted));
        Assert.Equal("Waiting for other player to accept.", TradeWindow.StatusText(TradeStatus.WaitingForPartner));
    }

    [Fact]
    public void StackAmountColours()
    {
        Assert.Equal(VbColors.White, ItemGrid.StackColour(999_999));
        Assert.Equal(VbColors.White, ItemGrid.StackColour(1_000_000));
        Assert.Equal(VbColors.Yellow, ItemGrid.StackColour(1_000_001));
        Assert.Equal(VbColors.BrightGreen, ItemGrid.StackColour(10_000_001));
    }

    // ---- Event chat (VB6 Chat_MouseDown/Chat_MouseUp) ----

    [Fact]
    public void EventMenuChoicesStackUpwardsAndSkipEmptyLines()
    {
        var chat = Layout[GuiWindowId.EventChat]; // (0, 453, 457 wide)
        static int Width(string text) => text.Length * 6;
        var menu = new SubEvent { Type = (int)EventCommand.Menu, Text = ["", "Well?", "Yes", "", "No"], Data = [0, 4, 0, 9] };

        // Choice 1 "[Yes]" is 30 wide: x from 228.5 - 15 = 213.5 (rounds to 214), y 453 + 115.
        Assert.Equal(1, EventChatWindow.MenuOptionAt(chat, menu, 214, 568, Width));
        Assert.Equal(1, EventChatWindow.MenuOptionAt(chat, menu, 244, 582, Width));
        Assert.Equal(0, EventChatWindow.MenuOptionAt(chat, menu, 213, 568, Width));

        // Choice 2 is empty; choice 3 "[No]" is two rows up (y 538), 24 wide from 216.
        Assert.Equal(0, EventChatWindow.MenuOptionAt(chat, menu, 220, 553, Width));
        Assert.Equal(3, EventChatWindow.MenuOptionAt(chat, menu, 216, 538, Width));

        var message = new SubEvent { Type = (int)EventCommand.Message, Text = ["", "Hello"] };
        Assert.Equal(0, EventChatWindow.MenuOptionAt(chat, message, 214, 568, Width));
        Assert.True(EventChatWindow.OnContinue(chat, 228, 553, Width)); // "[Continue]" 60 wide from 198/199, y 553
        Assert.False(EventChatWindow.OnContinue(chat, 228, 568, Width));
    }

    // ---- Quests ----

    [Fact]
    public void QuestLogListsInProgressThenCompletedThenNotStarted()
    {
        var quests = new QuestState();
        Name(quests, 1, "Rats");
        Name(quests, 2, "Wolves");
        Name(quests, 3, "Bandits");
        quests.Progress[2].Status = QuestState.Started;
        quests.Progress[3].Status = QuestState.CompletedButRepeatable;

        var list = QuestLogWindow.BuildList(quests);
        Assert.Equal(["Wolves [InProgress]", "Bandits [Completed!]", "Rats [NotStarted]"], list.Select(e => e.Text));
        Assert.Equal([2, 3, 1], list.Select(e => e.QuestNum));
    }

    [Fact]
    public void QuestLogPagesFillTheQuestDialogue()
    {
        var state = new ClientState();
        var quest = state.Quests.Definitions[5];
        quest.Name = "Rats";
        quest.QuestLog = "Clear the cellar.";
        quest.Speech[1] = "Help me!";
        quest.Tasks[1].TaskLog = "Kill rats";
        quest.Tasks[1].Speech = "Good, now the boss.";
        quest.Tasks[2].TaskLog = "Kill the rat king";
        quest.RequiredLevel = 3;
        quest.RequiredItem[1] = new InventorySlot { ItemNum = 1, Value = 2 };
        quest.RewardExp = 50;
        quest.ExpType = 4;
        quest.TipSpeech = "Bring a torch.";
        state.Items.Definitions[1].Name = "Cheese";
        state.Classes[1].Name = "Warrior";
        quest.RequiredClass[1] = 1;

        Assert.Null(QuestLogWindow.BuildPage(state, 5, 1)); // not started: only the tips
        Assert.Equal(new QuestLogPage("Tips", "Bring a torch.", false), QuestLogWindow.BuildPage(state, 5, 7));

        state.Quests.Progress[5] = new PlayerQuest { Status = QuestState.Started, ActualTask = 2 };
        Assert.Equal(new QuestLogPage("Actual Task [2]", "Kill the rat king", false), QuestLogWindow.BuildPage(state, 5, 1));
        Assert.Equal(new QuestLogPage("Last Speech", "Good, now the boss.", false), QuestLogWindow.BuildPage(state, 5, 2));
        Assert.Equal(new QuestLogPage("Quest Status", "Quest in Progress. Step 2.", true), QuestLogWindow.BuildPage(state, 5, 3));
        Assert.Equal(new QuestLogPage("Main Task", "Clear the cellar.", false), QuestLogWindow.BuildPage(state, 5, 4));
        Assert.Equal("Level: 3\r\nQuest:  None.\r\nRace: Warrior. \r\nItems: Cheese(2)", QuestLogWindow.BuildPage(state, 5, 5)!.Say);
        Assert.Equal("Magic EXP: 50\r\nItems:", QuestLogWindow.BuildPage(state, 5, 6)!.Say);

        state.Quests.Progress[5] = new PlayerQuest { Status = QuestState.Completed, ActualTask = 1 };
        Assert.Equal(".", QuestLogWindow.BuildPage(state, 5, 1)!.Say);
        Assert.Equal("Help me!", QuestLogWindow.BuildPage(state, 5, 2)!.Say);
        Assert.Equal(new QuestLogPage("Quest Status", "Completed", false), QuestLogWindow.BuildPage(state, 5, 3));
    }

    [Fact]
    public void QuestWikiLinksDropTheStatus()
    {
        Assert.Equal("https://orake.fandom.com/wiki/Rat_King", QuestLogWindow.WikiUrl(new QuestLogEntry(1, "Rat King [InProgress]")));
        Assert.Equal("https://orake.fandom.com/wiki/Slayer#Slayer_Quests", QuestLogWindow.WikiUrl(new QuestLogEntry(1, "(Task) Rats [Completed!]")));
    }

    [Fact]
    public void ListRowsFollowTheScroll()
    {
        var list = QuestLogWindow.ListBounds(Layout[GuiWindowId.QuestLog]);
        Assert.Equal(new Rectangle(559, 375, 231, 152), list);
        Assert.Equal(0, QuestLogWindow.RowAt(list, 15, 0, 5, 560, 375));
        Assert.Equal(3, QuestLogWindow.RowAt(list, 15, 2, 5, 560, 390));
        Assert.Equal(-1, QuestLogWindow.RowAt(list, 15, 0, 2, 560, 420)); // past the last row
        Assert.Equal(-1, QuestLogWindow.RowAt(list, 15, 0, 5, 500, 380));
    }

    [Fact]
    public void TrackedQuestTextFollowsTheTask()
    {
        var state = new ClientState();
        var quests = state.Quests;
        quests.Definitions[2].Name = "Rats";
        quests.Definitions[2].Tasks[1] = new QuestTask { Order = 1, Npc = 3, Amount = 5 };
        quests.Definitions[2].Tasks[2] = new QuestTask { Order = 4, Map = 7 };
        state.Npcs[3].Name = "Rat";
        quests.TrackQuest = 2;
        Assert.Null(Hud.TrackQuestText(state, "")); // not in progress

        quests.Progress[2] = new PlayerQuest { Status = QuestState.Started, ActualTask = 1, CurrentCount = 2 };
        var slay = Hud.TrackQuestText(state, "")!.Value;
        Assert.Equal([new TrackLine("Rats", VbColors.White), new TrackLine("Slay Rat", VbColors.Cyan), new TrackLine("2/5", VbColors.Cyan)], slay.Lines);
        Assert.Equal((1, 3), (slay.TrackType, slay.TrackIndex));

        quests.Progress[2].ActualTask = 2;
        var reach = Hud.TrackQuestText(state, "Dev Field")!.Value;
        Assert.Equal("Reach Dev Field", reach.Lines[1].Text);
        Assert.Equal((0, 0), (reach.TrackType, reach.TrackIndex));
    }

    [Fact]
    public void QuestCompleteBannerFadesAndRises()
    {
        Assert.Equal((255, 200), Hud.QuestImage(0));
        Assert.Equal((255, 200), Hud.QuestImage(19));
        Assert.Equal((249, 197), Hud.QuestImage(20));
        Assert.Equal((3, 74), Hud.QuestImage(42 * 20));
        Assert.Null(Hud.QuestImage(43 * 20)); // alpha reached 0
    }

    // ---- Friends, guild, pet ----

    [Fact]
    public void FriendsListShowsOnlineFriendsOrNoneOnline()
    {
        var social = new SocialState();
        Assert.Equal([FriendsWindow.NoFriendsOnline], FriendsWindow.BuildList(social));
        social.FriendCount = 2;
        Assert.Equal([FriendsWindow.NoFriendsOnline], FriendsWindow.BuildList(social)); // nobody online
        social.Friends[2] = "Bob [PvE 1]";
        Assert.Equal(["Bob [PvE 1]"], FriendsWindow.BuildList(social));
    }

    [Fact]
    public void GuildScrollsFiveMembersAtATime()
    {
        var guild = new Guild();
        for (var i = 1; i <= 7; i++)
        {
            guild.Members[i].UserName = "Member" + i;
        }

        Assert.Equal([(1, 1), (2, 2), (3, 3), (4, 4)], GuildWindow.ShownMembers(guild, 0)); // VB6 started at 0
        Assert.Equal(1, GuildWindow.ScrollStep(guild, 0, down: true));
        Assert.Equal([(3, 0), (4, 1), (5, 2), (6, 3), (7, 4)], GuildWindow.ShownMembers(guild, 3));
        Assert.Equal(7, GuildWindow.ScrollStep(guild, 6, down: true));
        Assert.Equal(7, GuildWindow.ScrollStep(guild, 7, down: true)); // member 8 has no name
        Assert.Equal(1, GuildWindow.ScrollStep(guild, 1, down: false));
        Assert.Equal(2, GuildWindow.ScrollStep(guild, 3, down: false));
    }

    [Fact]
    public void PetSpellSlotsAndBars()
    {
        var pet = Layout[GuiWindowId.Pet]; // (549, 350)
        var state = new ClientPet { Alive = true };
        state.Spells[2] = 4;
        Assert.Equal(new Point(549 + 50 + 42, 350 + 150), PetWindow.SpellPosition(pet, 2));
        Assert.Equal(2, PetWindow.SpellAt(pet, state, 549 + 92, 500));
        Assert.Equal(0, PetWindow.SpellAt(pet, state, 549 + 50, 500)); // slot 1 has no spell
        state.Alive = false;
        Assert.Equal(0, PetWindow.SpellAt(pet, state, 549 + 92, 500));
        Assert.Equal(60, PetWindow.BarWidth(5, 10));
        Assert.Equal(0, PetWindow.BarWidth(5, 0));
        Assert.Equal("Your pet is now set to guard you.", PetWindow.BehaviourMessage(2).Text);
    }

    private static void Name(QuestState quests, int quest, string name) => quests.Definitions[quest].Name = name;
}
