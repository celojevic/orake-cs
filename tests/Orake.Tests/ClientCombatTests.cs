using Microsoft.Extensions.DependencyInjection;
using Orake.Client.Core;
using Orake.Client.Core.Features;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.GameServer;
using Orake.GameServer.Networking;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

/// <summary>
/// The client core's combat slice against a real server: NPCs, attacking, targeting, spells, the hotbar, pets,
/// resources and animations. Packet layouts on the client side come from the VB6 client source.
/// </summary>
public sealed class ClientCombatTests : IAsyncLifetime
{
    private const int Rat = 1;
    private const int Dummy = 2;
    private const int Sheep = 3;
    private const int Heal = 1;
    private const int Whistle = 1;
    private const int Wolf = 1;
    private const int Tree = 1;
    private const int Sparkle = 1;
    private const int WhistleSlot = 5;

    // Map NPC slots on map 77 (the start map; players start at 14, 9).
    private const int DummySlot = 1;
    private const int RatSlot = 2;
    private const int SheepSlot = 3;

    private readonly ClientTestServer _server = new();

    public Task InitializeAsync() => _server.StartAsync(PrepareData);

    public Task DisposeAsync() => _server.DisposeAsync().AsTask();

    private static void PrepareData(string dataDirectory)
    {
        var stores = new LegacyGameContentStores(new LegacyFileLayout(dataDirectory));
        Task.WaitAll(
            stores.Npcs.SaveAsync(Rat, new NpcDefinition { Name = "Rat".PadRight(20), Hp = 1, Behaviour = 1, Level = 1, SpawnSecs = 3600, Sprite = 4 }),
            stores.Npcs.SaveAsync(Dummy, new NpcDefinition { Name = "Dummy".PadRight(20), Hp = 1000, Behaviour = 1, Level = 1, Damage = 1, SpawnSecs = 3600 }),
            stores.Npcs.SaveAsync(Sheep, new NpcDefinition { Name = "Sheep".PadRight(20), Hp = 10, Behaviour = 2, Level = 1, SpawnSecs = 3600 }),
            stores.Spells.SaveAsync(Heal, new SpellDefinition { Name = "Heal".PadRight(20), Type = (byte)SpellType.HealHp, Vital = 10, CooldownTime = 30 }),
            stores.Items.SaveAsync(Whistle, new ItemDefinition { Name = "Whistle".PadRight(20), Type = (byte)ItemType.Pet, Data1 = Wolf }),
            stores.Pets.SaveAsync(Wolf, new PetDefinition { Name = "Wolf".PadRight(20), Sprite = 3, Health = 50, Mana = 10, Level = 5, StatType = 1, Range = 3 }),
            stores.Resources.SaveAsync(Tree, new ResourceDefinition { Name = "Oak".PadRight(20), Health = 5, ResourceImage = 2 }),
            stores.Animations.SaveAsync(Sparkle, new AnimationDefinition { Name = "Sparkle".PadRight(20) }));

        // The dummy is walled in below the start tile, the rat above it, the sheep in a two-tile pen it can wander in.
        var town = new MapDefinition { Name = "Town".PadRight(20) };
        PlaceNpc(town, DummySlot, Dummy, 14, 10, (13, 10), (15, 10), (14, 11));
        PlaceNpc(town, RatSlot, Rat, 14, 8, (13, 8), (15, 8), (14, 7));
        PlaceNpc(town, SheepSlot, Sheep, 3, 3, (2, 3), (5, 3), (3, 2), (4, 2), (3, 4), (4, 4));
        town.Tiles[20, 15].Type = (byte)TileType.Resource;
        town.Tiles[20, 15].Data1 = Tree;
        stores.Maps.SaveAsync(77, town).GetAwaiter().GetResult();

        static void PlaceNpc(MapDefinition map, int slot, int npc, int x, int y, params (int X, int Y)[] walls)
        {
            map.Npcs[slot] = npc;
            map.Tiles[x, y].Type = (byte)TileType.NpcSpawn;
            map.Tiles[x, y].Data1 = slot;
            foreach (var (wx, wy) in walls)
            {
                map.Tiles[wx, wy].Type = (byte)TileType.Blocked;
            }
        }
    }

    private Task<T> OnLoop<T>(Func<ClientSession, T> action)
    {
        var loop = _server.Services.GetRequiredService<GameLoop>();
        var sessions = _server.Services.GetRequiredService<ClientSessions>();
        return loop.InvokeAsync(() => action(sessions.Playing.Single()));
    }

    private static async Task<GameClient> EnterAsync(ClientTestServer server, string login, string name)
    {
        var client = await server.ConnectAsync();
        await ClientTestServer.CreateAndEnterAsync(client, login, name);
        return client;
    }

    [Fact]
    public async Task NpcsArriveMoveAndCanBeAttackedTargetedAndKilled()
    {
        using var client = await EnterAsync(_server, "erin", "Erin");
        var state = client.State;

        // Definitions and the map's NPCs arrived (raw VB6 records, then MapNpcData), and MapDone set the high index.
        await client.WaitUntilAsync(() => state.Npcs[Rat].Name.Trim() == "Rat" && state.MapNpcs[RatSlot].Num == Rat);
        Assert.Equal("Dummy", state.Npcs[Dummy].Name.Trim());
        Assert.Equal(1000, state.Npcs[Dummy].Hp);
        Assert.Equal(4, state.Npcs[Rat].Sprite);
        Assert.Equal((14, 8), (state.MapNpcs[RatSlot].X, state.MapNpcs[RatSlot].Y));
        Assert.Equal(1000, state.MapNpcs[DummySlot].Hp);
        Assert.Equal(SheepSlot, state.MapNpcs.HighIndex);
        Assert.Same(state.Npcs[Rat], client.Npcs.DefinitionAt(RatSlot));

        // Our vitals arrived.
        var me = state.Combat.Players[state.MyIndex];
        Assert.True(me.MaxHp > 0);
        Assert.Equal(me.MaxHp, me.Hp);

        // The sheep wanders inside its pen.
        var sheep = state.MapNpcs[SheepSlot];
        var sheepMoved = false;
        client.Events.PacketHandled += p => sheepMoved |= p == ServerPacket.NpcMove;
        await client.WaitUntilAsync(() => sheepMoved, TimeSpan.FromSeconds(30));
        Assert.Equal(3, sheep.Y);
        Assert.InRange(sheep.X, 3, 4);

        // Clicking the rat targets it.
        client.Combat.SendSearch(14, 8);
        await client.WaitUntilAsync(() => state.Combat.Target == RatSlot);
        Assert.Equal(TargetType.Npc, state.Combat.TargetType);

        // Hitting the dummy lowers its HP.
        state.Me!.Dir = Direction.Down;
        client.World.SendPlayerDir();
        await client.WaitUntilAsync(
            () =>
            {
                client.Combat.Attack();
                return state.MapNpcs[DummySlot].Hp < 1000;
            },
            TimeSpan.FromSeconds(15));
        Assert.True(me.Attacking);

        // Hitting the rat kills it; the slot is cleared and experience comes in.
        var died = 0;
        client.Npcs.NpcDied += slot => died = slot;
        state.Me.Dir = Direction.Up;
        client.World.SendPlayerDir();
        await client.WaitUntilAsync(
            () =>
            {
                client.Combat.Attack();
                return died == RatSlot;
            },
            TimeSpan.FromSeconds(15));
        Assert.Equal(0, state.MapNpcs[RatSlot].Num);
        await client.WaitUntilAsync(() => state.Combat.StatExp.Sum() > 0);
        Assert.True(state.Combat.Info.AttackDamage > 0);
    }

    [Fact]
    public async Task SpellsAreLearnedPutOnTheHotbarAndCast()
    {
        using var client = await EnterAsync(_server, "ivy", "Ivy");
        var state = client.State;
        await client.WaitUntilAsync(() => state.Spells[Heal].Name.Trim() == "Heal");
        Assert.Equal(30, state.Spells[Heal].CooldownTime);

        // Learned (as a spell book would teach it); opening the spell book asks for the list.
        await OnLoop(s => s.Character!.Spells[1] = Heal);
        client.Spells.SendRequestSpells();
        await client.WaitUntilAsync(() => state.Combat.PlayerSpells[1].Spell == Heal);

        // Drag it onto hotbar slot 3.
        client.Spells.SendHotbarChange(SpellFeature.HotbarSpell, 1, 3);
        await client.WaitUntilAsync(() => state.Combat.Hotbar[3].Slot == Heal);
        Assert.Equal(SpellFeature.HotbarSpell, state.Combat.Hotbar[3].SlotType);

        // Using the hotbar slot casts the spell; the server starts the cooldown.
        client.Spells.UseHotbar(3);
        Assert.Equal(1, state.Combat.SpellBuffer);
        await client.WaitUntilAsync(() => state.Combat.IsCoolingDown(1));

        // A second cast is refused on the client while cooling down.
        var notices = new List<string>();
        client.Spells.Notice += notices.Add;
        client.Spells.Update();
        Assert.False(client.Spells.CastSpell(1));
        Assert.Equal(["Spell has not cooled down yet!"], notices);

        // Once the cooldown has passed, Update ends it.
        client.Spells.Update(Environment.TickCount64 + 31_000);
        Assert.False(state.Combat.IsCoolingDown(1));
        Assert.Equal(0, state.Combat.SpellBuffer);
    }

    [Fact]
    public async Task PetsAreSummonedFromTheHotbarAndCommanded()
    {
        using var client = await EnterAsync(_server, "tamer", "Tamer");
        var state = client.State;
        await client.WaitUntilAsync(() => state.Pets[Wolf].Name.Trim() == "Wolf");
        Assert.Equal(50, state.Pets[Wolf].Health);

        await OnLoop(s =>
        {
            s.Character!.Inventory[WhistleSlot].ItemNum = Whistle;
            s.Character.Inventory[WhistleSlot].Value = 1;
            return 0;
        });

        // Put the whistle on the hotbar and use it.
        client.Spells.SendHotbarChange(SpellFeature.HotbarItem, WhistleSlot, 1);
        await client.WaitUntilAsync(() => state.Combat.Hotbar[1].Slot == Whistle);
        client.Spells.UseHotbar(1);

        var pet = state.Me!.Pet;
        await client.WaitUntilAsync(() => pet.Alive);
        Assert.Equal("Wolf", pet.Name.Trim());
        Assert.Equal(50, pet.MaxHp);

        // The pet wanders off on its own; its moves arrive as longs.
        var (startX, startY) = (pet.X, pet.Y);
        await client.WaitUntilAsync(() => pet.X != startX || pet.Y != startY, TimeSpan.FromSeconds(20));
        Assert.True(Math.Abs(pet.X - startX) + Math.Abs(pet.Y - startY) == 1);

        client.Pets.SendPetBehaviour(PetFeature.DoNothing);
        Assert.Equal(PetFeature.DoNothing, pet.AttackBehaviour);
        Assert.Equal(PetFeature.DoNothing, await EventuallyOnLoop(s => s.Character!.Pet.AttackBehaviour, b => b == PetFeature.DoNothing));

        client.Pets.SendReleasePet();
        Assert.False(await EventuallyOnLoop(s => s.Character!.Pet.Alive, alive => !alive));
    }

    [Fact]
    public async Task ResourcesAndAnimationsArrive()
    {
        using var client = await EnterAsync(_server, "woody", "Woody");
        var state = client.State;
        await client.WaitUntilAsync(() => state.Resources[Tree].Name.Trim() == "Oak" && state.MapResources.Initialized);
        Assert.Equal(5, state.Resources[Tree].Health);
        Assert.Equal(1, state.MapResources.Count);
        Assert.Equal(0, client.Resources.NodeAt(20, 15)!.State);
        Assert.Null(client.Resources.NodeAt(1, 1));

        await client.WaitUntilAsync(() => state.Animations[Sparkle].Name.Trim() == "Sparkle");

        // Animations sent by the server land in the instance ring.
        var packets = _server.Services.GetRequiredService<Orake.GameServer.World.GamePackets>();
        await OnLoop(s =>
        {
            packets.Animation(s.Character!.Map, Sparkle, 3, 4, TargetType.Player, s.Slot);
            return 0;
        });
        await client.WaitUntilAsync(() => state.Visuals.AnimationIndex == 1);
        var instance = state.Visuals.Animations[1];
        Assert.Equal((Sparkle, 3, 4, TargetType.Player, state.MyIndex), (instance.Animation, instance.X, instance.Y, instance.LockType, instance.LockIndex));
        Assert.True(instance.Used[0] && instance.Used[1]);
    }

    [Fact]
    public async Task ContentIsSentAgainWhenTheCacheCannotHoldIt()
    {
        // The default cache keeps maps and revisions but not content records; a second login must still get them.
        var cache = new Orake.Client.Core.State.InMemoryClientCache();
        using (var first = await _server.ConnectAsync(cache))
        {
            await ClientTestServer.CreateAndEnterAsync(first, "carol", "Carol");
            await first.WaitUntilAsync(() => first.State.Npcs[Rat].Name.Trim() == "Rat");
        }

        using var again = await _server.ConnectAsync(cache);
        var characterScreen = false;
        again.Events.CharacterScreen += () => characterScreen = true;
        again.Login.SendLogin("carol", "secret");
        await again.WaitUntilAsync(() => characterScreen);
        again.Login.SendRequestUseChar(1);
        await again.WaitUntilAsync(() => again.State.InGame && again.State.Npcs[Rat].Name.Trim() == "Rat" && again.State.Spells[Heal].Name.Trim() == "Heal");
    }

    private async Task<T> EventuallyOnLoop<T>(Func<ClientSession, T> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var value = await OnLoop(read);
            if (done(value) || DateTime.UtcNow > deadline)
            {
                return value;
            }

            await Task.Delay(20);
        }
    }
}
