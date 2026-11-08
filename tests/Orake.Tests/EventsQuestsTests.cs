using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;
using static Orake.Tests.GameplayTests;

namespace Orake.Tests;

/// <summary>Phase 3 events and quests end to end: NPC events with messages and menus, looping events, quests.</summary>
public sealed class EventsQuestsTests : IAsyncLifetime
{
    private const int Gem = 1;
    private const int Gold = 2;
    private const int Sage = 1;
    private const int Elder = 2;
    private const int Rat = 3;
    private const int SageEvent = 1;
    private const int LoopEvent = 2;
    private const int GotoLoopEvent = 3;
    private const int RatHunt = 1;
    private const int VeteranQuest = 2;

    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
    private IHost _server = null!;
    private int _port;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dataDirectory);
        await File.WriteAllTextAsync(Path.Combine(_dataDirectory, "classes.ini"), """
            [CLASS1]
            Name=Warrior
            MaleSprite=7
            FemaleSprite=9
            Attack=5
            Endurance=5
            """);

        var stores = new LegacyGameContentStores(new LegacyFileLayout(_dataDirectory));
        await stores.Items.SaveAsync(Gem, new ItemDefinition { Name = "Gem".PadRight(20), Type = (byte)ItemType.None });
        await stores.Items.SaveAsync(Gold, new ItemDefinition { Name = "Gold".PadRight(20), Type = (byte)ItemType.Currency });

        // Shopkeepers don't wander, so they stay next to the start tile (14, 9).
        await stores.Npcs.SaveAsync(Sage, new NpcDefinition { Name = "Sage".PadRight(20), Behaviour = (byte)NpcBehaviour.Shopkeeper, Hp = 10, Event = SageEvent });
        await stores.Npcs.SaveAsync(Elder, new NpcDefinition { Name = "Elder".PadRight(20), Behaviour = (byte)NpcBehaviour.Shopkeeper, Hp = 10, Quest = 1, QuestNum = RatHunt });
        await stores.Npcs.SaveAsync(Rat, new NpcDefinition { Name = "Rat".PadRight(20), Behaviour = (byte)NpcBehaviour.AttackWhenAttacked, Hp = 1 });

        // The sage: "Hello" -> menu ("Gem" goes to 3, "Leave" to 6) -> give a gem -> "Enjoy".
        await stores.Events.SaveAsync(SageEvent, Event(
            Sub(EventCommand.Message, ["Hello"]),
            Sub(EventCommand.Menu, ["What do you want?", "Gem", "Leave"], 3, 6),
            Sub(EventCommand.GiveItem, [], Gem, 1, 2),
            Sub(EventCommand.Message, ["Enjoy"]),
            Sub(EventCommand.Quit, []),
            Sub(EventCommand.Quit, [])));

        // A switch branch whose both outcomes lead back to itself, and a "go to" pointing at itself.
        await stores.Events.SaveAsync(LoopEvent, Event(Sub(EventCommand.Branch, [], 1, 0, 1, 1, 1)));
        await stores.Events.SaveAsync(GotoLoopEvent, Event(Sub(EventCommand.Switch, [], 1, 1), Sub(EventCommand.GoTo, [], 1)));

        var ratHunt = new QuestDefinition { Name = VbString.ToFixed("Rat Hunt", 30), RewardExp = 100, ExpType = (byte)Stat.Attack };
        ratHunt.Speech[1] = VbString.ToFixed("Kill a rat for me.", 200);
        ratHunt.Speech[2] = VbString.ToFixed("Still alive?", 200);
        ratHunt.Speech[3] = VbString.ToFixed("Well done!", 200);
        ratHunt.Tasks[1].Order = (int)QuestTaskType.Slay;
        ratHunt.Tasks[1].Npc = Rat;
        ratHunt.Tasks[1].Amount = 1;
        ratHunt.Tasks[1].QuestEnd = true;
        ratHunt.RewardItem[1].ItemNum = Gold;
        ratHunt.RewardItem[1].Value = 50;
        await stores.Quests.SaveAsync(RatHunt, ratHunt);
        await stores.Quests.SaveAsync(VeteranQuest, new QuestDefinition { Name = VbString.ToFixed("Veterans", 30), RequiredLevel = 99 });

        // Map 77: the sage just above the start tile (14, 9), the elder just left of it.
        var town = new MapDefinition { Name = "Town".PadRight(20) };
        town.Npcs[1] = Sage;
        town.Tiles[14, 8].Type = (byte)TileType.NpcSpawn;
        town.Tiles[14, 8].Data1 = 1;
        town.Npcs[2] = Elder;
        town.Tiles[13, 9].Type = (byte)TileType.NpcSpawn;
        town.Tiles[13, 9].Data1 = 2;
        await stores.Maps.SaveAsync(77, town);

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GameServer:Port"] = "0",
            ["GameServer:ListenAddress"] = "127.0.0.1",
            ["GameServer:DataDirectory"] = _dataDirectory,
            ["GameServer:MainServer:Host"] = "127.0.0.1",
            ["GameServer:MainServer:Port"] = "1",
            ["GameServer:MainServer:ReconnectDelay"] = "00:01:00",
        });
        builder.Services.AddOptions<GameServerOptions>().Bind(builder.Configuration.GetSection(GameServerOptions.SectionName));
        builder.Services.AddGameServer();
        _server = builder.Build();
        await _server.StartAsync();
        _port = await _server.Services.GetRequiredService<ClientListener>().ListeningPort.WaitAsync(TimeSpan.FromSeconds(5));
    }

    public async Task DisposeAsync()
    {
        await _server.StopAsync();
        _server.Dispose();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    private static EventDefinition Event(params SubEvent[] subEvents) =>
        new() { Name = VbString.ToFixed("Test", GameConstants.NameLength), SubEvents = [new SubEvent(), .. subEvents] };

    private static SubEvent Sub(EventCommand command, string[] text, params int[] data) => new()
    {
        Type = (int)command,
        Text = text.Length > 0 ? [string.Empty, .. text.Select(t => VbString.ToFixed(t, EventDefinition.TextLength))] : [],
        Data = data.Length > 0 ? [0, .. data] : [],
    };

    private static async Task TalkAsync(TestClient client, Direction dir)
    {
        var face = PacketWriter.ForMessage(ClientPacket.PlayerDir);
        face.WriteByte((byte)dir);
        await client.SendAsync(face);

        var attack = PacketWriter.ForMessage(ClientPacket.Attack);
        attack.WriteByte(0);
        await client.SendAsync(attack);
    }

    private static Task ChooseAsync(TestClient client, int option)
    {
        var choose = PacketWriter.ForMessage(ClientPacket.ChooseEventOption);
        choose.WriteInt32(option);
        return client.SendAsync(choose);
    }

    private static string Trimmed(Received packet) => packet.ReadString().TrimEnd(' ', '\0');

    private Task<T> OnLoop<T>(Func<ClientSession, T> read) =>
        _server.Services.GetRequiredService<GameLoop>().InvokeAsync(() => read(_server.Services.GetRequiredService<ClientSessions>().Playing.Single()));

    [Fact]
    public async Task TalkingToAnNpcRunsItsEventWithAMessageAMenuAndAnItem()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "erin", "Erin");
        await TalkAsync(client, Direction.Up);

        // The sage turns to face the player and says hello.
        var turn = await client.ReceiveUntilAsync(ServerPacket.NpcDir);
        Assert.Equal(1, turn.ReadInt32());
        Assert.Equal((byte)Direction.Down, turn.ReadByte());

        var hello = await client.ReceiveUntilAsync(ServerPacket.EventUpdate);
        Assert.Equal(1, hello.ReadInt32());
        Assert.Equal((int)EventCommand.Message, hello.ReadInt32());
        Assert.Equal(1, hello.ReadInt32());
        Assert.Equal("Hello", Trimmed(hello));
        Assert.Equal(SageEvent, await OnLoop(s => s.CurrentEvent));

        await ChooseAsync(client, 2);
        var menu = await client.ReceiveUntilAsync(ServerPacket.EventUpdate);
        Assert.Equal(2, menu.ReadInt32());
        Assert.Equal((int)EventCommand.Menu, menu.ReadInt32());
        Assert.Equal(3, menu.ReadInt32());
        Assert.Equal("What do you want?", Trimmed(menu));
        Assert.Equal("Gem", Trimmed(menu));
        Assert.Equal("Leave", Trimmed(menu));
        Assert.Equal(2, menu.ReadInt32());
        Assert.Equal(3, menu.ReadInt32());
        Assert.Equal(6, menu.ReadInt32());

        // A step that isn't one of the menu's choices is ignored; picking "Gem" gives the gem and moves on.
        await ChooseAsync(client, 5);
        await ChooseAsync(client, 3);
        var enjoy = await client.ReceiveUntilAsync(ServerPacket.EventUpdate);
        Assert.Equal(4, enjoy.ReadInt32());
        Assert.Equal((int)EventCommand.Message, enjoy.ReadInt32());
        enjoy.ReadInt32();
        Assert.Equal("Enjoy", Trimmed(enjoy));
        Assert.Equal(Gem, await OnLoop(s => s.Character!.Inventory[1].ItemNum));

        // Continuing past the last message reaches the quit command.
        await ChooseAsync(client, 5);
        var quit = await client.ReceiveUntilAsync(ServerPacket.EventUpdate);
        quit.ReadInt32();
        Assert.Equal((int)EventCommand.Quit, quit.ReadInt32());
        Assert.Equal(0, await OnLoop(s => s.CurrentEvent));
        Assert.Equal(0, await OnLoop(s => s.InChatWith));
    }

    [Theory]
    [InlineData(LoopEvent)]
    [InlineData(GotoLoopEvent)]
    public async Task AnEventThatLoopsOnItselfIsStopped(int eventNum)
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "finn", "Finn");

        var events = _server.Services.GetRequiredService<EventService>();
        var current = await OnLoop(s =>
        {
            events.InitEvent(s, eventNum);
            return s.CurrentEvent;
        }).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, current);

        var quit = await client.ReceiveUntilAsync(ServerPacket.EventUpdate);
        quit.ReadInt32();
        Assert.Equal((int)EventCommand.Quit, quit.ReadInt32());

        // The server keeps running.
        var who = PacketWriter.ForMessage(ClientPacket.WhosOnline);
        await client.SendAsync(who);
        await client.ReceiveUntilAsync(ServerPacket.PlayerMsg, r => r.ReadString().StartsWith("There are no other players", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AQuestFromAnNpcIsAcceptedAndCompletedWithRewards()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "gwen", "Gwen");
        await TalkAsync(client, Direction.Left);

        var offer = await client.ReceiveUntilAsync(ServerPacket.QuestMessage);
        Assert.Equal(RatHunt, offer.ReadInt32());
        Assert.Equal("Kill a rat for me.", offer.ReadString());
        Assert.Equal(RatHunt, offer.ReadInt32());

        var accept = PacketWriter.ForMessage(ClientPacket.PlayerHandleQuest);
        accept.WriteInt32(RatHunt);
        accept.WriteInt32(1);
        await client.SendAsync(accept);
        await client.ReceiveUntilAsync(ServerPacket.PlayerMsg, r => r.ReadString() == "New quest accepted: Rat Hunt!");
        var started = await client.ReceiveUntilAsync(ServerPacket.StartQuest);
        Assert.Equal(RatHunt, started.ReadInt32());

        var combat = _server.Services.GetRequiredService<Combat>();
        var attackExp = await OnLoop(s =>
        {
            var before = s.Character!.StatExp[(int)Stat.Attack];
            combat.NpcKilled!(s, Rat);
            return s.Character.StatExp[(int)Stat.Attack] - before;
        });
        Assert.Equal(100, attackExp);

        var progress = await client.ReceiveUntilAsync(ServerPacket.BattleMsg);
        Assert.Equal("Quest: Rat Hunt - 1/1 Rat killed.", progress.ReadString());
        var thanks = await client.ReceiveUntilAsync(ServerPacket.QuestMessage);
        thanks.ReadInt32();
        Assert.Equal("Well done!", thanks.ReadString());
        var done = await client.ReceiveUntilAsync(ServerPacket.BattleMsg);
        Assert.Equal("Rat Hunt: Quest Completed", done.ReadString());
        await client.ReceiveUntilAsync(ServerPacket.QuestComplete);

        Assert.Equal(QuestStatus.Completed, await OnLoop(s => s.Character!.Quests[RatHunt].Status));
        Assert.Equal((Gold, 50), await OnLoop(s => (s.Character!.Inventory[1].ItemNum, s.Character.Inventory[1].Value)));

        // The quest isn't repeatable, so the elder has nothing more to say about it.
        await TalkAsync(client, Direction.Left);
        await client.SendAsync(PacketWriter.ForMessage(ClientPacket.QuestLogUpdate));
        var log = await client.ReceiveUntilAsync(ServerPacket.PlayerQuest);
        Assert.Equal(QuestStatus.Completed, log.ReadInt32());
    }

    [Fact]
    public async Task AQuestCantBeAcceptedWithoutMeetingItsRequirements()
    {
        using var client = await TestClient.ConnectAsync(_port);
        await CreateAndEnterAsync(client, "hugo", "Hugo");

        var accept = PacketWriter.ForMessage(ClientPacket.PlayerHandleQuest);
        accept.WriteInt32(VeteranQuest);
        accept.WriteInt32(1);
        await client.SendAsync(accept);

        var refused = await client.ReceiveUntilAsync(ServerPacket.BattleMsg);
        Assert.Equal("You need to be level 99 to accept this quest!", refused.ReadString());
        Assert.Equal(QuestStatus.NotStarted, await OnLoop(s => s.Character!.Quests[VeteranQuest].Status));

        // Killing a rat without the quest counts for nothing.
        var combat = _server.Services.GetRequiredService<Combat>();
        await OnLoop(s =>
        {
            combat.NpcKilled!(s, Rat);
            return 0;
        });
        Assert.Equal(0, await OnLoop(s => s.Character!.Quests[RatHunt].CurrentCount));
    }
}
