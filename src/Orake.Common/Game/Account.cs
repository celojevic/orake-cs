using static Orake.Common.Game.GameConstants;
using Orake.Common.Text;

namespace Orake.Common.Game;

/// <summary>A player account (VB6 <c>PlayerRec</c>). Fixed-length text fields keep their VB6 padding.</summary>
public sealed class Account
{
    public string Login { get; set; } = VbString.NewFixed(AccountLength);
    public string Password { get; set; } = VbString.NewFixed(NameLength);
    public byte Access { get; set; }
    public Character[] Characters { get; } = OneBased<Character>(MaxPlayerCharacters);
    public byte IsMember { get; set; }
    public string DateCount { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public string Hdid { get; set; } = string.Empty;
    public byte Warns { get; set; }
    public byte IsFrozen { get; set; }
    public byte PoisonWarsCooldown { get; set; }
    public int PoisonWarsTimer { get; set; }
    public string EmailAddress { get; set; } = VbString.NewFixed(EmailLength);
    public string[] BlockedPlayers { get; } = OneBasedFixedStrings(MaxPlayerFriends, AccountLength);
}

/// <summary>One character on an account (VB6 <c>CharRec</c>).</summary>
public sealed class Character
{
    public string Name { get; set; } = VbString.NewFixed(AccountLength);
    public byte Sex { get; set; }
    public int Class { get; set; }
    public int Sprite { get; set; }
    public byte Level { get; set; }
    public byte PK { get; set; }
    public byte IsMember { get; set; }
    public int GuildFileId { get; set; }
    public int GuildMemberId { get; set; }
    public PlayerQuest[] Quests { get; } = OneBased<PlayerQuest>(MaxQuests);
    public int[] Vitals { get; } = new int[VitalCount + 1];
    public int[] Stats { get; } = new int[StatCount + 1];
    public int[] StatExp { get; } = new int[StatCount + 1];
    public int[] StatToNextLevel { get; } = new int[StatCount + 1];
    public int[] Equipment { get; } = new int[EquipmentCount + 1];
    public InventorySlot[] Inventory { get; } = OneBased<InventorySlot>(MaxPlayerInventory);
    public int[] Spells { get; } = new int[MaxPlayerSpells + 1];
    public HotbarSlot[] Hotbar { get; } = OneBased<HotbarSlot>(MaxHotbar);
    public int Map { get; set; }
    public byte X { get; set; }
    public byte Y { get; set; }
    public byte Dir { get; set; }
    public byte[] Switches { get; } = new byte[MaxEventSwitches + 1];
    public int[] Variables { get; } = new int[MaxEventVariables + 1];
    public int BootMap { get; set; }
    public byte BootX { get; set; }
    public byte BootY { get; set; }
    public RandomItemStats[] RandomInventory { get; } = OneBased<RandomItemStats>(MaxPlayerInventory);
    public RandomItemStats[] RandomEquipment { get; } = OneBased<RandomItemStats>(EquipmentCount);
    public int SpriteOld { get; set; }
    public int[] SpellUses { get; } = new int[MaxPlayerSpells + 1];
    public byte[] EventOpen { get; } = new byte[MaxEvents + 1];
    public byte Spec { get; set; }
    public string[] Friends { get; } = Enumerable.Repeat(string.Empty, MaxPlayerFriends + 1).ToArray();
    public int AmountOfFriends { get; set; }
    public byte[] EventGraphic { get; } = new byte[MaxEvents + 1];
    public PlayerPet Pet { get; } = new();
    public byte Threshold { get; set; }
    public int TenSecondLogoutTimer { get; set; }
    public int Flag { get; set; }
    public int TotalMarks { get; set; }
    public int Marks { get; set; }
    public int KillCount { get; set; }
    public int ItemLeft { get; set; }
    public int ItemRight { get; set; }
}

public sealed class PlayerQuest
{
    public int Status { get; set; }
    public int ActualTask { get; set; }
    public int CurrentCount { get; set; }
}

public sealed class InventorySlot
{
    public int ItemNum { get; set; }
    public int Value { get; set; }
}

public sealed class HotbarSlot
{
    public int Slot { get; set; }
    public byte SlotType { get; set; }
}

/// <summary>Random-roll bonuses on an item instance (VB6 <c>RandInvRec</c>).</summary>
public sealed class RandomItemStats
{
    public string Prefix { get; set; } = VbString.NewFixed(NameLength);
    public string Suffix { get; set; } = VbString.NewFixed(NameLength);
    public int[] Stats { get; } = new int[StatCount + 1];
    public int Rarity { get; set; }
    public int Damage { get; set; }
    public int Speed { get; set; }
}

public sealed class PlayerPet
{
    public string Name { get; set; } = VbString.NewFixed(NameLength);
    public int Sprite { get; set; }
    public int Health { get; set; }
    public int Mana { get; set; }
    public int Level { get; set; }
    public int[] Stats { get; } = new int[StatCount + 1];
    public int[] Spells { get; } = new int[MaxPetSpells + 1];
    public int X { get; set; }
    public int Y { get; set; }
    public int Dir { get; set; }
    public int MaxHp { get; set; }
    public int MaxMp { get; set; }
    public bool Alive { get; set; }
    public int AttackBehaviour { get; set; }
    public int Range { get; set; }
    public bool AdoptiveStats { get; set; }
}

/// <summary>An account's bank (VB6 <c>BankRec</c>).</summary>
public sealed class Bank
{
    public InventorySlot[] Items { get; } = OneBased<InventorySlot>(MaxBank);
    public RandomItemStats[] RandomItems { get; } = OneBased<RandomItemStats>(MaxBank);
}
