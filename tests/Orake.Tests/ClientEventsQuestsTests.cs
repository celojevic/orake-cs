using Microsoft.Extensions.DependencyInjection;
using Orake.Client.Core;
using Orake.Client.Core.Features;
using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.GameServer.World;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

/// <summary>
/// The client's events, quests, party and minigame features against a real game server (client layouts from the VB6
/// client source, server layouts from the VB6 server source).
/// </summary>
public sealed class ClientEventsQuestsTests : IAsyncLifetime
{
    private const int Gem = 1;
    private const int Sage = 1;
    private const int Elder = 2;
    private const int Rat = 3;
    private const int SageEvent = 1;
    private const int RatHunt = 1;

    private readonly ClientTestServer _server = new();

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_server.DataDirectory);
        var stores = new LegacyGameContentStores(new LegacyFileLayout(_server.DataDirectory));
        await stores.Items.SaveAsync(Gem, new ItemDefinition { Name = "Gem".PadRight(20), Type = (byte)ItemType.None });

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

        var ratHunt = new QuestDefinition { Name = VbString.ToFixed("Rat Hunt", 30), RewardExp = 100, ExpType = (byte)Stat.Attack };
        ratHunt.Speech[1] = VbString.ToFixed("Kill a rat for me.", 200);
        ratHunt.Speech[3] = VbString.ToFixed("Well done!", 200);
        ratHunt.Tasks[1].Order = (int)QuestTaskType.Slay;
        ratHunt.Tasks[1].Npc = Rat;
        ratHunt.Tasks[1].Amount = 1;
        ratHunt.Tasks[1].QuestEnd = true;
        await stores.Quests.SaveAsync(RatHunt, ratHunt);

        // Map 77: the sage just above the start tile (14, 9), the elder just left of it.
        var town = new MapDefinition { Name = "Town".PadRight(20) };
        town.Npcs[1] = Sage;
        town.Tiles[14, 8].Type = (byte)TileType.NpcSpawn;
        town.Tiles[14, 8].Data1 = 1;
        town.Npcs[2] = Elder;
        town.Tiles[13, 9].Type = (byte)TileType.NpcSpawn;
        town.Tiles[13, 9].Data1 = 2;
        await stores.Maps.SaveAsync(77, town);

        await File.WriteAllTextAsync(Path.Combine(_server.DataDirectory, "switches.ini"), "[Switches]\r\nSwitch1Name=Door open\r\n");
        await File.WriteAllTextAsync(Path.Combine(_server.DataDirectory, "variables.ini"), "[Variables]\r\nVariable2Name=Rats killed\r\n");

        await _server.StartAsync();
    }

    public Task DisposeAsync() => _server.DisposeAsync().AsTask();

    private static EventDefinition Event(params SubEvent[] subEvents) =>
        new() { Name = VbString.ToFixed("Test", GameConstants.NameLength), SubEvents = [new SubEvent(), .. subEvents] };

    private static SubEvent Sub(EventCommand command, string[] text, params int[] data) => new()
    {
        Type = (int)command,
        Text = text.Length > 0 ? [string.Empty, .. text.Select(t => VbString.ToFixed(t, EventDefinition.TextLength))] : [],
        Data = data.Length > 0 ? [0, .. data] : [],
    };

    /// <summary>Faces the NPC and presses the attack key, which talks to friendly NPCs (the combat slice owns SendAttack).</summary>
    private static void Talk(GameClient client, Direction dir)
    {
        client.State.Me!.Dir = dir;
        client.World.SendPlayerDir();
        var attack = PacketWriter.ForMessage(ClientPacket.Attack);
        attack.WriteByte(0);
        client.Send(attack);
    }

    private Task<T> OnLoop<T>(Func<ClientSessions, T> action)
    {
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        return _server.Services.GetRequiredService<GameLoop>().InvokeAsync(() => action(sessions));
    }

    private static string Trimmed(string text) => VbString.TrimToNull(text);

    [Fact]
    public async Task AConversationShowsTextAndAMenuChoiceRoundTrips()
    {
        using var client = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(client, "erin", "Erin");
        var events = client.State.Events;
        var updates = new List<SubEvent>();
        var closed = false;
        client.EventSystem.ConversationUpdated += updates.Add;
        client.EventSystem.ConversationClosed += () => closed = true;

        Talk(client, Direction.Up);
        await client.WaitUntilAsync(() => updates.Count == 1);
        Assert.True(events.InConversation);
        Assert.Equal(EventCommand.Message, events.Current!.Command);
        Assert.Equal(1, events.CurrentIndex);
        Assert.Equal("Hello", Trimmed(events.Current.Text[1]));

        // A menu choice can't be picked on a message step.
        Assert.False(client.EventSystem.ChooseMenuOption(1));
        client.EventSystem.Continue();
        await client.WaitUntilAsync(() => updates.Count == 2);
        Assert.Equal(EventCommand.Menu, events.Current!.Command);
        Assert.Equal(2, events.CurrentIndex);
        Assert.Equal("What do you want?", Trimmed(events.Current.Text[1]));
        Assert.Equal(["Gem", "Leave"], events.MenuOptions.Select(Trimmed));
        Assert.Equal([0, 3, 6], events.Current.Data);

        // "Gem" goes to step 3, which gives the gem and moves on to "Enjoy".
        Assert.False(client.EventSystem.ChooseMenuOption(3));
        Assert.True(client.EventSystem.ChooseMenuOption(1));
        await client.WaitUntilAsync(() => updates.Count == 3);
        Assert.Equal(4, events.CurrentIndex);
        Assert.Equal("Enjoy", Trimmed(events.Current!.Text[1]));
        Assert.Equal(Gem, await OnLoop(s => s.Playing.Single().Character!.Inventory[1].ItemNum));

        client.EventSystem.Continue();
        await client.WaitUntilAsync(() => closed);
        Assert.False(events.InConversation);
        Assert.Equal(0, await OnLoop(s => s.Playing.Single().CurrentEvent));
    }

    [Fact]
    public async Task EventDataAndSwitchAndVariableNamesArrive()
    {
        using var client = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(client, "finn", "Finn");

        var received = 0;
        client.EventSystem.EventDataReceived += n => received = n;
        client.EventSystem.SendRequestEventData(SageEvent);
        await client.WaitUntilAsync(() => received == SageEvent);
        var sage = client.State.Events.Definitions[SageEvent];
        Assert.Equal("Test", Trimmed(sage.Name));
        Assert.Equal(7, sage.SubEvents.Length);
        Assert.Equal(EventCommand.Menu, sage.SubEvents[2].Command);
        Assert.Equal("Leave", Trimmed(sage.SubEvents[2].Text[3]));
        Assert.Equal([0, Gem, 1, 2], sage.SubEvents[3].Data);
        Assert.Empty(sage.SubEvents[5].Text);

        var names = false;
        client.EventSystem.SwitchesAndVariablesReceived += () => names = true;
        client.EventSystem.SendRequestSwitchesAndVariables();
        await client.WaitUntilAsync(() => names);
        Assert.Equal("Door open", client.State.Events.SwitchNames[1]);
        Assert.Equal(string.Empty, client.State.Events.SwitchNames[2]);
        Assert.Equal("Rats killed", client.State.Events.VariableNames[2]);
    }

    [Fact]
    public async Task AQuestArrivesIsAcceptedTrackedAndCompleted()
    {
        using var client = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(client, "gwen", "Gwen");
        var quests = client.State.Quests;

        // Quest definitions came with the game data.
        Assert.Equal("Rat Hunt", Trimmed(quests.Definitions[RatHunt].Name));
        Assert.Equal(Rat, quests.Definitions[RatHunt].Tasks[1].Npc);
        Assert.True(quests.Definitions[RatHunt].Tasks[1].QuestEnd);
        Assert.Equal(RatHunt, quests.Find("Rat Hunt"));

        QuestDialogue? dialogue = null;
        client.Quests.DialogueOpened += d => dialogue = d;
        Talk(client, Direction.Left);
        await client.WaitUntilAsync(() => dialogue is not null);
        Assert.Equal(new QuestDialogue(RatHunt, "Rat Hunt", "Kill a rat for me.", RatHunt), dialogue);

        // Accepting sends our progress, then StartQuest, which tracks the quest and points at the rat.
        Assert.True(client.Quests.AcceptOfferedQuest());
        Assert.False(client.Quests.AcceptOfferedQuest());
        await client.WaitUntilAsync(() => quests.TrackQuest == RatHunt);
        Assert.True(quests.InProgress(RatHunt));
        Assert.Equal(1, quests.Progress[RatHunt].ActualTask);
        Assert.Equal((1, Rat), (quests.TrackType, quests.TrackIndex));

        var completed = false;
        client.Quests.QuestCompleted += () => completed = true;
        dialogue = null;

        var combat = _server.Services.GetRequiredService<Combat>();
        await OnLoop(s =>
        {
            combat.NpcKilled!(s.Playing.Single(), Rat);
            return 0;
        });
        await client.WaitUntilAsync(() => completed && dialogue is not null);
        Assert.Equal("Well done!", dialogue!.Message);
        Assert.Equal(0, dialogue.OfferedQuest);
        Assert.Equal(0, quests.OfferedQuest);

        var logChanges = 0;
        client.Quests.QuestLogChanged += () => logChanges++;
        client.Quests.SendQuestLogUpdate();
        await client.WaitUntilAsync(() => logChanges > 0);
        Assert.True(quests.IsCompleted(RatHunt));
        Assert.Equal(0, quests.TrackQuest); // a completed quest stops being tracked
        Assert.Equal(0, quests.TrackIndex);
    }

    [Fact]
    public async Task PartyInviteAcceptUpdateVitalsAndLeave()
    {
        using var alice = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(alice, "alice", "Alice");
        using var bob = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(bob, "bob", "Bob");
        var aliceIndex = alice.State.MyIndex;
        var bobIndex = bob.State.MyIndex;

        // The party request goes to the player we've targeted (set by clicking them; the targeting slice owns that packet).
        await OnLoop(s =>
        {
            var source = s.Playing.Single(p => p.Name == "Alice");
            source.Target = bobIndex;
            source.TargetType = TargetType.Player;
            return 0;
        });

        string? inviter = null;
        bob.Party.Invited += name => inviter = name;
        alice.Party.SendPartyRequest();
        await bob.WaitUntilAsync(() => inviter is not null);
        Assert.Equal("Alice", inviter);

        var vitals = new List<int>();
        alice.Party.VitalsUpdated += vitals.Add;
        bob.Party.SendAcceptParty();
        foreach (var client in new[] { alice, bob })
        {
            await client.WaitUntilAsync(() => client.State.Party.MemberCount == 2);
            var party = client.State.Party;
            Assert.Equal(aliceIndex, party.Leader);
            Assert.Equal([0, aliceIndex, bobIndex, 0, 0, 0, 0, 0, 0], party.Members);
            Assert.True(party.Contains(bobIndex));
        }

        await alice.WaitUntilAsync(() => vitals.Contains(bobIndex) && vitals.Contains(aliceIndex));
        var maxHp = alice.State.PartyVitals.Max[bobIndex, (int)Vital.Hp];
        Assert.True(maxHp > 0);
        Assert.Equal(maxHp, alice.State.PartyVitals.Current[bobIndex, (int)Vital.Hp]);
        Assert.Equal(await OnLoop(s => s.Playing.Single(p => p.Name == "Bob").Character!.Vitals[(int)Vital.Hp]), maxHp);

        // Party chat (the server's "[Party] Alice: ..." reply is a PlayerMsg, which the chat slice handles).
        alice.Party.SendPartyChatMsg("hello team");

        var left = false;
        alice.Party.Updated += () => left = alice.State.Party.MemberCount == 0;
        bob.Party.SendPartyLeave();
        await alice.WaitUntilAsync(() => left);
        Assert.Equal(0, alice.State.Party.Leader);
        Assert.All(alice.State.Party.Members, m => Assert.Equal(0, m));
        Assert.False(alice.State.Party.Contains(bobIndex));
        Assert.Equal(0, await OnLoop(s => s.Playing.Sum(p => p.InParty)));
    }

    [Fact]
    public async Task JoiningAndLeavingADeathmatchTeam()
    {
        using var client = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(client, "rory", "Rory");
        var me = client.State.Me!;
        var teams = 0;
        client.Minigames.TeamChanged += i => teams += i == client.State.MyIndex ? 1 : 0;

        client.Minigames.SendTeamChoice(MinigameState.TeamBlue, 1);
        await client.WaitUntilAsync(() => me.CtfTeam == MinigameState.TeamBlue);

        // The leave button sends only the team (3); the server must accept it without a game mode, like VB6's did.
        client.Minigames.SendLeaveTeam();
        await client.WaitUntilAsync(() => me.CtfTeam == 0 && teams == 2);
        Assert.False(await OnLoop(s => s.Playing.Single().InDeathMatch));

        client.Minigames.SendCancelDM();
        client.Minigames.SendLaunchCtf();
        client.Minigames.SendTeamChoice(MinigameState.TeamRed, 2);
        await client.WaitUntilAsync(() => me.CtfTeam == MinigameState.TeamRed);
    }
}
