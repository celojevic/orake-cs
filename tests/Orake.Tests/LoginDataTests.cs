using Microsoft.Extensions.DependencyInjection;
using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.GameServer.Networking;
using Orake.GameServer.Content;

namespace Orake.Tests;

/// <summary>
/// What entering the game sends. VB6 sent every one of the 1000 events, each with its map key and event graphic as
/// packets of their own, and every recipe on every login: about 4000 packets and 800 KB, most of it empty entries.
/// </summary>
public sealed class LoginDataTests : IAsyncLifetime
{
    private readonly ClientTestServer _server = new();

    public Task InitializeAsync() => _server.StartAsync();

    public Task DisposeAsync() => _server.DisposeAsync().AsTask();

    [Fact]
    public async Task EnteringTheGameSendsOnlyTheEventsThatExistTheCharactersEventStatesAndNoCachedRecipes()
    {
        var content = _server.Services.GetRequiredService<GameContent>();
        content.Events[5].Name = Orake.Common.Text.VbString.ToFixed("Gate", GameConstants.NameLength);
        content.Events[5].Trigger = 1;
        content.Events[6].Name = new string(' ', GameConstants.NameLength); // how the VB6 data leaves unused events
        content.Recipes[3].Name = "Bread";
        content.Recipes[3].ResultItem = 12;
        var sessions = _server.Services.GetRequiredService<ClientSessions>();

        var cache = new InMemoryClientCache();
        using (var first = await _server.ConnectAsync(cache))
        {
            await ClientTestServer.CreateAndEnterAsync(first, "dora", "Dora");
            Assert.Equal("Bread", first.State.Items.Recipes[3].Name);
            var character = sessions.Playing.Single().Character!;
            character.EventOpen[7] = 1;
            character.EventGraphic[9] = 2;
        }

        await WaitAsync(() => !sessions.All.Any());

        using var again = await _server.ConnectAsync(cache);
        var characterScreen = false;
        again.Events.CharacterScreen += () => characterScreen = true;
        again.Login.SendLogin("dora", "secret");
        await again.WaitUntilAsync(() => characterScreen);

        var received = new Dictionary<ServerPacket, int>();
        again.Events.PacketHandled += p => received[p] = received.GetValueOrDefault(p) + 1;
        again.Login.SendRequestUseChar(1);
        await again.WaitUntilAsync(() => again.State.InGame && again.State.CanMove);

        Assert.Equal(0, received.GetValueOrDefault(ServerPacket.MapKey));
        Assert.Equal(0, received.GetValueOrDefault(ServerPacket.EventGraphic));
        Assert.Equal(1, received.GetValueOrDefault(ServerPacket.EventData)); // only event 5 exists
        Assert.Equal(0, received.GetValueOrDefault(ServerPacket.UpdateRecipe)); // the client has them cached
        Assert.True(received.Values.Sum() < 100, $"{received.Values.Sum()} packets");

        Assert.Equal("Gate", again.State.Events.Definitions[5].Name.Trim());
        Assert.Equal(1, again.State.Events.Definitions[5].Trigger);
        Assert.Equal(1, again.State.Items.EventOpen[7]);
        Assert.Equal(2, again.State.Events.Graphics[9]);
        Assert.Equal("Bread", again.State.Items.Recipes[3].Name);
        Assert.Equal(12, again.State.Items.Recipes[3].ResultItem);
    }

    [Fact]
    public async Task ALoginWithoutFeaturesGetsTheVb6Packets()
    {
        using var client = await _server.ConnectAsync();
        var received = new Dictionary<ServerPacket, int>();
        client.Events.PacketHandled += p => received[p] = received.GetValueOrDefault(p) + 1;
        var characterScreen = false;
        client.Events.CharacterScreen += () => characterScreen = true;
        client.Login.SendNewAccount("vbsix", "secret", "vbsix@example.com", features: ClientFeatures.None);
        await client.WaitUntilAsync(() => characterScreen);
        var newCharacterScreen = false;
        client.Events.NewCharacterScreen += () => newCharacterScreen = true;
        client.Login.SendRequestNewChar(1);
        await client.WaitUntilAsync(() => newCharacterScreen);
        client.Login.SendAddChar("Vbsix", Sex.Male, 1, 0);
        await client.WaitUntilAsync(() => client.State.InGame && client.State.CanMove);

        Assert.Equal(GameConstants.MaxEvents, received.GetValueOrDefault(ServerPacket.MapKey));
        Assert.Equal(GameConstants.MaxEvents, received.GetValueOrDefault(ServerPacket.EventData));
        Assert.Equal(0, received.GetValueOrDefault(ServerPacket.Bundle));
    }

    [Fact]
    public async Task LoggingOutAndStraightBackInReachesTheCharacterScreen()
    {
        using (var first = await _server.ConnectAsync())
        {
            await ClientTestServer.CreateAndEnterAsync(first, "erin", "Erin");
            Assert.True(first.Session.Logout());
        }

        using var again = await _server.ConnectAsync();
        string? alert = null;
        again.Events.Alert += m => alert = m;
        var characterScreen = false;
        again.Events.CharacterScreen += () => characterScreen = true;
        again.Login.SendLogin("erin", "secret");
        await again.WaitUntilAsync(() => characterScreen || alert is not null);
        Assert.Null(alert);
    }

    [Fact]
    public void ABundleUnpacksToThePacketsPutIn()
    {
        var packets = new[] { new byte[] { 1, 0, 0, 0, 7 }, new byte[] { 2, 0, 0, 0 }, Enumerable.Repeat((byte)9, 5000).ToArray() };
        var frames = packets.SelectMany(p => Orake.Common.Networking.FrameDecoder.Frame(p)).ToArray();
        var bundle = Orake.Common.Networking.PacketBundle.Pack(frames, frames.Length).ToArray();
        Assert.True(bundle.Length < 200, $"{bundle.Length} bytes");

        var reader = new Orake.Common.Networking.PacketReader(bundle);
        Assert.Equal((int)ServerPacket.Bundle, reader.ReadInt32());
        var unpacked = Orake.Common.Networking.PacketBundle.Unpack(reader);
        Assert.Equal(packets, unpacked);
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out.");
            await Task.Delay(20);
        }
    }
}
