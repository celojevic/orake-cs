using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;

namespace Orake.GameServer.Networking;

/// <summary>
/// One connected game client: the VB6 per-index <c>player</c> (the account) plus the <c>tempplayer</c> state.
/// Only touched from the game loop. Systems with a lot of per-player state keep it in their own partial file
/// (<c>ClientSession.*.cs</c>).
/// </summary>
public sealed partial class ClientSession
{
    public ClientSession(PacketConnection connection)
    {
        Connection = connection;
    }

    public int Slot => Connection.Slot;

    public PacketConnection Connection { get; }

    /// <summary>The logged-in account, or null before login.</summary>
    public Account? Account { get; set; }

    public PlayerBanks Banks { get; set; } = new();

    /// <summary>Selected character slot (1-3), or 0.</summary>
    public int CurrentCharacter { get; set; }

    /// <summary>The selected character, or null.</summary>
    public Character? Character =>
        Account is not null && CurrentCharacter is >= 1 and <= GameConstants.MaxPlayerCharacters ? Account.Characters[CurrentCharacter] : null;

    /// <summary>In the world with a character (VB6 <c>tempplayer.InGame</c>).</summary>
    public bool InGame { get; set; }

    public bool IsPlaying => InGame && Connection.IsOpen && Character is not null;

    public bool IsLoggedIn => Account is not null && Account.LoginName.Length > 0;

    public byte Access => Account?.Access ?? 0;

    public string Login => Account?.LoginName ?? string.Empty;

    /// <summary>Character name without padding (VB6 <c>GetPlayerName</c>).</summary>
    public string Name => Character is { } c ? VbString.TrimToNull(c.Name) : string.Empty;

    public int Map => Character?.Map ?? 0;

    // ----- VB6 tempplayer fields -----

    /// <summary>Set while JoinGame runs; also guards against overlapping login requests.</summary>
    public bool LoggingIn;
    public bool LoginInProgress;
    public bool GettingMap;
    /// <summary>Content revisions the client has cached, indexed by <see cref="DataRevision"/>.</summary>
    public readonly short[] ClientRevisions = new short[10];

    /// <summary>What the client understands beyond the VB6 protocol (sent after the version at login).</summary>
    public ClientFeatures Features;
    public int Target;
    public TargetType TargetType;
    public int InShop;
    public bool InBank;
    public int BankUsed;
    public bool InMarket;
    public int InTrade;
    public bool Transformed;
    public bool Invisible;
    public bool InDeath;
    public byte InSpec;
    public int CurrentEvent;
    public int StunDuration;
    /// <summary>Spell slot being cast (0 = none), when the cast started, and at whom.</summary>
    public int SpellBufferSpell;
    public long SpellBufferTimer;
    public int SpellBufferTarget;
    public TargetType SpellBufferTargetType;
    /// <summary>When each spell slot can be cast again.</summary>
    public readonly long[] SpellCooldowns = new long[GameConstants.MaxPlayerSpells + 1];
    public readonly OverTimeEffect[] Dots = GameConstants.OneBased<OverTimeEffect>(GameConstants.MaxDots);
    public readonly OverTimeEffect[] Hots = GameConstants.OneBased<OverTimeEffect>(GameConstants.MaxDots);
    public bool InDeathMatch;
    public byte DeathMatchTeamChoice;
    public int DeathMatchIndex;
    public int GuildSlot;
    public int TempPetNum;
    public int InParty;
    public int HighStat;
    public readonly byte[] Craft = new byte[6];
    public readonly BuffType[] Buffs = new BuffType[GameConstants.MaxBuffs + 1];
    public readonly int[] BuffValues = new int[GameConstants.MaxBuffs + 1];
    /// <summary>Seconds left on each buff.</summary>
    public readonly int[] BuffTimers = new int[GameConstants.MaxBuffs + 1];
    /// <summary>Potion cooldowns: the item used, cleared after two 1-second cycles.</summary>
    public int HpPot;
    public int HpCycle;
    public int MpPot;
    public int MpCycle;
    /// <summary>Inventory slot of a name-change item waiting for the new name.</summary>
    public int TempInvSlot;
    public long ItemUseTimer;
    public byte CurrentSpec;
    public long SpecTimer;
    // Combat
    public long AttackTimer;
    public long AttackCountTimer;
    public long DeathTimer;
    public bool StopRegen;
    public long StopRegenTimer;
    public int SingleAttacker;
    public long SingleAttackerTimer;
    /// <summary>Percent of damage reflected by an active counter spell.</summary>
    public int InCounter;
    public long StunTimer;
    public bool DidTalkToDmTrainer;
    /// <summary>NPC number the player is talking to (events), and where.</summary>
    public int InChatWith;
    public int ChatMap;
    public int ChatMapNpc;
    public long MovementTimer;
    public int MovementCount;
    public int AttackCount;
    public long ChatTimer;
    public int ChatCount;

    // Flood protection (VB6 DataTimer / DataPackets).
    internal long FloodWindowEnd;
    internal int PacketsInWindow;
}

/// <summary>A damage- or heal-over-time spell on a player or NPC (VB6 <c>DoTRec</c>).</summary>
public sealed class OverTimeEffect
{
    public bool Used;
    public int Spell;
    public long Timer;
    public long StartTime;
    /// <summary>Who cast it: a player slot or (for NPC spells) a map NPC slot.</summary>
    public int Caster;
    public TargetType CasterType;
    public Stat Stat;

    public void Clear()
    {
        Used = false;
        Spell = 0;
        Timer = 0;
        StartTime = 0;
        Caster = 0;
    }

    /// <summary>VB6 <c>AddDoT_*</c> / <c>AddHoT_*</c>: refresh the same spell, else take the first free slot.</summary>
    public static void Add(OverTimeEffect[] effects, int spell, int caster, TargetType casterType, Stat stat, long now)
    {
        for (var i = 1; i < effects.Length; i++)
        {
            var e = effects[i];
            if (e.Spell == spell || !e.Used)
            {
                e.Used = true;
                e.Spell = spell;
                e.Timer = now;
                e.StartTime = now;
                e.Caster = caster;
                e.CasterType = casterType;
                e.Stat = stat;
                return;
            }
        }
    }

    public static void ClearAll(OverTimeEffect[] effects)
    {
        foreach (var e in effects.Skip(1))
        {
            e.Clear();
        }
    }
}

/// <summary>The connection slots (1..MaxPlayers). Accessed only from the game loop.</summary>
public sealed class ClientSessions
{
    private readonly ClientSession?[] _slots;

    public ClientSessions(int maxPlayers)
    {
        _slots = new ClientSession?[maxPlayers + 1];
    }

    public int Capacity => _slots.Length - 1;

    /// <summary>Highest slot in use (VB6 <c>Player_HighIndex</c>); loops can stop here.</summary>
    public int HighIndex { get; private set; }

    public ClientSession? this[int slot] => slot >= 1 && slot <= Capacity ? _slots[slot] : null;

    public int Count => _slots.Count(s => s is not null);

    public IEnumerable<ClientSession> All => _slots.OfType<ClientSession>();

    public IEnumerable<ClientSession> Playing => All.Where(s => s.IsPlaying);

    public IEnumerable<ClientSession> PlayingOnMap(int map) => Playing.Where(s => s.Map == map);

    public int FindFreeSlot() => Array.FindIndex(_slots, 1, s => s is null);

    public void Add(ClientSession session)
    {
        _slots[session.Slot] = session;
        UpdateHighIndex();
    }

    public void Remove(ClientSession session)
    {
        if (_slots[session.Slot] == session)
        {
            _slots[session.Slot] = null;
            UpdateHighIndex();
        }
    }

    public bool IsCurrent(ClientSession session) => _slots[session.Slot] == session && session.Connection.IsOpen;

    /// <summary>Any connected client logged into this account (VB6 <c>IsMultiAccounts</c>).</summary>
    public ClientSession? FindByLogin(string login) =>
        All.FirstOrDefault(s => s.Connection.IsOpen && string.Equals(s.Login, login.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A playing character whose name starts with (or equals) <paramref name="name"/>, case-insensitive
    /// (VB6 <c>FindPlayer</c>).
    /// </summary>
    public ClientSession? FindPlayer(string name)
    {
        var wanted = VbString.TrimToNull(name);
        return Playing.FirstOrDefault(s =>
            s.Name.Length >= wanted.Length &&
            (s.Name.StartsWith(wanted, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)));
    }

    public static PacketWriter Packet(ServerPacket id, int capacity = 64) => PacketWriter.ForMessage(id, capacity);

    // VB6 SendDataTo* helpers. Like VB6, broadcasts only reach clients that are in game.

    public static void SendTo(ClientSession session, PacketWriter packet) => session.Connection.Send(packet);

    public void SendToAll(PacketWriter packet) => Broadcast(packet, Playing);

    public void SendToAllBut(ClientSession except, PacketWriter packet) => Broadcast(packet, Playing.Where(s => s != except));

    public void SendToMap(int map, PacketWriter packet) => Broadcast(packet, PlayingOnMap(map));

    public void SendToMapBut(ClientSession except, int map, PacketWriter packet) =>
        Broadcast(packet, PlayingOnMap(map).Where(s => s != except));

    private static void Broadcast(PacketWriter packet, IEnumerable<ClientSession> targets)
    {
        var framed = FrameDecoder.Frame(packet.WrittenSpan);
        foreach (var session in targets.ToList())
        {
            session.Connection.Send(framed);
        }
    }

    private void UpdateHighIndex()
    {
        HighIndex = 0;
        for (var i = Capacity; i >= 1; i--)
        {
            if (_slots[i] is not null)
            {
                HighIndex = i;
                return;
            }
        }
    }
}
