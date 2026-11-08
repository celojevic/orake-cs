using Microsoft.Extensions.DependencyInjection;
using Orake.Client.Core;
using Orake.Client.Core.Features;
using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

/// <summary>
/// The client core's chat, social, guild, admin and session packets against the real game server. The client side
/// was written from the VB6 client source, so these round trips cross-check both ports.
/// </summary>
public sealed class ClientSocialTests : IAsyncLifetime
{
    private const int Gold = 1;

    private readonly ClientTestServer _server = new();

    public Task InitializeAsync() => _server.StartAsync(dataDirectory =>
    {
        var stores = new LegacyGameContentStores(new LegacyFileLayout(dataDirectory));
        stores.Items.SaveAsync(Gold, new ItemDefinition { Name = "Gold".PadRight(20), Type = (byte)ItemType.Currency }).GetAwaiter().GetResult();
        stores.Maps.SaveAsync(77, new MapDefinition { Name = "Town".PadRight(20) }).GetAwaiter().GetResult();
        stores.Maps.SaveAsync(78, new MapDefinition { Name = "Field".PadRight(20) }).GetAwaiter().GetResult();
    });

    public Task DisposeAsync() => _server.DisposeAsync().AsTask();

    private Task<T> OnLoopAsync<T>(Func<T> function) => _server.Services.GetRequiredService<GameLoop>().InvokeAsync(function);

    private Task OnLoopAsync(Action action) => OnLoopAsync(() =>
    {
        action();
        return 0;
    });

    private ClientSession Player(string name) =>
        _server.Services.GetRequiredService<ClientSessions>().Playing.Single(s => s.Name == name);

    private async Task<GameClient> EnterAsync(string login, string name)
    {
        var client = await _server.ConnectAsync();
        client.Chat.Clock = () => new DateTime(2026, 1, 1, 13, 5, 0);
        await ClientTestServer.CreateAndEnterAsync(client, login, name);
        return client;
    }

    private static async Task<string> WaitForLineAsync(GameClient client, Func<string, bool> match)
    {
        string? found = null;
        await client.WaitUntilAsync(() =>
        {
            found = client.State.Chat.Lines.Select(l => l.Text).LastOrDefault(match);
            return found is not null;
        });
        return found!;
    }

    /// <summary>Waits until this many more packets of a kind were handled than when it was created.</summary>
    private static Func<Task> CountPackets(GameClient client, ServerPacket packet)
    {
        var count = 0;
        client.Events.PacketHandled += p => count += p == packet ? 1 : 0;
        return async () =>
        {
            var target = count + 1;
            await client.WaitUntilAsync(() => count >= target);
        };
    }

    [Fact]
    public async Task MapGlobalChatWhispersAndBlocks()
    {
        using var alice = await EnterAsync("alice", "Hero");
        using var bob = await EnterAsync("bob", "Bobby");
        var aliceIndex = alice.State.MyIndex;
        await bob.WaitUntilAsync(() => bob.State.Players[aliceIndex].Name == "Hero");

        // Map chat: a line for everyone on the map and a bubble over the speaker.
        var bubbles = new List<ChatBubble>();
        bob.Chat.ChatBubbleAdded += bubbles.Add;
        alice.Chat.SendSayMsg("hello there");
        var line = await WaitForLineAsync(bob, t => t.Contains("hello there"));
        Assert.Equal("[13:05] [Map] Hero: hello there", line);
        Assert.Equal(ChatColor.White, bob.State.Chat.Lines.Last(l => l.Text == line).Color);
        await bob.WaitUntilAsync(() => bubbles.Count > 0);
        Assert.Equal(aliceIndex, bubbles[0].Target);
        Assert.Equal(TargetType.Player, bubbles[0].TargetType);
        Assert.Equal("hello there", bubbles[0].Message);

        // Global chat needs level 5.
        alice.Chat.SendBroadcastMsg("anyone?");
        await WaitForLineAsync(alice, t => t.Contains("You must be level 5"));
        await OnLoopAsync(() => Player("Hero").Character!.Level = 5);
        alice.Chat.SendBroadcastMsg("anyone?");
        Assert.Equal("[13:05] [Global] Hero: anyone?", await WaitForLineAsync(bob, t => t.Contains("anyone?")));

        // Whispers; the receiver remembers who to reply to.
        alice.Chat.SendPlayerMsg("psst", "Bobby");
        Assert.Equal("[13:05] From Hero: psst", await WaitForLineAsync(bob, t => t.Contains("psst")));
        Assert.Equal("[13:05] To Bobby: psst", await WaitForLineAsync(alice, t => t.Contains("psst")));
        Assert.Equal("Hero", bob.State.Chat.LastWhisper);
        bob.Chat.SendReply("hi back");
        Assert.Equal("[13:05] From Bobby: hi back", await WaitForLineAsync(alice, t => t.Contains("hi back")));

        // Whispering yourself is refused with a battle message.
        var battle = new List<string>();
        alice.Chat.BattleMessage += (text, _) => battle.Add(text);
        alice.Chat.SendPlayerMsg("me?", "Hero");
        await alice.WaitUntilAsync(() => battle.Contains("Cannot message yourself."));

        // Bob blocks Hero: her map chat no longer reaches his chat box.
        var blockList = false;
        bob.Social.BlockListChanged += () => blockList = true;
        bob.Social.SendAddBlock("Hero");
        await bob.WaitUntilAsync(() => blockList);
        Assert.Equal("Hero", bob.State.Social.BlockedPlayers[1]);
        Assert.True(bob.State.Social.IsBlocked("hero"));

        var sayArrived = CountPackets(bob, ServerPacket.SayMsg);
        var linesBefore = bob.State.Chat.Lines.Count;
        alice.Chat.SendSayMsg("can you hear me");
        await sayArrived();
        Assert.Equal(linesBefore, bob.State.Chat.Lines.Count);

        bob.Social.SendRemoveBlock("Hero");
        blockList = false;
        await bob.WaitUntilAsync(() => blockList && !bob.State.Social.IsBlocked("Hero"));
        alice.Chat.SendSayMsg("now?");
        await WaitForLineAsync(bob, t => t.EndsWith("Hero: now?"));
    }

    [Fact]
    public async Task FriendsList()
    {
        using var alice = await EnterAsync("alice", "Hero");
        using var bob = await EnterAsync("bob", "Bobby");

        var changed = 0;
        alice.Social.FriendsListChanged += () => changed++;
        alice.Social.SendAddFriend("Bobby");
        await WaitForLineAsync(alice, t => t == "[13:05] You added Bobby to your friend list!");
        await alice.WaitUntilAsync(() => changed > 0);
        Assert.Equal(1, alice.State.Social.FriendCount);

        // Online friends carry the server they are on.
        Assert.Equal(["Bobby [PvE 1]"], alice.State.Social.OnlineFriends);
        Assert.Equal(1, alice.State.Social.FriendServers[1]);

        alice.Social.SendFriendList();
        await WaitForLineAsync(alice, t => t == "[13:05] Friend List: Bobby");

        alice.Social.SendUpdateFriendList();
        changed = 0;
        await alice.WaitUntilAsync(() => changed > 0);

        alice.Social.SendRemoveFriend("Bobby");
        await WaitForLineAsync(alice, t => t.Contains("You deleted Bobby"));
        await alice.WaitUntilAsync(() => alice.State.Social.FriendCount == 0);
    }

    [Fact]
    public async Task GuildCreateInviteChatAndAdmin()
    {
        using var alice = await EnterAsync("alice", "Hero");
        using var bob = await EnterAsync("bob", "Bobby");

        await OnLoopAsync(() =>
        {
            var c = Player("Hero").Character!;
            c.Level = 10;
            c.Inventory[1].ItemNum = Gold;
            c.Inventory[1].Value = 150000;
        });

        var guildChanged = false;
        alice.Social.GuildChanged += () => guildChanged = true;
        alice.Social.MakeGuild("Knights", "KNT");
        await alice.WaitUntilAsync(() => guildChanged);
        var guild = alice.State.Social.Guild;
        Assert.Equal("Knights", guild.Name);
        Assert.Equal("KNT", guild.Tag);
        Assert.Equal("Hero", guild.Members[1].UserName.Trim());
        Assert.True(guild.Members[1].Online);
        Assert.Equal("Knights", alice.State.Me!.GuildName);
        Assert.True(guild.Ranks[1].Used);

        // Invite Bob; he accepts and gets the guild data too.
        string? invite = null;
        bob.Social.GuildInvited += (inviter, name) => invite = $"{inviter}:{name}";
        alice.Social.InviteToGuild("Bobby");
        await bob.WaitUntilAsync(() => invite is not null);
        Assert.Equal("Hero:Knights", invite);

        var bobGuild = false;
        bob.Social.GuildChanged += () => bobGuild = true;
        bob.Social.AcceptGuildInvite();
        await bob.WaitUntilAsync(() => bobGuild && bob.State.Social.Guild.Name == "Knights");
        Assert.Equal("KNT", bob.State.Me!.GuildTag);

        // Guild chat is orange and prefixed with the tag.
        bob.Chat.SendGuildMsg("hi all");
        var line = await WaitForLineAsync(alice, t => t.Contains("hi all"));
        Assert.Equal("[13:05] [KNT] Bobby: hi all", line);
        Assert.Equal(ChatColor.Orange, alice.State.Chat.Lines.Last(l => l.Text == line).Color);

        // The guild admin window, and a save of the options from it.
        bool? adminOpen = null;
        alice.Social.GuildAdminToggled += open => adminOpen = open;
        alice.Social.OpenGuildAdmin();
        await alice.WaitUntilAsync(() => adminOpen == true);
        Assert.True(alice.State.Social.GuildAdminOpen);

        guildChanged = false;
        alice.State.Social.Guild.Welcome = "Welcome, knights!";
        alice.Social.SendGuildSave(GuildSaveType.Options, 1);
        await alice.WaitUntilAsync(() => guildChanged);
        Assert.Equal("Welcome, knights!", alice.State.Social.Guild.Welcome.Trim());
        Assert.Equal("Welcome, knights!", (await OnLoopAsync(() => Player("Hero").Guild!.Welcome)).Trim());
    }

    [Fact]
    public async Task StaffCommands()
    {
        using var admin = await EnterAsync("alice", "Hero");
        using var bob = await EnterAsync("bob", "Bobby");
        await OnLoopAsync(() => Player("Hero").Account!.Access = (byte)AccessLevel.Creator);

        // Cloaking twice re-sends our player data, which carries the new access level.
        var me = admin.State.Me!;
        admin.Admin.SendInvisible();
        await admin.WaitUntilAsync(() => me.Invisible);
        Assert.Equal((byte)AccessLevel.Creator, me.Access);
        admin.Admin.SendInvisible();
        await admin.WaitUntilAsync(() => !me.Invisible);

        // The admin panel lists everyone online.
        var panel = false;
        admin.Admin.AdminPanelOpened += () => panel = true;
        admin.Admin.SendRequestAdminPanel();
        await admin.WaitUntilAsync(() => panel);
        Assert.Equal(["Hero", "Bobby"], admin.State.Admin.PanelPlayers.Order().Reverse());

        // Players may not open it.
        bob.Admin.SendRequestAdminPanel();
        bob.Chat.SendSayMsg("ping");
        await WaitForLineAsync(bob, t => t.EndsWith("Bobby: ping"));
        Assert.Empty(bob.State.Admin.PanelPlayers);

        // The map report.
        var report = false;
        admin.Admin.MapReportOpened += () => report = true;
        admin.Admin.SendMapReport();
        await admin.WaitUntilAsync(() => report);
        Assert.Equal("Town", admin.State.Admin.MapReport[77]);
        Assert.Equal("Field", admin.State.Admin.MapReport[78]);

        // Staff chat reaches staff only, in bright green.
        admin.Chat.SendAdminMsg("staff only");
        var line = await WaitForLineAsync(admin, t => t.Contains("staff only"));
        Assert.Equal("[13:05] [AdminMsg] Hero: staff only", line);
        Assert.Equal(ChatColor.BrightGreen, admin.State.Chat.Lines.Last(l => l.Text == line).Color);

        // Freezing Bob reaches him as a message and as player data.
        admin.Admin.SendFreezePlayer("Bobby", "testing");
        await WaitForLineAsync(bob, t => t.Contains("You have been frozen by Hero!"));
        await bob.WaitUntilAsync(() => bob.State.Me!.IsFrozen);
        await WaitForLineAsync(admin, t => t.Contains("Bobby has been frozen by Hero!"));
        admin.Admin.SendFreezePlayer("Bobby", toggle: 0);
        await bob.WaitUntilAsync(() => !bob.State.Me!.IsFrozen);
        Assert.Empty(bob.State.Chat.Lines.Where(l => l.Text.Contains("staff only")));

        // Warp to another map by number.
        admin.Admin.SendWarpTo(78);
        await admin.WaitUntilAsync(() => admin.State.MapNumber == 78 && admin.State.CanMove);

        // A captcha: wrong answers count, the right one closes it.
        var shown = false;
        var solved = false;
        bob.Session.CaptchaShown += () => shown = true;
        bob.Session.CaptchaSolved += () => solved = true;
        admin.Admin.SendCaptcha("Bobby");
        await bob.WaitUntilAsync(() => shown);
        Assert.True(bob.State.Session.InCaptcha);
        Assert.Equal(7, bob.State.Session.CaptchaCode.Length);
        Assert.False(bob.Session.SubmitCaptcha("wrong!!"));
        Assert.Equal(1, bob.State.Session.CaptchaTries);
        Assert.True(bob.Session.SubmitCaptcha(bob.State.Session.CaptchaCode));
        Assert.True(solved);
        Assert.False(bob.State.Session.InCaptcha);

        // Kicking ends Bob's game with an alert.
        string? alert = null;
        bob.Events.Alert += m => alert = m;
        admin.Admin.SendKick("Bobby");
        await bob.WaitUntilAsync(() => alert is not null);
        Assert.StartsWith("You have been kicked by Hero!", alert);
        Assert.False(bob.State.InGame);
    }

    [Fact]
    public async Task SessionPacketsPingClockMapNameAndLogout()
    {
        var clientTime = 0;
        using var client = await _server.ConnectAsync();
        client.Events.PacketHandled += p => clientTime += p == ServerPacket.ClientTime ? 1 : 0;
        client.Chat.Clock = () => new DateTime(2026, 1, 1, 13, 5, 0);

        // Stop the clock where minutes and seconds differ, so a swapped order would show.
        await OnLoopAsync(() =>
        {
            var world = _server.Services.GetRequiredService<GameWorld>();
            world.Hour = 7;
            world.Minute = 41;
            world.Second = 3;
            world.SecondsPerSecond = 0;
        });
        await ClientTestServer.CreateAndEnterAsync(client, "carol", "Carol");
        await client.WaitUntilAsync(() => clientTime > 0);
        var session = client.State.Session;
        Assert.Equal(7, session.GameHours);
        Assert.Equal(41, session.GameMinutes);
        Assert.Equal(3, session.GameSeconds);
        Assert.Equal(0, session.GameSecondsPerSecond);

        long? ping = null;
        client.Session.PingMeasured += ms => ping = ms;
        client.Session.SendCheckPing();
        await client.WaitUntilAsync(() => ping is not null);
        Assert.True(ping >= 0);

        string? mapName = null;
        client.Session.MapNameReceived += n => mapName = n;
        client.Session.SendGetMapName(78);
        await client.WaitUntilAsync(() => mapName is not null);
        Assert.Equal("Field", mapName);
        Assert.Equal("Field", session.TrackString);

        client.Session.SendWhosOnline();
        await WaitForLineAsync(client, t => t.Contains("There are no other players online."));

        // The combat logout timer blocks logging out.
        client.State.Me!.TenSecondLogoutTimer = 5;
        Assert.False(client.Session.Logout());
        Assert.Contains("You cannot Logout for 5 Second(s) !", client.State.Chat.Lines.Last().Text);
        client.State.Me!.TenSecondLogoutTimer = 0;
        Assert.True(client.Session.Logout());
        Assert.False(client.IsConnected);
        Assert.False(client.State.InGame);
        await Eventually(async () => await OnLoopAsync(() => _server.Services.GetRequiredService<ClientSessions>().Playing.Count()) == 0);
    }

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition not reached in time.");
            }

            await Task.Delay(20);
        }
    }
}
