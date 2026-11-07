namespace Orake.Common.Game;

/// <summary>
/// Limits shared by the client and servers.
/// Arrays sized by these constants are 1-based (length N + 1, index 0 unused) to match the VB6 code being ported.
/// </summary>
public static class GameConstants
{
    public const int MaxPlayerCharacters = 3;
    public const int NameLength = 20;
    public const int AccountLength = 12;
    public const int EmailLength = 255;
    public const int MaxQuests = 400;
    public const int MaxPlayerInventory = 35;
    public const int MaxPlayerSpells = 70;
    public const int MaxHotbar = 12;
    public const int MaxEventSwitches = 500;
    public const int MaxEventVariables = 500;
    public const int MaxEvents = 1000;
    public const int MaxPlayerFriends = 50;
    public const int MaxBank = 99;
    public const int MaxItems = 1500;
    public const int MaxPetSpells = 4;

    public const int MaxGuildMembers = 50;
    public const int MaxGuildRanks = 6;
    public const int MaxGuildRankPermissions = 6;
    public const int GuildTagLength = 3;
    public const int GuildTextLength = 100;

    public const int StatCount = (int)Stat.Slayer;
    public const int VitalCount = (int)Vital.Mp;
    public const int EquipmentCount = (int)EquipmentSlot.Gloves;

    /// <summary>Creates a 1-based array (index 0 unused) with every element initialised.</summary>
    public static T[] OneBased<T>(int count) where T : new()
    {
        var array = new T[count + 1];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = new T();
        }

        return array;
    }

    /// <summary>Creates a 1-based array (index 0 unused) of VB6 <c>String * length</c> values.</summary>
    public static string[] OneBasedFixedStrings(int count, int length)
    {
        var array = new string[count + 1];
        Array.Fill(array, Text.VbString.NewFixed(length));
        return array;
    }
}

public enum Stat
{
    Attack = 1,
    Archery,
    Endurance,
    Sorcery,
    Woodcutting,
    Mining,
    Fishing,
    Crafting,
    Alchemy,
    Cooking,
    Smithing,
    Gathering,
    Kills,
    Dungeon,
    Slayer,
}

public enum Vital
{
    Hp = 1,
    Mp,
}

public enum EquipmentSlot
{
    Weapon = 1,
    Armor,
    Helmet,
    Aura,
    Legs,
    Boots,
    Shield,
    Ring,
    Cosmetic,
    CostumeRing,
    CostumeArmor,
    CostumeLegs,
    CostumeRing2,
    Necklace,
    Gloves,
}
