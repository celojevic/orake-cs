namespace Orake.Common.Game;

/// <summary>
/// Limits shared by the client and servers (from the VB6 <c>modGlobal_Constants</c> and module constants).
/// Arrays sized by these constants are 1-based (length N + 1, index 0 unused) to match the VB6 code being ported.
/// </summary>
public static class GameConstants
{
    public const int MaxPlayers = 95;
    public const int MaxPlayerCharacters = 3;
    public const int MaxPlayerFriends = 50;
    public const int MaxPlayerInventory = 35;
    public const int MaxPlayerLevels = 120;
    public const int MaxPlayerSpells = 70;
    public const int MaxHotbar = 12;
    public const int MaxBank = 99;
    public const int MaxBankTabs = 4;
    public const int MaxBuffs = 5;
    public const int MaxDots = 30;

    public const int MaxAnimations = 255;
    public const int MaxClasses = 16;
    public const int MaxItems = 2000;
    public const int MaxMaps = 500;
    public const int MaxInstancedMaps = 100;
    public const int MaxCachedMaps = MaxMaps + MaxInstancedMaps;
    public const int MaxMapItems = 500;
    public const int MaxMapNpcs = 30;
    public const int MaxMapX = 24;
    public const int MaxMapY = 18;
    public const int MaxNpcs = 1000;
    public const int MaxNpcDrops = 10;
    public const int MaxNpcSpells = 5;
    public const int MaxParties = 35;
    public const int MaxPartyMembers = 8;
    public const int MaxRandomTypes = 16;
    public const int MaxRarity = 5;
    public const int MaxResources = 200;
    public const int MaxShops = 50;
    public const int MaxSpells = 255;
    public const int MaxTrades = 30;
    public const int MaxBans = 200;
    public const int MaxEvents = 1000;
    public const int MaxEventSwitches = 500;
    public const int MaxEventVariables = 500;
    public const int MaxQuests = 400;
    public const int MaxQuestItems = 10;
    public const int MaxQuestTasks = 10;
    public const int MaxRecipes = 1000;
    public const int MaxPets = 255;
    public const int MaxPetSpells = 4;
    public const int MaxAuctions = 100;
    public const int MaxMarketData = 1000;
    public const int MaxContainerItems = 30;

    public const int MaxGuildMembers = 50;
    public const int MaxGuildRanks = 6;
    public const int MaxGuildRankPermissions = 6;
    public const int MaxGuildSaves = 500;

    public const int NameLength = 20;
    public const int AccountLength = 12;
    public const int MusicLength = 40;
    public const int DescriptionLength = 255;
    public const int EmailLength = 255;
    public const int GuildTagLength = 3;
    public const int GuildTextLength = 100;

    public const int MapLayerCount = (int)MapLayer.Roof;
    public const int StatCount = (int)Stat.Slayer;
    public const int VitalCount = (int)Vital.Mp;
    public const int EquipmentCount = (int)EquipmentSlot.Gloves;

    /// <summary>Creates a 1-based array (index 0 unused) with every element initialised.</summary>
    public static T[] OneBased<T>(int count) where T : new() => Filled<T>(count + 1);

    /// <summary>Creates an array of <paramref name="length"/> new elements.</summary>
    public static T[] Filled<T>(int length) where T : new()
    {
        var array = new T[length];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = new T();
        }

        return array;
    }

    /// <summary>Creates a 1-based array of strings with the given value.</summary>
    public static string[] OneBasedStrings(int count, string value) => Enumerable.Repeat(value, count + 1).ToArray();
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

public enum MapLayer
{
    Ground = 1,
    Mask,
    Mask2,
    Fringe,
    Fringe2,
    Roof,
}
