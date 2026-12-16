using System.Buffers.Binary;
using Orake.Common.Game;
using Orake.Common.Persistence;

namespace Orake.Storage.LegacyFiles;

/// <summary>
/// Recognises the account file layouts the VB6 servers have written, and converts the older one to the current
/// (2.1.0) layout. Account files hold three characters of fixed size plus two variable-length strings (MAC and
/// hard disk id) in the tail, so a layout only fits a file when it accounts for every byte.
/// </summary>
/// <remarks>
/// <para>
/// The older layout is what the live server wrote before the 2.1.0 constants (the January 2020 backup): 300
/// quests, 12 equipment slots (Costume Ring 2, Necklace and Gloves came later, at the end of the list), 35 spells
/// and 1000 event switches and variables. The VB6 team converted their files with the Account Converter tool;
/// this does the same when such a file is loaded, and the next save writes the current layout.
/// </para>
/// <para>
/// Switches and variables 501-1000 are dropped: 2.1.0 only has 500. Converting refuses a file that uses any of
/// them rather than losing data.
/// </para>
/// </remarks>
public static class AccountFileFormat
{
    private const int HeaderSize = GameConstants.AccountLength + GameConstants.NameLength + 1; // login, password, access

    // Static fields initialise in this order.
    private static readonly int CharacterSize = Vb6Binary.Write(new Character()).Length;

    /// <summary>
    /// The pre-2.1.0 character record as a list of runs in file order: runs that differ in size between the two
    /// layouts, and the unchanged runs between them.
    /// </summary>
    private static readonly Run[] Pre210 = BuildPre210();

    /// <summary>The pre-2.1.0 layout's character size, worked out from the differences listed in <see cref="Pre210"/>.</summary>
    private static readonly int OldCharacterSize = CharacterSize + Pre210.Sum(change => change.OldBytes - change.NewBytes);

    public enum Kind
    {
        Current,
        Pre210,
        Unknown,
    }

    /// <summary>Which layout accounts for exactly every byte of the file.</summary>
    public static Kind Detect(ReadOnlySpan<byte> data)
    {
        if (Fits(data, CharacterSize))
        {
            return Kind.Current;
        }

        return Fits(data, OldCharacterSize) ? Kind.Pre210 : Kind.Unknown;
    }

    /// <summary>Rewrites a pre-2.1.0 account file in the current layout.</summary>
    /// <exception cref="InvalidDataException">The file isn't in the pre-2.1.0 layout, or uses switches or variables above 500.</exception>
    public static byte[] ConvertPre210(ReadOnlySpan<byte> data)
    {
        if (!Fits(data, OldCharacterSize))
        {
            throw new InvalidDataException("The account file is not in the pre-2.1.0 layout.");
        }

        var output = new List<byte>(data.Length);
        output.AddRange(data[..HeaderSize].ToArray());
        var position = HeaderSize;
        for (var c = 1; c <= GameConstants.MaxPlayerCharacters; c++)
        {
            foreach (var run in Pre210)
            {
                var old = data.Slice(position, run.OldBytes);
                if (run.OldBytes > run.NewBytes && old[run.NewBytes..].IndexOfAnyExcept((byte)0) >= 0)
                {
                    throw new InvalidDataException($"Character {c} uses {run.Name} the current layout has no room for.");
                }

                output.AddRange(old[..Math.Min(run.OldBytes, run.NewBytes)].ToArray());
                for (var pad = run.OldBytes; pad < run.NewBytes; pad++)
                {
                    output.Add(0);
                }

                position += run.OldBytes;
            }
        }

        output.AddRange(data[position..].ToArray()); // the account tail is the same in both layouts
        return [.. output];
    }

    private static bool Fits(ReadOnlySpan<byte> data, int characterSize)
    {
        // Tail after the characters: IsMember, DateCount, MAC (VB6 String: UInt16 length + bytes), HDID, Warns,
        // IsFrozen, PoisonWarsCooldown, PoisonWarsTimer, EmailAddress, BlockedPlayers.
        var position = HeaderSize + (GameConstants.MaxPlayerCharacters * characterSize) + 1 + GameConstants.NameLength;
        for (var s = 0; s < 2; s++)
        {
            if (position + 2 > data.Length)
            {
                return false;
            }

            position += 2 + BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(position, 2));
        }

        position += 1 + 1 + 1 + 4 + GameConstants.EmailLength + (GameConstants.MaxPlayerFriends * GameConstants.AccountLength);
        return position == data.Length;
    }

    private static Run[] BuildPre210()
    {
        const int OldQuests = 300, OldEquipment = 12, OldSpells = 35, OldSwitches = 1000;
        var quest = Vb6Binary.Write(new PlayerQuest()).Length;
        var inventory = Vb6Binary.Write(new InventorySlot()).Length;
        var hotbar = Vb6Binary.Write(new HotbarSlot()).Length;
        var randomStats = Vb6Binary.Write(new RandomItemStats()).Length;

        var runs = new List<Run>();
        void Same(string name, int bytes) => runs.Add(new Run(name, bytes, bytes));
        void Changed(string name, int oldBytes, int newBytes) => runs.Add(new Run(name, oldBytes, newBytes));

        Same("the character header", GameConstants.AccountLength + 1 + 4 + 4 + 1 + 1 + 1 + 4 + 4);
        Changed("quests", OldQuests * quest, GameConstants.MaxQuests * quest);
        Same("vitals and stats", 4 * (GameConstants.VitalCount + (3 * GameConstants.StatCount)));
        Changed("equipment slots", OldEquipment * 4, GameConstants.EquipmentCount * 4);
        Same("the inventory", GameConstants.MaxPlayerInventory * inventory);
        Changed("spells", OldSpells * 4, GameConstants.MaxPlayerSpells * 4);
        Same("the hotbar and position", (GameConstants.MaxHotbar * hotbar) + 4 + 3);
        Changed("event switches", OldSwitches + 1, GameConstants.MaxEventSwitches + 1);
        Changed("event variables", 4 * (OldSwitches + 1), 4 * (GameConstants.MaxEventVariables + 1));
        Same("the boot position and random inventory", 4 + 2 + (GameConstants.MaxPlayerInventory * randomStats));
        Changed("random equipment", OldEquipment * randomStats, GameConstants.EquipmentCount * randomStats);
        Same("the old sprite", 4);
        Changed("spell uses", OldSpells * 4, GameConstants.MaxPlayerSpells * 4);

        // Everything else up to the end of the character is unchanged.
        var counted = runs.Sum(r => r.NewBytes);
        Same("the rest of the character", CharacterSize - counted);
        return [.. runs];
    }

    private sealed record Run(string Name, int OldBytes, int NewBytes);
}
