namespace Orake.Common.Game;

// Enumerations from the VB6 modEnumerations.bas. Values must not change: they are sent to the client and saved.

public enum ChatColor : byte
{
    Black = 0,
    Blue,
    Green,
    Cyan,
    Red,
    Magenta,
    Brown,
    Grey,
    DarkGrey,
    BrightBlue,
    BrightGreen,
    BrightCyan,
    BrightRed,
    Pink,
    Yellow,
    White,
    DarkBrown,
    Orange,
}

public enum Sex : byte
{
    Male = 0,
    Female = 1,
}

public enum Direction : byte
{
    Up = 0,
    Down,
    Left,
    Right,
}

public enum TileType : byte
{
    Walkable = 0,
    Blocked,
    Warp,
    Item,
    NpcAvoid,
    Key,
    KeyOpen,
    Resource,
    Door,
    NpcSpawn,
    Shop,
    Bank,
    Heal,
    Trap,
    Slide,
    Sound,
    Craft,
    Event,
    Arena,
    Threshold,
    CtfRed,
    CtfBlue,
    BankMember,
    Scripted,
    SkillDoor,
    GuildWarp,
    GuildCreateWarp,
    Market,
}

public enum MovementType : byte
{
    Walking = 1,
    Running,
    Crawling,
}

/// <summary>Staff levels (account <c>Access</c>). 0 is a normal player.</summary>
public enum AccessLevel : byte
{
    Player = 0,
    Monitor = 1,
    Mapper,
    Developer,
    Creator,
}

public enum ItemType : byte
{
    None = 0,
    Weapon,
    Armor,
    Helmet,
    Aura,
    Legs,
    Boots,
    Shield,
    Ring,
    Consume,
    Key,
    Currency,
    Spell,
    Recipe,
    Pet,
    PetStats,
    Ctf,
    Cosmetic,
    ChangeName,
    Container,
    CostumeRing,
    CostumeArmor,
    CostumeLegs,
    CostumeRing2,
    Necklace,
    Gloves,
}

public enum MapMoral : byte
{
    None = 0,
    Safe,
    Cave,
    Single,
    NpcSingle,
}

public enum TargetType : byte
{
    None = 0,
    Player,
    Npc,
    Pet,
}

/// <summary>VB6 <c>spelltype</c>.</summary>
public enum SpellType : byte
{
    DamageHp = 0,
    DamageMp,
    HealHp,
    HealMp,
    Warp,
    Buff,
    Pet,
    Alchemy,
    Counter,
}

public enum BuffType
{
    None = 0,
    AddHp,
    AddMp,
    AddAttack,
    AddArchery,
    AddSorcery,
    AddEndurance,
    AddDamage,
    AddPDef,
    AddRDef,
    AddMDef,
    SubHp,
    SubMp,
    SubAttack,
    SubArchery,
    SubSorcery,
    SubEndurance,
    SubDamage,
    SubPDef,
    SubRDef,
    SubMDef,
}

public enum WeaponType : byte
{
    None = 0,
    Attack,
    Archery,
    Magic,
    NewType,
}

public enum ActionMessageType
{
    Static = 0,
    Scroll,
    Screen,
    Boss,
}

/// <summary>Content kinds with a revision number (VB6 REVISION_DATA_*); clients cache content per revision.</summary>
public enum DataRevision
{
    Item = 1,
    Npc,
    Shop,
    Spell,
    Resource,
    Animation,
    Quest,
    Recipe,
    Pet,
}
