using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Orake.Client.Core;
using Orake.Client.Core.State;
using Orake.Client.Ui;
using Orake.Client.Ui.Windows;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Tests;

/// <summary>
/// The MonoGame client's market, crafting and staff windows without a window: market field typing and parsing,
/// listing pages and search (VB6 <c>modMarket</c>), the recipe selector's choices (<c>modCrafting</c>), and the admin
/// panel's checks and packets (<c>frmAdminPanel</c>, <c>frmMapReport</c>).
/// </summary>
public sealed class ClientWindowsW3Tests
{
    // ---- Market fields (VB6 HandleKeyPresses, MarketTrade_MouseUp) ----

    [Fact]
    public void MarketNumberFieldsTakeNineCharactersAndCapTheValue()
    {
        var text = string.Empty;
        foreach (var c in "1234567890")
        {
            text = MarketSession.TypeInto(text, c, numberField: true);
        }

        Assert.Equal("123456789", text);
        Assert.Equal("500000000", MarketSession.TypeInto("60000000", '0', numberField: true));
        Assert.Equal("12a", MarketSession.TypeInto("12", 'a', numberField: true)); // VB6 took any character
        Assert.Equal("1", MarketSession.TypeInto("12", '\b', numberField: true));
        Assert.Equal(string.Empty, MarketSession.TypeInto(string.Empty, '\b', numberField: true));
    }

    [Fact]
    public void MarketSearchFieldHasNoLimit()
    {
        var text = new string('x', 30);
        Assert.Equal(text + "y", MarketSession.TypeInto(text, 'y', numberField: false));
    }

    [Fact]
    public void MarketTypingIgnoresEnterAndTabAndNeedsAFocusedField()
    {
        var market = new MarketSession();
        market.Type('5');
        Assert.Equal(string.Empty, market.Amount1Text);
        market.Amount1Text = "0";
        market.FocusField(MarketField.Amount1);
        Assert.Equal(string.Empty, market.Amount1Text); // VB6 cleared a lone "0" on focus
        market.Type('4');
        market.Type('\r');
        market.Type('\t');
        market.Type('2');
        Assert.Equal("42", market.Amount1Text);
        Assert.Equal(string.Empty, market.Price1Text);
    }

    [Theory]
    [InlineData("1,000", 0, 1000)]
    [InlineData(" 250 ", 0, 250)]
    [InlineData("2.5", 0, 2)] // VB6 Long assignment rounds half to even
    [InlineData("3.5", 0, 4)]
    [InlineData("abc", 77, 77)] // not numeric: the old value stays
    [InlineData("", 9, 9)]
    public void MarketFieldsParseLikeVb6(string text, int previous, int expected) =>
        Assert.Equal(expected, MarketSession.ParseField(text, previous));

    // ---- Market list pages (VB6 SortMarketData, OpenMarketList, SearchItem) ----

    [Fact]
    public void MarketListPagesThroughEveryRow()
    {
        var listings = NewMarket();
        listings[5] = Listing(10, "bob");
        listings[9] = Listing(11, "ann");
        var market = new MarketSession();
        market.Sort(listings);
        market.Open();

        Assert.Equal(MaxMarketData, market.HighIndex);
        Assert.Equal(MaxMarketData / MarketSession.ListSize, market.MaxPage);
        Assert.Equal(5, market.SlotAt(1));
        Assert.Equal(9, market.SlotAt(2));
        Assert.Equal(0, market.SlotAt(3));
        Assert.Equal([(1, 0), (2, 1), (3, 2), (4, 3), (5, 4), (6, 5), (7, 6), (8, 7), (9, 8), (10, 9)], market.PageRows().ToArray());

        market.PreviousPage();
        Assert.Equal(0, market.CurPage);
        market.NextPage();
        Assert.Equal(11, market.PageRows().First().Row);
        market.CurPage = market.MaxPage;
        market.NextPage();
        Assert.Equal(market.MaxPage, market.CurPage);
        Assert.Empty(market.PageRows()); // rows 1001-1010 are past the last
    }

    [Fact]
    public void SortKeepsTheSelectionOnItsPage()
    {
        var listings = NewMarket();
        for (var i = 1; i <= 25; i++)
        {
            listings[i] = Listing(1, "x");
        }

        var market = new MarketSession();
        market.Open();
        market.CurSelected = 10;
        market.Sort(listings);
        Assert.Equal(0, market.CurPage); // VB6's Int(10 / 10) put the 10th row on page 1
        market.CurSelected = 21;
        market.Sort(listings);
        Assert.Equal(2, market.CurPage);

        listings[21] = new MarketListing();
        market.Sort(listings);
        Assert.Equal(0, market.CurSelected);
        Assert.Equal(0, market.CurPage);
    }

    [Fact]
    public void SearchFindsTheNextMatchAndWraps()
    {
        var listings = NewMarket();
        listings[3] = Listing(7, "a");
        listings[4] = Listing(8, "b");
        listings[40] = Listing(7, "c");
        var market = new MarketSession();
        market.Sort(listings);
        market.Open();
        string Name(int item) => item == 7 ? "Iron Sword" : "Bread";

        Assert.True(market.Search(listings, "iron sword", Name));
        Assert.Equal(3, market.CurSelected);
        Assert.Equal(0, market.CurPage);
        Assert.True(market.Search(listings, "IRON SWORD", Name));
        Assert.Equal(40, market.CurSelected);
        Assert.True(market.Search(listings, "Iron Sword", Name)); // wraps to the first again
        Assert.Equal(3, market.CurSelected);
        Assert.False(market.Search(listings, "Shield", Name));
    }

    [Fact]
    public void CheckMineFindsOurTwoListingsAndTheirButtons()
    {
        var listings = NewMarket();
        listings[2] = Listing(5, "me", status: MarketSession.StatusSold, amount: 3, price: 40);
        listings[6] = Listing(6, "me", status: MarketSession.StatusAvailable, slot: 1);
        listings[7] = Listing(6, "someone");
        var market = new MarketSession();
        market.CheckMine(listings, "me");

        Assert.Equal((2, 5, "3", "40"), (market.MyMarket1, market.Market1ItemNum, market.Amount1Text, market.Price1Text));
        Assert.Equal((6, 6), (market.MyMarket2, market.Market2ItemNum));
        Assert.True(market.CanUseTradeButton(68, listings, isMember: false));
        Assert.False(market.CanUseTradeButton(69, listings, isMember: false)); // already listed
        Assert.False(market.CanUseTradeButton(70, listings, isMember: false)); // sold: can't take back ...
        Assert.True(market.CanUseTradeButton(71, listings, isMember: false)); // ... but can collect
        Assert.True(market.CanUseTradeButton(73, listings, isMember: false));
        Assert.False(market.CanUseTradeButton(74, listings, isMember: false));

        var fresh = new MarketSession();
        fresh.CheckMine(NewMarket(), "me");
        Assert.Equal("0", fresh.Amount1Text);
        Assert.False(fresh.CanUseTradeButton(69, listings, isMember: false));
        Assert.True(fresh.OfferItem(12, isMember: false));
        Assert.True(fresh.CanUseTradeButton(69, listings, isMember: false));
        Assert.False(fresh.CanUseTradeButton(72, listings, isMember: true));
    }

    [Fact]
    public void OfferedItemsFillListingOneThenTheMembersListing()
    {
        var market = new MarketSession { MyMarket1 = 4 };
        Assert.False(market.OfferItem(9, isMember: false));
        Assert.True(market.OfferItem(9, isMember: true));
        Assert.Equal(9, market.Market2ItemNum);
        Assert.Equal(0, market.Market1ItemNum);
    }

    [Fact]
    public void FitEndKeepsTheEndOfLongText()
    {
        static int Width(string s) => s.Length * 10;
        Assert.Equal("abc", MarketSession.FitEnd("abc", 30, Width));
        Assert.Equal("cdef", MarketSession.FitEnd("abcdef", 35, Width)); // VB6 kept the character that overflowed
    }

    [Fact]
    public void AuctionLinesMatchReloadMarket()
    {
        var auction = new Auction { Owner = "Bob ", Item = 3, Amount = 2 };
        Assert.Equal("Sword (2) - Bob", MarketWindow.AuctionLine(auction, _ => "Sword "));
        Assert.Equal("Empty", MarketWindow.AuctionLine(new Auction { Owner = "Bob" }, _ => "Sword"));
        Assert.Equal("Empty", MarketWindow.AuctionLine(new Auction { Item = 3 }, _ => "Sword"));
    }

    // ---- Recipe selector (VB6 DrawRecipeSelector, RecipeSelector_MouseUp) ----

    [Fact]
    public void RecipeRowsScrollOneAtATime()
    {
        Assert.Equal(1, RecipeSelectorWindow.RecipeOnRow(1, 0, 10));
        Assert.Equal(5, RecipeSelectorWindow.RecipeOnRow(3, 2, 10)); // VB6 showed recipe 7 here
        Assert.Equal(0, RecipeSelectorWindow.RecipeOnRow(3, 7, 9));
        Assert.Equal(2, RecipeSelectorWindow.Scroll(1, 9, down: true));
        Assert.Equal(2, RecipeSelectorWindow.Scroll(2, 9, down: true)); // recipes 2-9 fill the box
        Assert.Equal(1, RecipeSelectorWindow.Scroll(1, 8, down: true));
        Assert.Equal(1, RecipeSelectorWindow.Scroll(1, 9, down: false));
        Assert.Equal(1, RecipeSelectorWindow.Scroll(2, 9, down: false));
    }

    [Fact]
    public void RecipeChoicesMapToTheRecipeAndAmount()
    {
        PossibleRecipe[] offered = [new(40, true), new(41, false)];
        Assert.Equal((41, 1), RecipeSelectorWindow.Choose(offered, 2, MouseButton.Left));
        Assert.Null(RecipeSelectorWindow.Choose(offered, 2, MouseButton.Right)); // opens the amount menu
        Assert.Null(RecipeSelectorWindow.Choose(offered, 3, MouseButton.Left));
        Assert.Null(RecipeSelectorWindow.Choose(offered, RecipeSelectorWindow.Cancel, MouseButton.Left));
        Assert.Equal((40, 5), RecipeSelectorWindow.ChooseAmount(offered, 1, 2));
        Assert.Equal((41, -1), RecipeSelectorWindow.ChooseAmount(offered, 2, 4)); // "Make - All"
        Assert.Null(RecipeSelectorWindow.ChooseAmount(offered, 2, 5));
        Assert.Null(RecipeSelectorWindow.ChooseAmount(offered, 0, 1));
    }

    // ---- Admin panel (VB6 frmAdminPanel, frmMapReport) ----

    [Fact]
    public void AdminCommandsCheckAccessNameAndSelf()
    {
        const byte monitor = (byte)AccessLevel.Monitor, mapper = (byte)AccessLevel.Mapper;
        Assert.Null(AdminPanelRules.CheckTarget(AdminAction.Kick, monitor, "Bob", "Me"));
        Assert.Equal(string.Empty, AdminPanelRules.CheckTarget(AdminAction.Kick, 0, "Bob", "Me"));
        Assert.Equal(string.Empty, AdminPanelRules.CheckTarget(AdminAction.Kick, monitor, " ", "Me"));
        Assert.Equal(string.Empty, AdminPanelRules.CheckTarget(AdminAction.Kick, monitor, "123", "Me"));
        Assert.Equal("You cannot kick yourself!", AdminPanelRules.CheckTarget(AdminAction.Kick, monitor, "Me", "Me"));
        Assert.Null(AdminPanelRules.CheckTarget(AdminAction.Unmute, monitor, "Me", "Me")); // VB6 had no self check
        Assert.Equal(string.Empty, AdminPanelRules.CheckTarget(AdminAction.Freeze, monitor, "Bob", "Me"));
        Assert.Equal(string.Empty, AdminPanelRules.CheckTarget(AdminAction.WarpMeTo, mapper, "Me", "Me")); // silent
        Assert.Equal(string.Empty, AdminPanelRules.CheckTarget(AdminAction.SetSprite, mapper, "Bob", "Me"));
        Assert.Equal(string.Empty, AdminPanelRules.CheckTarget(AdminAction.PermaBan, (byte)AccessLevel.Developer, "Bob", "Me"));
        Assert.Equal(AdminPanelRules.MapperTab, AdminPanelRules.Info(AdminAction.AccountLock).Tab);
        Assert.True(AdminPanelRules.Info(AdminAction.Mark).AsksMarks);
        Assert.Null(AdminPanelRules.Info(AdminAction.Captcha).ReasonPrompt);
    }

    [Fact]
    public void AdminInputsParseLikeVb6()
    {
        Assert.Equal(3, AdminPanelRules.ParseMarks("3"));
        Assert.Null(AdminPanelRules.ParseMarks("11"));
        Assert.Null(AdminPanelRules.ParseMarks(""));
        Assert.Equal(12, AdminPanelRules.ParseMap(" 12.9"));
        Assert.Null(AdminPanelRules.ParseMap("0"));
        Assert.Null(AdminPanelRules.ParseMap((MaxMaps + 1).ToString()));
        Assert.Equal(4, AdminPanelRules.ParseNumber(" 4 "));
        Assert.Null(AdminPanelRules.ParseNumber("four"));
    }

    [Fact]
    public void AdminTabsFollowAccess()
    {
        const byte monitor = (byte)AccessLevel.Monitor, developer = (byte)AccessLevel.Developer, creator = (byte)AccessLevel.Creator;
        Assert.Equal(AdminPanelRules.ModeratorTab, AdminPanelRules.TabFor(monitor));
        Assert.Equal(AdminPanelRules.MapperTab, AdminPanelRules.TabFor(developer));
        Assert.Equal(AdminPanelRules.AdminTab, AdminPanelRules.TabFor(creator));
        Assert.Equal((0, "You have to have Mapper access or higher!"), AdminPanelRules.ChangeTab(monitor, 1));
        Assert.Equal((0, "You have to be an admin!"), AdminPanelRules.ChangeTab(monitor, 2));
        Assert.Equal((1, "You have to be an admin!"), AdminPanelRules.ChangeTab(developer, 2));
        Assert.Equal((0, (string?)null), AdminPanelRules.ChangeTab(developer, 0));
        Assert.Equal((2, (string?)null), AdminPanelRules.ChangeTab(creator, 2));
        Assert.Equal(((int?)null, (string?)null), AdminPanelRules.ChangeTab(0, 0));
    }

    [Fact]
    public void AdminSearchesSelectTheFirstPrefixMatch()
    {
        string[] players = ["Alice", "bob", "Bobby"];
        Assert.Equal(1, AdminPanelRules.FindPrefix(players, "BO"));
        Assert.Equal(0, AdminPanelRules.FindPrefix(players, ""));
        Assert.Equal(-1, AdminPanelRules.FindPrefix(players, "carl"));
        string[] maps = ["1: Town", "2: Forest", "3: Town Hall"];
        Assert.Equal(2, AdminPanelRules.FindMap(maps, "town h"));
        Assert.Equal(1, AdminPanelRules.FindMap(maps, "fo"));
        Assert.Equal(0, AdminPanelRules.FindMap(maps, ""));
    }

    [Fact]
    public async Task AdminCommandsSendTheirPackets()
    {
        await using var sniffer = await PacketSniffer.StartAsync();
        var admin = sniffer.Client.Admin;

        AdminPanelRules.Send(admin, AdminAction.Kick, "Bob", "spam");
        var (id, r) = await sniffer.NextAsync();
        Assert.Equal((ClientPacket.KickPlayer, "Bob", "spam"), (id, r.ReadString(), r.ReadString()));

        AdminPanelRules.Send(admin, AdminAction.Unmute, "Bob", "ignored");
        (id, r) = await sniffer.NextAsync();
        Assert.Equal((ClientPacket.MutePlayer, "Bob", "", (byte)0), (id, r.ReadString(), r.ReadString(), r.ReadByte()));

        AdminPanelRules.Send(admin, AdminAction.IpBan, "Bob", "x");
        (id, r) = await sniffer.NextAsync();
        Assert.Equal((ClientPacket.BanPlayer, "Bob", "x", (byte)0), (id, r.ReadString(), r.ReadString(), r.ReadByte()));

        AdminPanelRules.Send(admin, AdminAction.PermaBan, "Bob", "y");
        (id, r) = await sniffer.NextAsync();
        Assert.Equal((ClientPacket.BanPlayer, "Bob", "y", (byte)1), (id, r.ReadString(), r.ReadString(), r.ReadByte()));

        AdminPanelRules.Send(admin, AdminAction.Mark, "Bob", "z", 3);
        (id, r) = await sniffer.NextAsync();
        Assert.Equal((ClientPacket.Mark, "Bob", 3, "z"), (id, r.ReadString(), r.ReadInt32(), r.ReadString()));

        AdminPanelRules.Send(admin, AdminAction.RemoveMark, "Bob", number: 2);
        (id, r) = await sniffer.NextAsync();
        Assert.Equal((ClientPacket.RMark, "Bob", 2), (id, r.ReadString(), r.ReadInt32()));

        AdminPanelRules.Send(admin, AdminAction.Freeze, "Bob", "afk");
        (id, r) = await sniffer.NextAsync();
        Assert.Equal((ClientPacket.FreezePlayer, "Bob", "afk", (byte)1), (id, r.ReadString(), r.ReadString(), r.ReadByte()));

        AdminPanelRules.Send(admin, AdminAction.SetAccess, "Bob", number: 2);
        (id, r) = await sniffer.NextAsync();
        Assert.Equal((ClientPacket.SetAccess, "Bob", 2), (id, r.ReadString(), r.ReadInt32()));

        AdminPanelRules.Send(admin, AdminAction.WarpToMe, "Bob");
        (id, r) = await sniffer.NextAsync();
        Assert.Equal((ClientPacket.WarpToMe, "Bob"), (id, r.ReadString()));
        Assert.False(sniffer.HasMore);
    }

    [Fact]
    public void GuildTagsMustBeAlphanumeric()
    {
        Assert.True(GuildAdminWindow.IsAlphaNumeric("Ab_1 "));
        Assert.False(GuildAdminWindow.IsAlphaNumeric("A-b"));
        Assert.False(GuildAdminWindow.IsAlphaNumeric(""));
        Assert.Equal("Blue", GuildAdminWindow.Colours[1]);
        Assert.Equal(17, GuildAdminWindow.Colours.Length);
    }

    [Fact]
    public void LayoutPlacesTheFormsAfterTheVb6Windows()
    {
        var layout = new GuiLayout(800, 600);
        Assert.Equal(Enum.GetValues<GuiWindowId>().Length + 1, GuiLayout.WindowCount);
        Assert.True((int)GuiWindowId.RecipeSelector > (int)GuiWindowId.MarketTrade);
        var recipes = layout[GuiWindowId.RecipeSelector];
        Assert.Equal(layout[GuiWindowId.Chat].Bounds, recipes.Bounds);
        Assert.False(recipes.Visible);
        foreach (var id in Hud.FormDrawOrder)
        {
            var form = layout[id];
            Assert.False(form.Visible);
            Assert.InRange(form.X, 0, 800 - form.Width);
            Assert.InRange(form.Y, 0, 600 - form.Height);
        }
    }

    private static MarketListing[] NewMarket() =>
        Enumerable.Range(0, MaxMarketData + 1).Select(_ => new MarketListing()).ToArray();

    private static MarketListing Listing(int item, string seller, byte status = MarketSession.StatusAvailable, int amount = 1, int price = 0,
        byte slot = 0) =>
        new() { ItemNum = item, SellerName = seller, Status = status, ItemAmount = amount, Price = price, MarketSlot = slot };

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
