using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Net.WebSockets;
using Orake.Client.Core.Features;
using Orake.Client.Core.State;
using Orake.Common.Networking;
using Orake.Common.Protocol;

namespace Orake.Client.Core;

/// <summary>
/// The game client without a renderer: the connection to a game server, the packet handlers (VB6
/// <c>modHandleData</c>), the senders (VB6 <c>modClientTCP</c>) and the client-side game state.
/// <para>
/// Packets are received on a background task and queued. Handlers only run inside <see cref="ProcessIncoming"/>,
/// on the caller's thread, the way VB6 handled socket data on its UI thread. A front end calls it once per frame and
/// reads <see cref="State"/> to draw; no locking is needed as long as both happen on the same thread.
/// </para>
/// </summary>
public sealed class GameClient : IDisposable
{
    private static readonly byte[] DisconnectedMarker = [];

    private readonly Dictionary<ServerPacket, Action<PacketReader>> _handlers = new();
    private readonly HashSet<ServerPacket> _reportedMissing = new();
    private readonly ConcurrentQueue<byte[]> _incoming = new();
    private PacketConnection? _connection;
    private CancellationTokenSource? _receiveCancellation;
    private long _nextSecond;

    public GameClient(IClientCache? cache = null, Action<string>? log = null)
    {
        Cache = cache ?? new InMemoryClientCache();
        Log = log ?? (_ => { });
        State = new ClientState();
        State.DataRevisions = Cache.LoadDataRevisions();

        Login = new LoginFeature(this);
        World = new WorldFeature(this);
        EventSystem = new EventFeature(this);
        Quests = new QuestFeature(this);
        Party = new PartyFeature(this);
        Minigames = new MinigameFeature(this);
        Items = new ItemsFeature(this);
        ShopBank = new ShopBankFeature(this);
        Trade = new TradeFeature(this);
        Market = new MarketFeature(this);
        Crafting = new CraftingFeature(this);
        Chat = new ChatFeature(this);
        Social = new SocialFeature(this);
        Admin = new AdminFeature(this);
        Session = new SessionFeature(this);
        Npcs = new NpcFeature(this);
        Combat = new CombatFeature(this);
        Spells = new SpellFeature(this);
        Pets = new PetFeature(this);
        Resources = new ResourceFeature(this);
        Animations = new AnimationFeature(this);
        Editors = new EditorFeature(this);
        foreach (var feature in new IClientFeature[] { Login, World, EventSystem, Quests, Party, Minigames, Items, ShopBank, Trade, Market, Crafting, Chat, Social, Admin, Session, Npcs, Combat, Spells, Pets, Resources, Animations, Editors })
        {
            feature.Register();
        }
    }

    public ClientState State { get; }

    /// <summary>What the client keeps on disk between sessions (maps, content, data revisions).</summary>
    public IClientCache Cache { get; }

    /// <summary>Notifications for the front end (windows to open, sounds to play, messages to show).</summary>
    public ClientEvents Events { get; } = new();

    internal Action<string> Log { get; }

    public LoginFeature Login { get; }

    public WorldFeature World { get; }

    /// <summary>NPC conversations, event definitions, switch and variable names (VB6 <c>modEvents</c>).</summary>
    public EventFeature EventSystem { get; }

    public QuestFeature Quests { get; }

    public PartyFeature Party { get; }

    /// <summary>Deathmatch and capture the flag.</summary>
    public MinigameFeature Minigames { get; }

    public ItemsFeature Items { get; }

    public ShopBankFeature ShopBank { get; }

    public TradeFeature Trade { get; }

    public MarketFeature Market { get; }

    public CraftingFeature Crafting { get; }

    public ChatFeature Chat { get; }

    public SocialFeature Social { get; }

    public AdminFeature Admin { get; }

    public SessionFeature Session { get; }

    public NpcFeature Npcs { get; }

    public CombatFeature Combat { get; }

    public SpellFeature Spells { get; }

    public PetFeature Pets { get; }

    public ResourceFeature Resources { get; }

    public AnimationFeature Animations { get; }

    /// <summary>The DevSuite editors (opening them and saving what they edit).</summary>
    public EditorFeature Editors { get; }

    public bool IsConnected => _connection?.IsOpen == true;

    /// <summary>Connects to a game server. Any previous connection is closed first (VB6 <c>changeServer</c>).</summary>
    public async Task ConnectAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        Disconnect();
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(host, port, cancellationToken);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        Start(new PacketConnection(0, socket));
    }

    /// <summary>
    /// Connects to a game server's WebSocket endpoint (<c>ws://host:port/game</c>), which carries the same packets as
    /// TCP. Browsers can't open TCP sockets, so the browser client uses this.
    /// </summary>
    public async Task ConnectWebSocketAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        Disconnect();
        var socket = new ClientWebSocket();
        try
        {
            await socket.ConnectAsync(uri, cancellationToken);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        var transport = new WebSocketTransport(socket, uri.Authority, uri.Host);
        Start(new PacketConnection(0, transport, () => FrameDecoder.DefaultMaxFrameLength));
    }

    /// <summary>Connects over a transport made elsewhere, such as a Player.IO room connection.</summary>
    public void Connect(IPacketTransport transport)
    {
        Disconnect();
        Start(new PacketConnection(0, transport, () => FrameDecoder.DefaultMaxFrameLength));
    }

    private void Start(PacketConnection connection)
    {
        var cancellation = new CancellationTokenSource();
        _connection = connection;
        _receiveCancellation = cancellation;
        _ = Task.Run(async () =>
        {
            await connection.ReceiveLoopAsync(
                payload =>
                {
                    _incoming.Enqueue(payload);
                    return ValueTask.CompletedTask;
                },
                cancellation.Token);
            _incoming.Enqueue(DisconnectedMarker);
        });
    }

    /// <summary>Closes the connection (VB6 <c>DestroyTCP</c>).</summary>
    public void Disconnect()
    {
        _receiveCancellation?.Cancel();
        _receiveCancellation = null;
        _connection?.Dispose();
        _connection = null;
    }

    /// <summary>Sends a packet built with <see cref="PacketWriter.ForMessage{TMessage}"/>. Does nothing when offline (VB6 <c>SendData</c>).</summary>
    public void Send(PacketWriter packet) => _connection?.Send(packet);

    /// <summary>Runs the handlers for the packets that have arrived. Returns how many were handled.</summary>
    public int ProcessIncoming(int maxPackets = int.MaxValue)
    {
        var handled = 0;
        while (handled < maxPackets && _incoming.TryDequeue(out var payload))
        {
            handled++;
            if (ReferenceEquals(payload, DisconnectedMarker))
            {
                State.InGame = false;
                Events.RaiseDisconnected();
                continue;
            }

            Dispatch(payload);
        }

        return handled;
    }

    /// <summary>
    /// The client-side timers of the VB6 game loop (<c>GameLoop</c>'s 25 ms and 1 s blocks): spell cooldowns and the cast
    /// lock every call, and once a second the game clock, buff timers, the capture the flag round, world blessings and
    /// the captcha countdown. A front end calls this every frame while in game; <paramref name="now"/> is
    /// <see cref="Environment.TickCount64"/> by default, the clock the handlers stamp times with.
    /// </summary>
    public void Update(long? now = null)
    {
        var tick = now ?? Environment.TickCount64;
        if (!State.InGame)
        {
            _nextSecond = tick + 1000;
            return;
        }

        Spells.Update(tick);
        if (tick < _nextSecond)
        {
            return;
        }

        _nextSecond = tick + 1000;
        foreach (var buff in State.Combat.Buffs)
        {
            if (buff.Type != 0 && buff.Timer > 0)
            {
                buff.Timer--;
            }
        }

        Session.AdvanceSecond();
        Events.RaiseSecondElapsed();
    }

    /// <summary>Processes packets until the condition holds; for tests and scripted clients.</summary>
    public async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (true)
        {
            ProcessIncoming();
            if (condition())
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The client did not reach the expected state in time.");
            }

            await Task.Delay(10);
        }
    }

    /// <summary>Registers the handler for a server packet. Each packet has one handler.</summary>
    internal void Register(ServerPacket id, Action<PacketReader> handler)
    {
        if (!_handlers.TryAdd(id, handler))
        {
            throw new InvalidOperationException($"Server packet {id} already has a handler.");
        }
    }

    /// <summary>The server packets that have a handler (for the port's progress check).</summary>
    public IReadOnlyCollection<ServerPacket> HandledPackets => _handlers.Keys;

    private void Dispatch(byte[] payload)
    {
        var reader = new PacketReader(payload);
        var id = reader.ReadInt32();
        if (reader.HasFailed || id < 1 || !Enum.IsDefined((ServerPacket)id))
        {
            // VB6 HandleData: an unknown message id ends the game.
            Log($"Unknown server packet {id}; disconnecting.");
            Disconnect();
            return;
        }

        var packet = (ServerPacket)id;
        if (packet == ServerPacket.Bundle)
        {
            List<byte[]> bundled;
            try
            {
                bundled = PacketBundle.Unpack(reader);
            }
            catch (InvalidDataException ex)
            {
                Log($"{ex.Message} Disconnecting.");
                Disconnect();
                return;
            }

            Events.RaisePacketHandled(packet);
            foreach (var inner in bundled)
            {
                Dispatch(inner);
            }

            return;
        }

        if (!_handlers.TryGetValue(packet, out var handler))
        {
            if (_reportedMissing.Add(packet))
            {
                Log($"Server packet {packet} has no client handler yet; ignoring.");
            }

            return;
        }

        handler(reader);
        Events.RaisePacketHandled(packet);
    }

    public void Dispose() => Disconnect();
}
