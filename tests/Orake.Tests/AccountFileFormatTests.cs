using System.Text;
using Orake.Common.Game;
using Orake.Common.Persistence;
using Orake.Storage.LegacyFiles;

namespace Orake.Tests;

/// <summary>Account files from before 2.1.0 (300 quests, 12 equipment slots, 35 spells, 1000 switches) still load.</summary>
public sealed class AccountFileFormatTests
{
    [Fact]
    public void APre210AccountConvertsFieldByField()
    {
        var old = WritePre210Account(switch600: false);
        Assert.Equal(AccountFileFormat.Kind.Pre210, AccountFileFormat.Detect(old));

        var converted = AccountFileFormat.ConvertPre210(old);
        Assert.Equal(AccountFileFormat.Kind.Current, AccountFileFormat.Detect(converted));
        var account = Vb6Binary.Read<Account>(converted);

        Assert.Equal("hero", account.LoginName);
        Assert.Equal("secret", account.Password.Trim());
        var c = account.Characters[2];
        Assert.Equal("Second", c.Name.Trim());
        Assert.Equal(112, c.Level);
        Assert.Equal(3, c.Quests[300].Status);
        Assert.Equal(0, c.Quests[301].Status); // new in 2.1.0
        Assert.Equal((3675, 3110), (c.Vitals[1], c.Vitals[2]));
        Assert.Equal(119, c.Stats[1]);
        Assert.Equal(884, c.Equipment[1]);
        Assert.Equal(1258, c.Equipment[12]);
        Assert.Equal(0, c.Equipment[13]); // Costume Ring 2, Necklace and Gloves came later
        Assert.Equal((550, 1), (c.Inventory[35].ItemNum, c.Inventory[35].Value));
        Assert.Equal(74, c.Spells[35]);
        Assert.Equal(0, c.Spells[36]);
        Assert.Equal((99, 7, 8), (c.Map, c.X, c.Y));
        Assert.Equal(1, c.Switches[500]);
        Assert.Equal(-5, c.Variables[500]);
        Assert.Equal(77, c.BootMap);
        Assert.Equal("Fiery", c.RandomEquipment[12].Prefix.Trim());
        Assert.Equal(12, c.SpriteOld);
        Assert.Equal(9, c.SpellUses[35]);
        Assert.Equal(1, c.EventOpen[1000]);
        Assert.Equal("Pal", c.Friends[1].Trim());
        Assert.Equal(1065, c.ItemRight);
        Assert.Equal("00-11-22", account.MacAddress);
        Assert.Equal("hero@example.com", account.EmailAddress.Trim());
        Assert.Equal("Troll", account.BlockedPlayers[50].Trim());
        Assert.Equal(0, account.Characters[1].Level);
    }

    [Fact]
    public void CurrentAndUnknownFilesAreTold()
    {
        var current = new Account();
        current.Characters[1].Level = 5;
        current.MacAddress = "mac";
        Assert.Equal(AccountFileFormat.Kind.Current, AccountFileFormat.Detect(Vb6Binary.Write(current)));
        Assert.Equal(AccountFileFormat.Kind.Unknown, AccountFileFormat.Detect(Vb6Binary.Write(current)[..^1]));
        Assert.Equal(AccountFileFormat.Kind.Unknown, AccountFileFormat.Detect(new byte[100]));
    }

    [Fact]
    public void AnAccountUsingSwitchesAbove500IsRefusedNotTruncated()
    {
        var ex = Assert.Throws<InvalidDataException>(() => AccountFileFormat.ConvertPre210(WritePre210Account(switch600: true)));
        Assert.Contains("event switches", ex.Message);
    }

    [Fact]
    public async Task TheStoreConvertsOnLoadAndRefusesUnknownFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "orake-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "accounts"));
        try
        {
            var store = new LegacyFileAccountStore(new LegacyFileLayout(dir));
            await File.WriteAllBytesAsync(Path.Combine(dir, "accounts", "hero.bin"), WritePre210Account(switch600: false));
            var account = await store.LoadAsync("hero");
            Assert.Equal(112, account!.Characters[2].Level);

            await store.SaveAsync(account);
            var saved = await File.ReadAllBytesAsync(Path.Combine(dir, "accounts", "hero.bin"));
            Assert.Equal(AccountFileFormat.Kind.Current, AccountFileFormat.Detect(saved));

            await File.WriteAllBytesAsync(Path.Combine(dir, "accounts", "broken.bin"), new byte[1234]);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync("broken"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// Writes an account the way the pre-2.1.0 VB6 server did (its <c>PlayerRec</c> with 300 quests, 12 equipment
    /// slots, 35 spells and 1000 switches and variables), field by field. Character 1 is empty; character 2 is filled.
    /// </summary>
    private static byte[] WritePre210Account(bool switch600)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        void Fixed(string text, int length) => w.Write(Encoding.Latin1.GetBytes(text.PadRight(length)[..length]));
        void Str(string text)
        {
            w.Write((ushort)text.Length);
            w.Write(Encoding.Latin1.GetBytes(text));
        }

        void Ints(int count, Func<int, int> value)
        {
            for (var i = 1; i <= count; i++)
            {
                w.Write(value(i));
            }
        }

        void RandomStats(string prefix)
        {
            Fixed(prefix, 20);
            Fixed(string.Empty, 20);
            Ints(15, _ => 0);
            w.Write(0); // rarity
            w.Write(0); // damage
            w.Write(0); // speed
        }

        Fixed("hero", 12);
        Fixed("secret", 20);
        w.Write((byte)0); // access
        for (var c = 1; c <= 3; c++)
        {
            var filled = c == 2;
            Fixed(filled ? "Second" : string.Empty, 12);
            w.Write((byte)0); // sex
            w.Write(1); // class
            w.Write(7); // sprite
            w.Write((byte)(filled ? 112 : 0)); // level
            w.Write((byte)0); // PK
            w.Write((byte)0); // member
            w.Write(3); // guild file id
            w.Write(3); // guild member id
            for (var q = 1; q <= 300; q++)
            {
                w.Write(filled && q == 300 ? 3 : 0);
                w.Write(0);
                w.Write(0);
            }

            w.Write(filled ? 3675 : 0);
            w.Write(filled ? 3110 : 0);
            Ints(15, s => filled && s == 1 ? 119 : 0); // stats
            Ints(15, _ => 0); // stat exp
            Ints(15, _ => 0); // to next level
            Ints(12, e => !filled ? 0 : e == 1 ? 884 : e == 12 ? 1258 : 0); // equipment
            for (var i = 1; i <= 35; i++)
            {
                w.Write(filled && i == 35 ? 550 : 0);
                w.Write(filled && i == 35 ? 1 : 0);
            }

            Ints(35, s => filled && s == 35 ? 74 : 0); // spells
            for (var h = 1; h <= 12; h++)
            {
                w.Write(0);
                w.Write((byte)0);
            }

            w.Write(filled ? 99 : 0); // map
            w.Write((byte)(filled ? 7 : 0));
            w.Write((byte)(filled ? 8 : 0));
            w.Write((byte)0); // dir
            for (var s = 0; s <= 1000; s++)
            {
                w.Write((byte)(filled && (s == 500 || (switch600 && s == 600)) ? 1 : 0));
            }

            for (var v = 0; v <= 1000; v++)
            {
                w.Write(filled && v == 500 ? -5 : 0);
            }

            w.Write(filled ? 77 : 0); // boot map
            w.Write((byte)0);
            w.Write((byte)0);
            for (var i = 1; i <= 35; i++)
            {
                RandomStats(string.Empty);
            }

            for (var e = 1; e <= 12; e++)
            {
                RandomStats(filled && e == 12 ? "Fiery" : string.Empty);
            }

            w.Write(filled ? 12 : 0); // old sprite
            Ints(35, s => filled && s == 35 ? 9 : 0); // spell uses
            for (var e = 1; e <= 1000; e++)
            {
                w.Write((byte)(filled && e == 1000 ? 1 : 0)); // event open
            }

            w.Write((byte)0); // spec
            for (var f = 1; f <= 50; f++)
            {
                Fixed(filled && f == 1 ? "Pal" : string.Empty, 20);
            }

            w.Write(0); // amount of friends
            w.Write(new byte[1000]); // event graphic
            w.Write(new byte[Vb6Binary.Write(new PlayerPet()).Length]);
            w.Write((byte)0); // threshold
            Ints(6, _ => 0); // logout timer, flag, total marks, marks, kill count, item left
            w.Write(filled ? 1065 : 0); // item right
        }

        w.Write((byte)0); // member
        Fixed(string.Empty, 20); // date count
        Str("00-11-22");
        Str("HD1");
        w.Write((byte)0); // warns
        w.Write((byte)0); // frozen
        w.Write((byte)0); // poison wars cooldown
        w.Write(0); // poison wars timer
        Fixed("hero@example.com", 255);
        for (var b = 1; b <= 50; b++)
        {
            Fixed(b == 50 ? "Troll" : string.Empty, 12);
        }

        w.Flush();
        return stream.ToArray();
    }
}
