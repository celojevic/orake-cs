using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;

namespace Orake.GameServer.Networking;

/// <summary>One connected game client (the VB6 per-index <c>player</c>/<c>tempplayer</c> pair).</summary>
public sealed class ClientSession
{
    public ClientSession(PacketConnection connection)
    {
        Connection = connection;
    }

    public int Slot => Connection.Slot;

    public PacketConnection Connection { get; }

    /// <summary>The logged-in account, or null before login.</summary>
    public Account? Account { get; set; }

    /// <summary>Selected character slot (1-3), or 0.</summary>
    public int CurrentCharacter { get; set; }

    /// <summary>In the world with a character (VB6 <c>tempplayer.InGame</c>).</summary>
    public bool InGame { get; set; }

    public bool IsPlaying => InGame && Connection.IsOpen;

    public byte Access => Account?.Access ?? 0;

    // Flood protection (VB6 DataTimer / DataPackets).
    internal long FloodWindowEnd;
    internal int PacketsInWindow;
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

    public ClientSession? FindByLogin(string login) =>
        All.FirstOrDefault(s => s.Account is not null && string.Equals(s.Account.LoginName, login.Trim(), StringComparison.OrdinalIgnoreCase));

    public void Send(ClientSession session, PacketWriter packet) => session.Connection.Send(packet);

    public void SendToAll(PacketWriter packet)
    {
        var framed = FrameDecoder.Frame(packet.WrittenSpan);
        foreach (var session in All)
        {
            session.Connection.Send(framed);
        }
    }

    public static PacketWriter Packet(ServerPacket id, int capacity = 64) => PacketWriter.ForMessage(id, capacity);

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
