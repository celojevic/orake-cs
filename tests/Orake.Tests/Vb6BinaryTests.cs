using Orake.Common.Game;
using Orake.Common.Persistence;

namespace Orake.Tests;

public class Vb6BinaryTests
{
    [Fact]
    public void PrimitivesUseVb6PutLayout()
    {
        var record = new Sample { Flag = true, Short = -2, Long = 0x01020304, Fixed = "ab", Text = "xyz" };

        Assert.Equal(
            new byte[]
            {
                0xFF, 0xFF,                                  // Boolean True = -1 (2 bytes)
                0xFE, 0xFF,                                  // Integer
                4, 3, 2, 1,                                  // Long
                (byte)'a', (byte)'b', (byte)' ', (byte)' ',  // String * 4, space padded
                3, 0, (byte)'x', (byte)'y', (byte)'z',       // variable String in a UDT: UInt16 length + bytes
            },
            Vb6Binary.Write(record));
    }

    [Fact]
    public void ReadingPastTheEndYieldsZeros()
    {
        var record = Vb6Binary.Read<Sample>(new byte[] { 0xFF, 0xFF, 5 });

        Assert.True(record.Flag);
        Assert.Equal(5, record.Short);
        Assert.Equal(0, record.Long);
        Assert.Equal("\0\0\0\0", record.Fixed);
        Assert.Equal(string.Empty, record.Text);
    }

    // Expected sizes are worked out by hand from the VB6 type definitions; any missing, extra or
    // mis-sized field changes them.
    [Theory]
    [InlineData(typeof(RandomItemStats), 112)]
    [InlineData(typeof(PlayerPet), 144)]
    [InlineData(typeof(Character), 17_280)]
    [InlineData(typeof(Account), 52_760)]
    [InlineData(typeof(Bank), 11_880)]
    [InlineData(typeof(ItemDefinition), 879)]
    [InlineData(typeof(NpcDefinition), 410)]
    [InlineData(typeof(SpellDefinition), 397)]
    [InlineData(typeof(MapDefinition), 45_061)]
    public void RecordSizesMatchVb6Layout(Type type, int expectedSize)
    {
        var record = (IVb6Record)Activator.CreateInstance(type)!;
        Assert.Equal(expectedSize, Vb6Binary.Write(record).Length);
    }

    [Fact]
    public void AccountRoundTripsThroughFileFormat()
    {
        var account = new Account { Login = "bob".PadRight(12), Access = 4, MacAddress = "AA-BB", PoisonWarsTimer = 7 };
        account.Characters[3].Name = "Hero".PadRight(12);
        account.Characters[3].Stats[(int)Stat.Slayer] = 99;
        account.Characters[3].Switches[0] = 1;
        account.Characters[3].Friends[50] = "Alice".PadRight(20);
        account.Characters[3].Pet.Alive = true;
        account.BlockedPlayers[50] = "troll".PadRight(12);

        var bytes = Vb6Binary.Write(account);
        var copy = Vb6Binary.Read<Account>(bytes);

        Assert.Equal("bob", copy.LoginName);
        Assert.Equal(99, copy.Characters[3].Stats[(int)Stat.Slayer]);
        Assert.Equal(1, copy.Characters[3].Switches[0]);
        Assert.Equal("Alice".PadRight(20), copy.Characters[3].Friends[50]);
        Assert.True(copy.Characters[3].Pet.Alive);
        Assert.Equal("AA-BB", copy.MacAddress);
        Assert.Equal(bytes, Vb6Binary.Write(copy));
    }

    [Fact]
    public void MapTileGridFollowsStoredSize()
    {
        var map = new MapDefinition { Name = "Town".PadRight(20) };
        map.Tiles[24, 18].Data4 = "warp";
        map.Tiles[3, 4].Layers[2].X = 5;
        map.Tiles[3, 4].Layers[2].Y = 6;
        map.Tiles[3, 4].Layers[2].Tileset = 7;
        map.Tiles[3, 4].Layers[GameConstants.MapLayerCount].Tileset = 9;
        map.Npcs[30] = 12;
        var copy = Vb6Binary.Read<MapDefinition>(Vb6Binary.Write(map));
        Assert.Equal("warp", copy.Tiles[24, 18].Data4);
        Assert.Equal((5, 6, 7), (copy.Tiles[3, 4].Layers[2].X, copy.Tiles[3, 4].Layers[2].Y, copy.Tiles[3, 4].Layers[2].Tileset));
        Assert.Equal(9, copy.Tiles[3, 4].Layers[GameConstants.MapLayerCount].Tileset);
        Assert.Equal(0, copy.Tiles[3, 5].Layers[2].Tileset);
        Assert.Equal(12, copy.Npcs[30]);

        var small = new MapDefinition();
        var smallBytes = Vb6Binary.Write(small);
        smallBytes[163] = 1; // MaxX
        smallBytes[164] = 1; // MaxY
        var resized = Vb6Binary.Read<MapDefinition>(smallBytes);
        Assert.Equal(2, resized.Tiles.GetLength(0));
        Assert.Equal(2, resized.Tiles.GetLength(1));
    }

    [Fact]
    public void EventsStoreCountedSubEvents()
    {
        var evt = new EventDefinition
        {
            Name = "Door".PadRight(20),
            SubEvents = GameConstants.OneBased<SubEvent>(2),
            Trigger = 1,
        };
        evt.SubEvents[2].Type = (int)EventCommand.Warp;
        evt.SubEvents[2].Data = [0, 5, 10, 12];
        evt.SubEvents[1].Text = [string.Empty, "Hello".PadRight(250)];

        var bytes = Vb6Binary.Write(evt);
        var copy = Vb6Binary.Read<EventDefinition>(bytes);

        Assert.True(copy.HasSubEvents);
        Assert.Equal(EventCommand.Warp, copy.SubEvents[2].Command);
        Assert.Equal([0, 5, 10, 12], copy.SubEvents[2].Data);
        Assert.Equal("Hello".PadRight(250), copy.SubEvents[1].Text[1]);
        Assert.Equal(1, copy.Trigger);
        Assert.Equal(bytes, Vb6Binary.Write(copy));

        var empty = Vb6Binary.Read<EventDefinition>(Vb6Binary.Write(new EventDefinition()));
        Assert.False(empty.HasSubEvents);
    }

    [Fact]
    public void MarketWritesDynamicArrayDescriptor()
    {
        var bytes = Vb6Binary.Write(new GameMarket());

        // Int16 dimension count, Int32 element count, Int32 lower bound, then 1000 listings of 66 bytes.
        Assert.Equal(new byte[] { 1, 0, 0xE8, 3, 0, 0, 1, 0, 0, 0 }, bytes[..10]);
        Assert.Equal(10 + (1000 * 66), bytes.Length);
        Assert.Equal(1000, Vb6Binary.Read<GameMarket>(bytes).Listings.Length - 1);
    }

    private sealed class Sample : IVb6Record
    {
        public bool Flag;
        public short Short;
        public int Long;
        public string Fixed = string.Empty;
        public string Text = string.Empty;

        public void Visit(IVb6Visitor v)
        {
            v.Boolean(ref Flag);
            v.Int16(ref Short);
            v.Int32(ref Long);
            v.FixedString(ref Fixed, 4);
            v.String(ref Text);
        }
    }
}
