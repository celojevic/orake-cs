using Microsoft.Extensions.DependencyInjection;
using Orake.Client.Core;
using Orake.Client.Core.Features;
using Orake.Common.Game;
using Orake.Common.Text;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.Tests;

/// <summary>
/// The DevSuite's editor packets in the client core (<see cref="EditorFeature"/>) against a real game server: opening
/// each editor, and every kind of save reaching the server and the other players.
/// </summary>
public sealed class ClientEditorsTests : IAsyncLifetime
{
    private readonly ClientTestServer _server = new();

    public Task InitializeAsync() => _server.StartAsync();

    public Task DisposeAsync() => _server.DisposeAsync().AsTask();

    [Fact]
    public async Task EditorsOpenForDevelopersOnly()
    {
        using var dev = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(dev, "dev", "Dev");
        var opened = new List<EditorKind>();
        dev.Editors.EditorOpened += opened.Add;

        // A player asks for every editor and gets none.
        foreach (var kind in Enum.GetValues<EditorKind>())
        {
            dev.Editors.SendRequestEdit(kind);
        }

        await RoundTripAsync(dev);
        Assert.Empty(opened);

        await SetAccessAsync("Dev", AccessLevel.Developer);
        foreach (var kind in Enum.GetValues<EditorKind>())
        {
            dev.Editors.SendRequestEdit(kind);
        }

        await dev.WaitUntilAsync(() => opened.Count == Enum.GetValues<EditorKind>().Length);
        Assert.Equal(Enum.GetValues<EditorKind>(), opened);
    }

    [Fact]
    public async Task SavedRecordsReachTheOtherPlayers()
    {
        using var dev = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(dev, "dev", "Dev");
        using var bob = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(bob, "bob", "Bob");
        await SetAccessAsync("Dev", AccessLevel.Developer);

        dev.State.Items.Definitions[5].Name = VbString.ToFixed("Saved Sword", GameConstants.NameLength);
        dev.State.Items.Definitions[5].Data2 = 42;
        dev.State.Npcs[7].Name = VbString.ToFixed("Saved Npc", GameConstants.NameLength);
        dev.State.Items.Shops[2].Name = VbString.ToFixed("Saved Shop", GameConstants.NameLength);
        dev.State.Spells[3].Name = VbString.ToFixed("Saved Spell", GameConstants.NameLength);
        dev.State.Resources[4].Name = VbString.ToFixed("Saved Rock", GameConstants.NameLength);
        dev.State.Animations[6].Name = VbString.ToFixed("Saved Flash", GameConstants.NameLength);
        dev.State.Pets[1].Name = VbString.ToFixed("Saved Pet", GameConstants.NameLength);
        dev.State.Quests.Definitions[2] ??= new QuestDefinition();
        dev.State.Quests.Definitions[2].Name = VbString.ToFixed("Saved Quest", GameConstants.NameLength);
        dev.State.Items.Recipes[3].Name = "Saved Recipe";
        dev.State.Items.Recipes[3].ResultItem = 5;

        var revision = dev.Editors.BumpRevision(DataRevision.Item);
        Assert.Equal(dev.State.DataRevisions[(int)DataRevision.Item], revision);
        dev.Editors.SendSave(DataRevision.Item, 5);
        dev.Editors.BumpRevision(DataRevision.Npc);
        dev.Editors.SendSave(DataRevision.Npc, 7);
        dev.Editors.BumpRevision(DataRevision.Shop);
        dev.Editors.SendSave(DataRevision.Shop, 2);
        dev.Editors.BumpRevision(DataRevision.Spell);
        dev.Editors.SendSave(DataRevision.Spell, 3);
        dev.Editors.BumpRevision(DataRevision.Resource);
        dev.Editors.SendSave(DataRevision.Resource, 4);
        dev.Editors.BumpRevision(DataRevision.Animation);
        dev.Editors.SendSave(DataRevision.Animation, 6);
        dev.Editors.BumpRevision(DataRevision.Pet);
        dev.Editors.SendSave(DataRevision.Pet, 1);
        dev.Editors.BumpRevision(DataRevision.Quest);
        dev.Editors.SendSave(DataRevision.Quest, 2);
        dev.Editors.BumpRevision(DataRevision.Recipe);
        dev.Editors.SendSave(DataRevision.Recipe, 3);

        await bob.WaitUntilAsync(() =>
            Name(bob.State.Items.Definitions[5].Name) == "Saved Sword"
            && Name(bob.State.Npcs[7].Name) == "Saved Npc"
            && Name(bob.State.Items.Shops[2].Name) == "Saved Shop"
            && Name(bob.State.Spells[3].Name) == "Saved Spell"
            && Name(bob.State.Resources[4].Name) == "Saved Rock"
            && Name(bob.State.Animations[6].Name) == "Saved Flash"
            && Name(bob.State.Pets[1].Name) == "Saved Pet"
            && Name(bob.State.Quests.Definitions[2]?.Name) == "Saved Quest"
            && bob.State.Items.Recipes[3].Name == "Saved Recipe");
        Assert.Equal(42, bob.State.Items.Definitions[5].Data2);
        Assert.Equal(5, bob.State.Items.Recipes[3].ResultItem);

        var world = _server.Services.GetRequiredService<GameWorld>();
        var loop = _server.Services.GetRequiredService<GameLoop>();
        Assert.Equal(revision, await loop.InvokeAsync(() => world.DataRevisions[(int)DataRevision.Item]));
    }

    [Fact]
    public void BumpingTheRevisionWrapsToOneAtTheIntegerLimit()
    {
        using var client = new GameClient();
        client.State.DataRevisions[(int)DataRevision.Npc] = 41;
        Assert.Equal(42, client.Editors.BumpRevision(DataRevision.Npc));
        client.State.DataRevisions[(int)DataRevision.Npc] = short.MaxValue;
        Assert.Equal(1, client.Editors.BumpRevision(DataRevision.Npc));
        Assert.Equal(1, client.State.DataRevisions[(int)DataRevision.Npc]);
    }

    [Fact]
    public async Task ASavedMapComesBackWithTheNextRevision()
    {
        using var dev = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(dev, "dev", "Dev");
        await SetAccessAsync("Dev", AccessLevel.Mapper);
        var oldRevision = dev.State.Map.Revision;
        var mapNumber = dev.State.MapNumber;

        var map = dev.State.Map;
        map.Name = VbString.ToFixed("Edited Map", GameConstants.NameLength);
        map.Tiles[2, 3].Layers[1].Tileset = 4;
        map.Tiles[2, 3].Layers[1].X = 5;
        map.Tiles[2, 3].Data4 = "sign text";
        map.Npcs[1] = 9;
        map.FreePvp = 1;
        dev.Editors.SendMap();

        await dev.WaitUntilAsync(() => dev.State.Map.Revision == oldRevision + 1 && !dev.State.GettingMap);
        Assert.NotSame(map, dev.State.Map);
        Assert.Equal("Edited Map", Name(dev.State.Map.Name));
        Assert.Equal(4, dev.State.Map.Tiles[2, 3].Layers[1].Tileset);
        Assert.Equal(5, dev.State.Map.Tiles[2, 3].Layers[1].X);
        Assert.Equal("sign text", dev.State.Map.Tiles[2, 3].Data4.Trim());
        Assert.Equal(9, dev.State.Map.Npcs[1]);
        Assert.Equal(1, dev.State.Map.FreePvp);
        Assert.Equal(mapNumber, dev.State.MapNumber);
    }

    [Fact]
    public async Task CancellingTheMapEditorLoadsTheMapAgain()
    {
        using var dev = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(dev, "dev", "Dev");
        await SetAccessAsync("Dev", AccessLevel.Mapper);
        var original = dev.State.Map;
        var tileset = original.Tiles[2, 3].Layers[1].Tileset;
        var name = original.Name;
        original.Tiles[2, 3].Layers[1].Tileset = tileset + 7;
        original.Name = VbString.ToFixed("Not Saved", GameConstants.NameLength);
        var loaded = 0;
        dev.Events.MapLoaded += () => loaded++;

        dev.Editors.SendCancelMap();

        await dev.WaitUntilAsync(() => loaded == 1 && !dev.State.GettingMap);
        Assert.NotSame(original, dev.State.Map);
        Assert.Equal(tileset, dev.State.Map.Tiles[2, 3].Layers[1].Tileset);
        Assert.Equal(name, dev.State.Map.Name);
    }

    [Fact]
    public async Task ASavedEventReachesTheOtherPlayers()
    {
        using var dev = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(dev, "dev", "Dev");
        using var bob = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(bob, "bob", "Bob");
        await SetAccessAsync("Dev", AccessLevel.Developer);

        var e = new EventDefinition { Name = VbString.ToFixed("Saved Event", GameConstants.NameLength), Trigger = 1 };
        e.Graphic[2] = 11;
        e.SubEvents = GameConstants.OneBased<SubEvent>(2);
        e.SubEvents[1].Type = (int)EventCommand.Message;
        e.SubEvents[1].Text = ["", "Hello there"];
        e.SubEvents[1].Data = [0, 3];
        e.SubEvents[2].Type = (int)EventCommand.Message;
        e.SubEvents[2].Text = ["", "Bye"];
        dev.State.Events.Definitions[4] = e;
        dev.Editors.SendSaveEvent(4);

        await bob.WaitUntilAsync(() => Name(bob.State.Events.Definitions[4]?.Name) == "Saved Event");
        var got = bob.State.Events.Definitions[4]!;
        Assert.Equal(1, got.Trigger);
        Assert.Equal(11, got.Graphic[2]);
        Assert.Equal(2, got.SubEvents.Length - 1);
        Assert.Equal("Hello there", got.SubEvents[1].Text[1].Trim());
        Assert.Equal(3, got.SubEvents[1].Data[1]);
        Assert.Equal("Bye", got.SubEvents[2].Text[1].Trim());
    }

    [Fact]
    public async Task SavedNewsIsWrittenByTheServer()
    {
        using var dev = await _server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(dev, "dev", "Dev");
        await SetAccessAsync("Dev", AccessLevel.Developer);

        dev.Editors.SendEditNews("  Fresh news  ");
        var path = Path.Combine(_server.DataDirectory, "news.txt");
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!File.Exists(path) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.Equal("Fresh news\r\n", await File.ReadAllTextAsync(path));
    }

    private static string Name(string? fixedName) => VbString.Trim(fixedName ?? string.Empty);

    /// <summary>Everything sent before this has been handled once the ping comes back.</summary>
    private static async Task RoundTripAsync(GameClient client)
    {
        var back = false;
        client.Session.PingMeasured += _ => back = true;
        client.Session.SendCheckPing();
        await client.WaitUntilAsync(() => back);
    }

    private async Task SetAccessAsync(string name, AccessLevel access)
    {
        var loop = _server.Services.GetRequiredService<GameLoop>();
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        await loop.InvokeAsync(() => sessions.Playing.Single(s => s.Name == name).Account!.Access = (byte)access);
    }
}
