using static Orake.Common.Game.GameConstants;
using Orake.Common.Persistence;
using Orake.Common.Text;

namespace Orake.Common.Game;

/// <summary>
/// A player account (VB6 <c>PlayerRec</c>). <see cref="Visit"/> is the account file layout.
/// A new instance is in the state VB6 <c>ClearPlayer</c> leaves it in.
/// </summary>
public sealed class Account : IVb6Record
{
    public string Login = Blank(AccountLength);
    /// <summary>Stored as plain text by the legacy format.</summary>
    public string Password = Blank(NameLength);
    public byte Access;
    public readonly Character[] Characters = OneBased<Character>(MaxPlayerCharacters);
    public byte IsMember;
    public string DateCount = VbString.NewFixed(NameLength);
    public string MacAddress = string.Empty;
    public string Hdid = string.Empty;
    public byte Warns;
    public byte IsFrozen;
    public byte PoisonWarsCooldown;
    public int PoisonWarsTimer;
    public string EmailAddress = VbString.NewFixed(EmailLength);
    public readonly string[] BlockedPlayers = OneBasedStrings(MaxPlayerFriends, Blank(AccountLength));

    /// <summary>The login without padding; the account's storage key.</summary>
    public string LoginName => VbString.TrimToNull(Login);

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Login, AccountLength);
        v.FixedString(ref Password, NameLength);
        v.Byte(ref Access);
        v.Records(Characters, 1, MaxPlayerCharacters);
        v.Byte(ref IsMember);
        v.FixedString(ref DateCount, NameLength);
        v.String(ref MacAddress);
        v.String(ref Hdid);
        v.Byte(ref Warns);
        v.Byte(ref IsFrozen);
        v.Byte(ref PoisonWarsCooldown);
        v.Int32(ref PoisonWarsTimer);
        v.FixedString(ref EmailAddress, EmailLength);
        v.FixedStrings(BlockedPlayers, AccountLength, 1, MaxPlayerFriends);
    }

    /// <summary>A VB6 fixed string assigned <c>vbNullString</c> (all spaces).</summary>
    internal static string Blank(int length) => new(' ', length);
}

/// <summary>One character on an account (VB6 <c>CharRec</c>).</summary>
public sealed class Character : IVb6Record
{
    public string Name = Account.Blank(AccountLength);
    public byte Sex;
    public int Class = 1;
    public int Sprite;
    public byte Level;
    public byte PK;
    public byte IsMember;
    public int GuildFileId;
    public int GuildMemberId;
    public readonly PlayerQuest[] Quests = OneBased<PlayerQuest>(MaxQuests);
    public readonly int[] Vitals = new int[VitalCount + 1];
    public readonly int[] Stats = new int[StatCount + 1];
    public readonly int[] StatExp = new int[StatCount + 1];
    public readonly int[] StatToNextLevel = new int[StatCount + 1];
    public readonly int[] Equipment = new int[EquipmentCount + 1];
    public readonly InventorySlot[] Inventory = OneBased<InventorySlot>(MaxPlayerInventory);
    public readonly int[] Spells = new int[MaxPlayerSpells + 1];
    public readonly HotbarSlot[] Hotbar = OneBased<HotbarSlot>(MaxHotbar);
    public int Map;
    public byte X;
    public byte Y;
    public byte Dir;
    /// <summary>Index 0 exists in the file but is never used.</summary>
    public readonly byte[] Switches = new byte[MaxEventSwitches + 1];
    /// <summary>Index 0 exists in the file but is never used.</summary>
    public readonly int[] Variables = new int[MaxEventVariables + 1];
    public int BootMap;
    public byte BootX;
    public byte BootY;
    public readonly RandomItemStats[] RandomInventory = OneBased<RandomItemStats>(MaxPlayerInventory);
    public readonly RandomItemStats[] RandomEquipment = OneBased<RandomItemStats>(EquipmentCount);
    public int SpriteOld;
    public readonly int[] SpellUses = new int[MaxPlayerSpells + 1];
    public readonly byte[] EventOpen = new byte[MaxEvents + 1];
    public byte Spec;
    public readonly string[] Friends = OneBasedStrings(MaxPlayerFriends, Account.Blank(NameLength));
    public int AmountOfFriends;
    public readonly byte[] EventGraphic = new byte[MaxEvents + 1];
    public readonly PlayerPet Pet = new();
    public byte Threshold;
    public int TenSecondLogoutTimer;
    public int Flag;
    public int TotalMarks;
    public int Marks;
    public int KillCount;
    public int ItemLeft;
    public int ItemRight;

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, AccountLength);
        v.Byte(ref Sex);
        v.Int32(ref Class);
        v.Int32(ref Sprite);
        v.Byte(ref Level);
        v.Byte(ref PK);
        v.Byte(ref IsMember);
        v.Int32(ref GuildFileId);
        v.Int32(ref GuildMemberId);
        v.Records(Quests, 1, MaxQuests);
        v.Int32s(Vitals, 1, VitalCount);
        v.Int32s(Stats, 1, StatCount);
        v.Int32s(StatExp, 1, StatCount);
        v.Int32s(StatToNextLevel, 1, StatCount);
        v.Int32s(Equipment, 1, EquipmentCount);
        v.Records(Inventory, 1, MaxPlayerInventory);
        v.Int32s(Spells, 1, MaxPlayerSpells);
        v.Records(Hotbar, 1, MaxHotbar);
        v.Int32(ref Map);
        v.Byte(ref X);
        v.Byte(ref Y);
        v.Byte(ref Dir);
        v.Bytes(Switches, 0, MaxEventSwitches);
        v.Int32s(Variables, 0, MaxEventVariables);
        v.Int32(ref BootMap);
        v.Byte(ref BootX);
        v.Byte(ref BootY);
        v.Records(RandomInventory, 1, MaxPlayerInventory);
        v.Records(RandomEquipment, 1, EquipmentCount);
        v.Int32(ref SpriteOld);
        v.Int32s(SpellUses, 1, MaxPlayerSpells);
        v.Bytes(EventOpen, 1, MaxEvents);
        v.Byte(ref Spec);
        v.FixedStrings(Friends, NameLength, 1, MaxPlayerFriends);
        v.Int32(ref AmountOfFriends);
        v.Bytes(EventGraphic, 1, MaxEvents);
        v.Record(Pet);
        v.Byte(ref Threshold);
        v.Int32(ref TenSecondLogoutTimer);
        v.Int32(ref Flag);
        v.Int32(ref TotalMarks);
        v.Int32(ref Marks);
        v.Int32(ref KillCount);
        v.Int32(ref ItemLeft);
        v.Int32(ref ItemRight);
    }
}

public sealed class PlayerQuest : IVb6Record
{
    public int Status;
    public int ActualTask;
    public int CurrentCount;

    public void Visit(IVb6Visitor v)
    {
        v.Int32(ref Status);
        v.Int32(ref ActualTask);
        v.Int32(ref CurrentCount);
    }
}

public sealed class InventorySlot : IVb6Record
{
    public int ItemNum;
    public int Value;

    public void Visit(IVb6Visitor v)
    {
        v.Int32(ref ItemNum);
        v.Int32(ref Value);
    }
}

public sealed class HotbarSlot : IVb6Record
{
    public int Slot;
    public byte SlotType;

    public void Visit(IVb6Visitor v)
    {
        v.Int32(ref Slot);
        v.Byte(ref SlotType);
    }
}

/// <summary>Random-roll bonuses on an item instance (VB6 <c>RandInvRec</c>).</summary>
public sealed class RandomItemStats : IVb6Record
{
    public string Prefix = VbString.NewFixed(NameLength);
    public string Suffix = VbString.NewFixed(NameLength);
    public readonly int[] Stats = new int[StatCount + 1];
    public int Rarity;
    public int Damage;
    public int Speed;

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Prefix, NameLength);
        v.FixedString(ref Suffix, NameLength);
        v.Int32s(Stats, 1, StatCount);
        v.Int32(ref Rarity);
        v.Int32(ref Damage);
        v.Int32(ref Speed);
    }
}

/// <summary>A character's pet (VB6 <c>PlayerPetRec</c>).</summary>
public sealed class PlayerPet : IVb6Record
{
    public string Name = VbString.NewFixed(NameLength);
    public int Sprite;
    public int Health;
    public int Mana;
    public int Level;
    public readonly int[] Stats = new int[StatCount + 1];
    public readonly int[] Spells = new int[MaxPetSpells + 1];
    public int X;
    public int Y;
    public int Dir;
    public int MaxHp;
    public int MaxMp;
    public bool Alive;
    public int AttackBehaviour;
    public int Range;
    public bool AdoptiveStats;

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, NameLength);
        v.Int32(ref Sprite);
        v.Int32(ref Health);
        v.Int32(ref Mana);
        v.Int32(ref Level);
        v.Int32s(Stats, 1, StatCount);
        v.Int32s(Spells, 1, MaxPetSpells);
        v.Int32(ref X);
        v.Int32(ref Y);
        v.Int32(ref Dir);
        v.Int32(ref MaxHp);
        v.Int32(ref MaxMp);
        v.Boolean(ref Alive);
        v.Int32(ref AttackBehaviour);
        v.Int32(ref Range);
        v.Boolean(ref AdoptiveStats);
    }
}

/// <summary>One bank tab (VB6 <c>BankRec</c>).</summary>
public sealed class Bank : IVb6Record
{
    public readonly InventorySlot[] Items = OneBased<InventorySlot>(MaxBank);
    public readonly RandomItemStats[] RandomItems = OneBased<RandomItemStats>(MaxBank);

    public void Visit(IVb6Visitor v)
    {
        v.Records(Items, 1, MaxBank);
        v.Records(RandomItems, 1, MaxBank);
    }
}

/// <summary>
/// All bank tabs of an account. Tabs 1 and 3 are the regular bank, tabs 2 and 4 the member bank.
/// </summary>
public sealed class PlayerBanks
{
    public readonly Bank[] Tabs = OneBased<Bank>(MaxBankTabs);

    public static bool IsMemberTab(int tab) => tab is 2 or 4;
}
