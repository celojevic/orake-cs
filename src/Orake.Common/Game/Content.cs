using static Orake.Common.Game.GameConstants;
using Orake.Common.Persistence;
using Orake.Common.Text;

namespace Orake.Common.Game;

// Game content definitions. Each Visit lists the fields in VB6 file order; new instances match the VB6 Clear* state.

internal static class Defaults
{
    public static string Blank(int length) => new(' ', length);

    public static string None(int length) => VbString.ToFixed("None.", length);
}

/// <summary>VB6 <c>ItemRec</c> (data/items/itemN.dat).</summary>
public sealed class ItemDefinition : IVb6Record
{
    public string Name = Defaults.Blank(NameLength);
    public string Description = Defaults.Blank(DescriptionLength);
    public string Sound = Defaults.None(NameLength);
    public int Pic;
    public byte Type;
    public int Data1;
    public int Data2;
    public int Data3;
    public readonly byte[] ClassReq = new byte[MaxClasses + 1];
    public int AccessReq;
    public int LevelReq;
    public int Price;
    public readonly byte[] AddStat = new byte[StatCount + 1];
    public byte Rarity;
    public int Speed;
    public byte BindType;
    public readonly byte[] StatReq = new byte[StatCount + 1];
    public int Animation;
    public int Paperdoll;
    public int AddHp;
    public int AddMp;
    public int AddExp;
    public int ExpStat;
    public int CastSpell;
    public byte InstaCast;
    public byte IsMember;
    public byte A;
    public byte R;
    public byte G;
    public byte B;
    public int PDef;
    public int MDef;
    public int RDef;
    public byte Random;
    public byte ItemLevel;
    public byte IsTwoHanded;
    public int Projectile;
    public byte Range;
    public short Rotation;
    public int Ammo;
    public int AnimationAtt;
    public int AnimationVic;
    public byte BarCost;
    public byte HitsAmount;
    public int Projectiles;
    /// <summary>Superseded by <see cref="StrBonus2"/>; kept for the file layout.</summary>
    public byte StrBonus;
    /// <summary>Superseded by <see cref="ArchBonus2"/>; kept for the file layout.</summary>
    public byte ArchBonus;
    public int SpecSpeed;
    public int ConsumeItem;
    public int Buff2;
    public int Buff2Value;
    public int Buff2Duration;
    public int Buff1;
    public int Buff1Value;
    public int Buff1Duration;
    public byte Stackable;
    public int StrBonus2;
    public int ArchBonus2;
    public int SorcBonus2;
    public byte Noted;
    public int NoteItem;
    public byte Bloodtinge;
    public byte WeaponType;
    public byte CanDropOnDeath;
    public byte IsPvpArmor;
    public readonly ContainerEntry[] Container = OneBased<ContainerEntry>(MaxContainerItems);
    public byte CustomType;
    public int CustomData;
    public byte ItemIcon;
    public int TruBonus2;
    public byte ProtectEq;
    public byte ContainerType;
    public byte Element;

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, NameLength);
        v.FixedString(ref Description, DescriptionLength);
        v.FixedString(ref Sound, NameLength);
        v.Int32(ref Pic);
        v.Byte(ref Type);
        v.Int32(ref Data1);
        v.Int32(ref Data2);
        v.Int32(ref Data3);
        v.Bytes(ClassReq, 1, MaxClasses);
        v.Int32(ref AccessReq);
        v.Int32(ref LevelReq);
        v.Int32(ref Price);
        v.Bytes(AddStat, 1, StatCount);
        v.Byte(ref Rarity);
        v.Int32(ref Speed);
        v.Byte(ref BindType);
        v.Bytes(StatReq, 1, StatCount);
        v.Int32(ref Animation);
        v.Int32(ref Paperdoll);
        v.Int32(ref AddHp);
        v.Int32(ref AddMp);
        v.Int32(ref AddExp);
        v.Int32(ref ExpStat);
        v.Int32(ref CastSpell);
        v.Byte(ref InstaCast);
        v.Byte(ref IsMember);
        v.Byte(ref A);
        v.Byte(ref R);
        v.Byte(ref G);
        v.Byte(ref B);
        v.Int32(ref PDef);
        v.Int32(ref MDef);
        v.Int32(ref RDef);
        v.Byte(ref Random);
        v.Byte(ref ItemLevel);
        v.Byte(ref IsTwoHanded);
        v.Int32(ref Projectile);
        v.Byte(ref Range);
        v.Int16(ref Rotation);
        v.Int32(ref Ammo);
        v.Int32(ref AnimationAtt);
        v.Int32(ref AnimationVic);
        v.Byte(ref BarCost);
        v.Byte(ref HitsAmount);
        v.Int32(ref Projectiles);
        v.Byte(ref StrBonus);
        v.Byte(ref ArchBonus);
        v.Int32(ref SpecSpeed);
        v.Int32(ref ConsumeItem);
        v.Int32(ref Buff2);
        v.Int32(ref Buff2Value);
        v.Int32(ref Buff2Duration);
        v.Int32(ref Buff1);
        v.Int32(ref Buff1Value);
        v.Int32(ref Buff1Duration);
        v.Byte(ref Stackable);
        v.Int32(ref StrBonus2);
        v.Int32(ref ArchBonus2);
        v.Int32(ref SorcBonus2);
        v.Byte(ref Noted);
        v.Int32(ref NoteItem);
        v.Byte(ref Bloodtinge);
        v.Byte(ref WeaponType);
        v.Byte(ref CanDropOnDeath);
        v.Byte(ref IsPvpArmor);
        v.Records(Container, 1, MaxContainerItems);
        v.Byte(ref CustomType);
        v.Int32(ref CustomData);
        v.Byte(ref ItemIcon);
        v.Int32(ref TruBonus2);
        v.Byte(ref ProtectEq);
        v.Byte(ref ContainerType);
        v.Byte(ref Element);
    }
}

public sealed class ContainerEntry : IVb6Record
{
    public int ItemNum;
    public int Value;
    public int Chance;

    public void Visit(IVb6Visitor v)
    {
        v.Int32(ref ItemNum);
        v.Int32(ref Value);
        v.Int32(ref Chance);
    }
}

/// <summary>VB6 <c>NpcRec</c> (data/npcs/npcN.dat).</summary>
public sealed class NpcDefinition : IVb6Record
{
    public string Name = Defaults.Blank(NameLength);
    public string AttackSay = Defaults.Blank(100);
    public string Sound = Defaults.None(NameLength);
    public int Sprite;
    public int SpawnSecs;
    public byte Behaviour;
    public byte Range;
    public readonly double[] DropChance = new double[MaxNpcDrops + 1];
    public readonly int[] DropItem = new int[MaxNpcDrops + 1];
    public readonly short[] DropItemValue = new short[MaxNpcDrops + 1];
    public readonly byte[] Stats = new byte[StatCount + 1];
    public int Hp;
    public int Animation;
    public int Damage;
    public int Level;
    public int PDef;
    public int MDef;
    public int RDef;
    public byte Quest;
    public int QuestNum;
    public byte A;
    public byte R;
    public byte G;
    public byte B;
    public byte SpawnAtDay;
    public byte SpawnAtNight;
    public int Event;
    public byte IsBoss;
    public byte Moral;
    public int Projectile;
    public byte ProjectileRange;
    public short Rotation;
    public int Stage2Npc;
    public readonly int[] Spells = new int[MaxNpcSpells + 1];
    public byte TailleFX;
    public byte TailleFY;
    public byte TaillePX;
    public byte TaillePY;
    public byte Animated;
    public int Stage2Npc2;
    public readonly byte[] StatReq = new byte[StatCount + 1];
    public int TriggerEvent;
    public byte Element;

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, NameLength);
        v.FixedString(ref AttackSay, 100);
        v.FixedString(ref Sound, NameLength);
        v.Int32(ref Sprite);
        v.Int32(ref SpawnSecs);
        v.Byte(ref Behaviour);
        v.Byte(ref Range);
        v.Doubles(DropChance, 1, MaxNpcDrops);
        v.Int32s(DropItem, 1, MaxNpcDrops);
        v.Int16s(DropItemValue, 1, MaxNpcDrops);
        v.Bytes(Stats, 1, StatCount);
        v.Int32(ref Hp);
        v.Int32(ref Animation);
        v.Int32(ref Damage);
        v.Int32(ref Level);
        v.Int32(ref PDef);
        v.Int32(ref MDef);
        v.Int32(ref RDef);
        v.Byte(ref Quest);
        v.Int32(ref QuestNum);
        v.Byte(ref A);
        v.Byte(ref R);
        v.Byte(ref G);
        v.Byte(ref B);
        v.Byte(ref SpawnAtDay);
        v.Byte(ref SpawnAtNight);
        v.Int32(ref Event);
        v.Byte(ref IsBoss);
        v.Byte(ref Moral);
        v.Int32(ref Projectile);
        v.Byte(ref ProjectileRange);
        v.Int16(ref Rotation);
        v.Int32(ref Stage2Npc);
        v.Int32s(Spells, 1, MaxNpcSpells);
        v.Byte(ref TailleFX);
        v.Byte(ref TailleFY);
        v.Byte(ref TaillePX);
        v.Byte(ref TaillePY);
        v.Byte(ref Animated);
        v.Int32(ref Stage2Npc2);
        v.Bytes(StatReq, 1, StatCount);
        v.Int32(ref TriggerEvent);
        v.Byte(ref Element);
    }
}

/// <summary>VB6 <c>ShopRec</c> (data/shops/shopN.dat).</summary>
public sealed class ShopDefinition : IVb6Record
{
    public string Name = Defaults.Blank(NameLength);
    public int BuyRate;
    public readonly ShopTrade[] Trades = OneBased<ShopTrade>(MaxTrades);

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, NameLength);
        v.Int32(ref BuyRate);
        v.Records(Trades, 1, MaxTrades);
    }
}

public sealed class ShopTrade : IVb6Record
{
    public int Item;
    public int ItemValue;
    public int CostItem;
    public int CostValue;

    public void Visit(IVb6Visitor v)
    {
        v.Int32(ref Item);
        v.Int32(ref ItemValue);
        v.Int32(ref CostItem);
        v.Int32(ref CostValue);
    }
}

/// <summary>VB6 <c>typeSpell</c> (data/spells/spellsN.dat).</summary>
public sealed class SpellDefinition : IVb6Record
{
    public string Name = Defaults.Blank(NameLength);
    public string Description = Defaults.Blank(DescriptionLength);
    public string Sound = Defaults.None(NameLength);
    public byte Type;
    public int MpCost;
    public int LevelReq = 1;
    public int AccessReq;
    public readonly byte[] ClassReq = new byte[MaxClasses + 1];
    public int CastTime;
    public int CooldownTime;
    public int Icon;
    public int Map;
    public int X;
    public int Y;
    public byte Dir;
    public int Vital;
    public int Duration;
    public int Interval;
    public byte Range;
    public bool IsAoE;
    public int AoE;
    public int CastAnim;
    public int SpellAnim;
    public int StunDuration;
    public bool IsLinear;
    public byte BuffType;
    public int Sprite;
    public int NextRank;
    public int NextUses;
    public byte GiveExp;
    public byte Element;

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, NameLength);
        v.FixedString(ref Description, DescriptionLength);
        v.FixedString(ref Sound, NameLength);
        v.Byte(ref Type);
        v.Int32(ref MpCost);
        v.Int32(ref LevelReq);
        v.Int32(ref AccessReq);
        v.Bytes(ClassReq, 1, MaxClasses);
        v.Int32(ref CastTime);
        v.Int32(ref CooldownTime);
        v.Int32(ref Icon);
        v.Int32(ref Map);
        v.Int32(ref X);
        v.Int32(ref Y);
        v.Byte(ref Dir);
        v.Int32(ref Vital);
        v.Int32(ref Duration);
        v.Int32(ref Interval);
        v.Byte(ref Range);
        v.Boolean(ref IsAoE);
        v.Int32(ref AoE);
        v.Int32(ref CastAnim);
        v.Int32(ref SpellAnim);
        v.Int32(ref StunDuration);
        v.Boolean(ref IsLinear);
        v.Byte(ref BuffType);
        v.Int32(ref Sprite);
        v.Int32(ref NextRank);
        v.Int32(ref NextUses);
        v.Byte(ref GiveExp);
        v.Byte(ref Element);
    }
}

/// <summary>VB6 <c>ResourceRec</c> (data/resources/resourceN.dat).</summary>
public sealed class ResourceDefinition : IVb6Record
{
    public const int MaxRewards = 5;

    public string Name = Defaults.Blank(NameLength);
    public string SuccessMessage = Defaults.Blank(NameLength);
    public string EmptyMessage = Defaults.Blank(NameLength);
    public string Sound = Defaults.None(NameLength);
    public byte ResourceType;
    public int ResourceImage;
    public int ExhaustedImage;
    public readonly int[] ItemReward = new int[MaxRewards + 1];
    public readonly int[] ItemChance = new int[MaxRewards + 1];
    public int ToolRequired;
    public int Health;
    public int RespawnTime;
    public bool WalkThrough;
    public int Animation;
    public int Exp;
    public int LevelReq;
    public readonly int[] MapWarpNum = new int[MaxRewards + 1];
    public readonly int[] MapWarpX = new int[MaxRewards + 1];
    public readonly int[] MapWarpY = new int[MaxRewards + 1];
    public readonly byte[] MapWarpChance = new byte[MaxRewards + 1];

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, NameLength);
        v.FixedString(ref SuccessMessage, NameLength);
        v.FixedString(ref EmptyMessage, NameLength);
        v.FixedString(ref Sound, NameLength);
        v.Byte(ref ResourceType);
        v.Int32(ref ResourceImage);
        v.Int32(ref ExhaustedImage);
        v.Int32s(ItemReward, 1, MaxRewards);
        v.Int32s(ItemChance, 1, MaxRewards);
        v.Int32(ref ToolRequired);
        v.Int32(ref Health);
        v.Int32(ref RespawnTime);
        v.Boolean(ref WalkThrough);
        v.Int32(ref Animation);
        v.Int32(ref Exp);
        v.Int32(ref LevelReq);
        v.Int32s(MapWarpNum, 1, MaxRewards);
        v.Int32s(MapWarpX, 1, MaxRewards);
        v.Int32s(MapWarpY, 1, MaxRewards);
        v.Bytes(MapWarpChance, 1, MaxRewards);
    }
}

/// <summary>VB6 <c>AnimationRec</c> (data/animations/animationN.dat). Arrays are 0..1 (two layers).</summary>
public sealed class AnimationDefinition : IVb6Record
{
    public string Name = Defaults.Blank(NameLength);
    public string Sound = Defaults.None(NameLength);
    public readonly int[] Sprite = new int[2];
    public readonly int[] Frames = new int[2];
    public readonly int[] LoopCount = new int[2];
    public readonly int[] LoopTime = new int[2];

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, NameLength);
        v.FixedString(ref Sound, NameLength);
        v.Int32s(Sprite, 0, 1);
        v.Int32s(Frames, 0, 1);
        v.Int32s(LoopCount, 0, 1);
        v.Int32s(LoopTime, 0, 1);
    }
}

/// <summary>VB6 <c>QuestRec</c> (data/quests/questN.dat).</summary>
public sealed class QuestDefinition : IVb6Record
{
    public const int MaxRequiredClasses = 5;

    public string Name = VbString.NewFixed(30);
    public int Repeat;
    public string QuestLog = VbString.NewFixed(100);
    public readonly string[] Speech = OneBasedStrings(3, VbString.NewFixed(200));
    public readonly InventorySlot[] GiveItem = OneBased<InventorySlot>(MaxQuestItems);
    public readonly InventorySlot[] TakeItem = OneBased<InventorySlot>(MaxQuestItems);
    public int RequiredLevel;
    public int RequiredQuest;
    public readonly int[] RequiredClass = new int[MaxRequiredClasses + 1];
    public readonly InventorySlot[] RequiredItem = OneBased<InventorySlot>(MaxQuestItems);
    public int RewardExp;
    public readonly InventorySlot[] RewardItem = OneBased<InventorySlot>(MaxQuestItems);
    public readonly QuestTask[] Tasks = OneBased<QuestTask>(MaxQuestTasks);
    public byte ExpType;
    public string TipSpeech = VbString.NewFixed(200);

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, 30);
        v.Int32(ref Repeat);
        v.FixedString(ref QuestLog, 100);
        v.FixedStrings(Speech, 200, 1, 3);
        v.Records(GiveItem, 1, MaxQuestItems);
        v.Records(TakeItem, 1, MaxQuestItems);
        v.Int32(ref RequiredLevel);
        v.Int32(ref RequiredQuest);
        v.Int32s(RequiredClass, 1, MaxRequiredClasses);
        v.Records(RequiredItem, 1, MaxQuestItems);
        v.Int32(ref RewardExp);
        v.Records(RewardItem, 1, MaxQuestItems);
        v.Records(Tasks, 1, MaxQuestTasks);
        v.Byte(ref ExpType);
        v.FixedString(ref TipSpeech, 200);
    }
}

public sealed class QuestTask : IVb6Record
{
    public int Order;
    public int Npc;
    public int Item;
    public int Map;
    public int Resource;
    public int Amount;
    public string Speech = VbString.NewFixed(200);
    public string TaskLog = VbString.NewFixed(100);
    public bool QuestEnd;

    public void Visit(IVb6Visitor v)
    {
        v.Int32(ref Order);
        v.Int32(ref Npc);
        v.Int32(ref Item);
        v.Int32(ref Map);
        v.Int32(ref Resource);
        v.Int32(ref Amount);
        v.FixedString(ref Speech, 200);
        v.FixedString(ref TaskLog, 100);
        v.Boolean(ref QuestEnd);
    }
}

/// <summary>VB6 <c>RecipeRec</c> (data/recipes/recipeN.dat).</summary>
public sealed class RecipeDefinition : IVb6Record
{
    public string Name = string.Empty;
    public byte Type;
    public int ItemId;
    public int ItemCount;
    /// <summary>0 = item-on-item recipe, otherwise item-on-tile.</summary>
    public byte TileRecipe;
    public int SecondItem;
    public int ResultItem;
    public int ResultCount;
    public int ToolRequired;
    public int Exp;
    public int LevelReq;

    public void Visit(IVb6Visitor v)
    {
        v.String(ref Name);
        v.Byte(ref Type);
        v.Int32(ref ItemId);
        v.Int32(ref ItemCount);
        v.Byte(ref TileRecipe);
        v.Int32(ref SecondItem);
        v.Int32(ref ResultItem);
        v.Int32(ref ResultCount);
        v.Int32(ref ToolRequired);
        v.Int32(ref Exp);
        v.Int32(ref LevelReq);
    }
}

/// <summary>VB6 <c>PetRec</c> (data/pets/petN.dat).</summary>
public sealed class PetDefinition : IVb6Record
{
    public string Name = VbString.NewFixed(NameLength);
    public string Description = VbString.NewFixed(DescriptionLength);
    public int Sprite;
    public int Range;
    public int Health;
    public int Mana;
    public int Level;
    /// <summary>1 = fixed stats, 2 = relative to the owner's stats.</summary>
    public byte StatType;
    public readonly int[] Stats = new int[StatCount + 1];
    public readonly int[] Spells = new int[MaxPetSpells + 1];

    public void Visit(IVb6Visitor v)
    {
        v.FixedString(ref Name, NameLength);
        v.FixedString(ref Description, DescriptionLength);
        v.Int32(ref Sprite);
        v.Int32(ref Range);
        v.Int32(ref Health);
        v.Int32(ref Mana);
        v.Int32(ref Level);
        v.Byte(ref StatType);
        v.Int32s(Stats, 1, StatCount);
        v.Int32s(Spells, 1, MaxPetSpells);
    }
}

/// <summary>VB6 <c>AuctionHouseRec</c> (data/auctions/auctionN.dat).</summary>
public sealed class Auction : IVb6Record
{
    public string Owner = string.Empty;
    public int Item;
    public int Amount;
    public int Price;
    public int EndDate;
    public string Date = string.Empty;
    public readonly RandomItemStats ItemRand = new();

    public void Visit(IVb6Visitor v)
    {
        v.String(ref Owner);
        v.Int32(ref Item);
        v.Int32(ref Amount);
        v.Int32(ref Price);
        v.Int32(ref EndDate);
        v.String(ref Date);
        v.Record(ItemRand);
    }
}

/// <summary>The player market (data/market_data.dat): VB6 <c>GameMarketRec</c> with a dynamic array.</summary>
public sealed class GameMarket : IVb6Record
{
    public MarketListing[] Listings = OneBased<MarketListing>(MaxMarketData);

    public void Visit(IVb6Visitor v)
    {
        var lowerBound = 1;
        var count = Listings.Length - 1;
        v.ArrayDescriptor(ref lowerBound, ref count);
        if (v.IsReading)
        {
            // Keep the 1-based convention; VB6 always stores this array as 1..MAX_MARKET_DATA.
            Listings = Filled<MarketListing>(lowerBound + count);
        }

        v.Records(Listings, lowerBound, lowerBound + count - 1);
    }
}

public sealed class MarketListing : IVb6Record
{
    public byte Status;
    public int ItemNum;
    public int ItemAmount;
    public int Price;
    public string SellerName = VbString.NewFixed(AccountLength);
    public byte MarketSlot;
    public string DateExpire = VbString.NewFixed(NameLength);
    public string DateRemove = VbString.NewFixed(NameLength);

    public void Visit(IVb6Visitor v)
    {
        v.Byte(ref Status);
        v.Int32(ref ItemNum);
        v.Int32(ref ItemAmount);
        v.Int32(ref Price);
        v.FixedString(ref SellerName, AccountLength);
        v.Byte(ref MarketSlot);
        v.FixedString(ref DateExpire, NameLength);
        v.FixedString(ref DateRemove, NameLength);
    }
}
