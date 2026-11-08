using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.State;

/// <summary>
/// Everything the VB6 client kept in globals (<c>modGlobals</c>, <c>Player()</c>, <c>TempPlayer()</c>, <c>Map</c>, ...).
/// Arrays sized by game constants are 1-based like the VB6 ones.
/// </summary>
public sealed class ClientState
{
    public ClientState()
    {
        for (var i = 0; i < Players.Length; i++)
        {
            Players[i] = new ClientPlayer();
        }

        for (var i = 0; i < Classes.Length; i++)
        {
            Classes[i] = new ClassInfo();
        }

        for (var i = 0; i < Characters.Length; i++)
        {
            Characters[i] = new CharacterSummary();
        }
    }

    /// <summary>Our own player slot on the server (VB6 <c>MyIndex</c>).</summary>
    public int MyIndex { get; set; }

    public int PlayerHighIndex { get; set; }

    /// <summary>The server sent InGame and the world is running.</summary>
    public bool InGame { get; set; }

    public bool IsPvp { get; set; }

    public int WorldBlessTimer1 { get; set; }

    public int WorldBlessTimer2 { get; set; }

    public ClientPlayer[] Players { get; } = new ClientPlayer[MaxPlayers + 1];

    public ClientPlayer? Me => MyIndex is >= 1 and <= MaxPlayers ? Players[MyIndex] : null;

    public ClassInfo[] Classes { get; } = new ClassInfo[MaxClasses + 1];

    /// <summary>The account's character slots on the character screen (VB6 <c>CharData</c>).</summary>
    public CharacterSummary[] Characters { get; } = new CharacterSummary[MaxPlayerCharacters + 1];

    /// <summary>Equipment drawn on the character screen, [character, slot] (VB6 <c>MenuChar().Equipment</c>).</summary>
    public int[,] MenuEquipment { get; } = new int[MaxPlayerCharacters + 1, EquipmentCount + 1];

    /// <summary>The revision of each content kind the client has cached, sent when entering the game (index = <see cref="DataRevision"/>).</summary>
    public short[] DataRevisions { get; set; } = NewDataRevisions();

    /// <summary>The map we are on.</summary>
    public MapDefinition Map { get; set; } = new();

    public int MapNumber { get; set; }

    /// <summary>The instanced map number when on an instance (0 otherwise).</summary>
    public int InstanceMapNumber { get; set; }

    /// <summary>Waiting for map data (VB6 <c>GettingMap</c>).</summary>
    public bool GettingMap { get; set; }

    /// <summary>The map is loaded and the player may move (VB6 <c>CanMoveNow</c>).</summary>
    public bool CanMove { get; set; }

    /// <summary>Our party (VB6 <c>Party</c>); members are player slots, 1-based.</summary>
    public PartyInfo Party { get; } = new();

    /// <summary>The weather, fog and tint being shown; MapDone copies them from the map, effects can change them.</summary>
    public MapEffects Effects { get; } = new();

    /// <summary>VB6 <c>ClearPlayer</c>.</summary>
    public void ClearPlayer(int index) => Players[index] = new ClientPlayer();

    /// <summary>Party members' vitals (VB6 <c>Player().Vital()</c> as filled by PartyVitals).</summary>
    public PartyVitals PartyVitals { get; } = new();

    /// <summary>Event definitions, the open NPC conversation, switch and variable names.</summary>
    public EventState Events { get; } = new();

    /// <summary>Quest definitions, our quest progress and the tracked quest.</summary>
    public QuestState Quests { get; } = new();

    /// <summary>Deathmatch and capture the flag scores and flags.</summary>
    public MinigameState Minigames { get; } = new();

    /// <summary>Item, shop and recipe definitions, our inventory and equipment, and the items on the map.</summary>
    public ItemState Items { get; } = new();

    /// <summary>The open shop, the bank, trades, the player market and auctions.</summary>
    public EconomyState Economy { get; } = new();

    public ChatState Chat { get; } = new();

    public SocialState Social { get; } = new();

    public AdminState Admin { get; } = new();

    public SessionState Session { get; } = new();

    /// <summary>Our vitals, stats, spells, hotbar, target and buffs, and the per-player combat state.</summary>
    public CombatState Combat { get; } = new();

    /// <summary>The NPCs on the map (VB6 <c>MapNpc()</c>).</summary>
    public MapNpcState MapNpcs { get; } = new();

    /// <summary>The resource nodes on the map (VB6 <c>MapResource()</c>).</summary>
    public MapResourceState MapResources { get; } = new();

    /// <summary>Blood, animation instances and projectiles for the renderer.</summary>
    public CombatVisuals Visuals { get; } = new();

    /// <summary>NPC definitions (VB6 <c>Npc()</c>), 1-based.</summary>
    public NpcDefinition[] Npcs { get; } = ContentArrays.New<NpcDefinition>(MaxNpcs);

    /// <summary>Spell definitions (VB6 <c>Spell()</c>), 1-based.</summary>
    public SpellDefinition[] Spells { get; } = ContentArrays.New<SpellDefinition>(MaxSpells);

    /// <summary>Resource definitions (VB6 <c>Resource()</c>), 1-based.</summary>
    public ResourceDefinition[] Resources { get; } = ContentArrays.New<ResourceDefinition>(MaxResources);

    /// <summary>Animation definitions (VB6 <c>Animation()</c>), 1-based.</summary>
    public AnimationDefinition[] Animations { get; } = ContentArrays.New<AnimationDefinition>(MaxAnimations);

    /// <summary>Pet definitions (VB6 <c>Pet()</c>), 1-based.</summary>
    public PetDefinition[] Pets { get; } = ContentArrays.New<PetDefinition>(MaxPets);

    public static short[] NewDataRevisions()
    {
        var revisions = new short[MaxDataRevision + 1];
        Array.Fill(revisions, (short)-1);
        return revisions;
    }

    public const int MaxDataRevision = (int)DataRevision.Pet;
}

/// <summary>A player as the client sees it (VB6 <c>Player()</c> and <c>TempPlayer()</c> merged).</summary>
public sealed class ClientPlayer
{
    public string Name = string.Empty;
    public int Level;
    public int Sprite;
    public int Map;
    public int X;
    public int Y;
    public Direction Dir;
    public byte Access;
    public byte Pk;
    public int Class;
    public int TenSecondLogoutTimer;
    public int KillCount;
    public int ItemLeft;
    public int ItemRight;
    public readonly int[] Stats = new int[StatCount + 1];
    public readonly int[] EquipmentStats = new int[StatCount + 1];
    public string GuildName = string.Empty;
    public string GuildTag = string.Empty;
    public int GuildColor;
    public byte CtfTeam;
    public byte IsMember;
    public byte Spec;
    public ClientPet Pet = new();
    public bool Invisible;
    public bool IsFrozen;
    public byte Transformed;

    // Movement animation (VB6 TempPlayer).
    public MovementType Moving;
    public int XOffset;
    public int YOffset;

    public bool IsPlaying => Name.Length > 0;
}

/// <summary>A player's pet as sent in PlayerData.</summary>
public sealed class ClientPet
{
    public bool Alive;
    public string Name = string.Empty;
    public int Sprite;
    public int Health;
    public int Mana;
    public int Level;
    public readonly byte[] Stats = new byte[StatCount + 1];
    public readonly int[] Spells = new int[MaxPetSpells + 1];
    public int X;
    public int Y;
    public Direction Dir;
    public int MaxHp;
    public int MaxMp;
    public int AttackBehaviour;
    public MovementType Moving;
    public int XOffset;
    public int YOffset;
}

/// <summary>A class as the server describes it for character creation (VB6 client <c>ClassRec</c>).</summary>
public sealed class ClassInfo
{
    public string Name = string.Empty;
    public int MaxHp;
    public int MaxMp;
    public int[] MaleSprites = [0];
    public int[] FemaleSprites = [0];
    public readonly int[] Stats = new int[StatCount + 1];
}

public sealed class PartyInfo
{
    public int Leader;
    public readonly int[] Members = new int[MaxPartyMembers + 1];
    public int MemberCount;

    public bool Contains(int playerIndex) => playerIndex > 0 && (Leader == playerIndex || Array.IndexOf(Members, playerIndex, 1) >= 0);
}

/// <summary>VB6 <c>CurrentWeather</c>, <c>CurrentFog*</c>, <c>CurrentTint*</c>.</summary>
public sealed class MapEffects
{
    public int Weather;
    public int WeatherIntensity;
    public int Fog;
    public int FogSpeed;
    public int FogOpacity;
    public int TintRed;
    public int TintGreen;
    public int TintBlue;
    public int TintAlpha;
}

/// <summary>A character slot on the character screen.</summary>
public sealed class CharacterSummary
{
    public string Name = string.Empty;
    public int Level;
    public int Class;
    public Sex Sex;
    public int Sprite;

    /// <summary>VB6: a slot is used when it has a name and a level.</summary>
    public bool IsUsed => Name.Trim().Length > 0 && Level > 0;
}
