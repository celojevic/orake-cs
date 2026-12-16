using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.GameServer.Content;
using Orake.GameServer.Features;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Team deathmatch and capture the flag (VB6 modDeathMatch): joining and leaving the red and blue teams, scoring
/// flags on the CTF tiles, the match itself and its rewards.
/// <para>
/// VB6 never started a match: <c>LaunchMatch</c> had no callers (the LaunchCtf handler is commented out) and nothing
/// counted <c>CurrentMatchSeconds</c> down. The match flow is ported so an admin command can start it later
/// (<see cref="LaunchMatch"/>); here a running match counts down once per second and ends after 3 minutes, and kills
/// in a running deathmatch score with VB6's (otherwise unused) <c>AwardPointToTeam</c>.
/// </para>
/// </summary>
public sealed class DeathmatchService : IGameTicker
{
    public const int RewardItem = 125;
    public const int RewardAmount = 10;
    public const byte TeamRed = 1;
    public const byte TeamBlue = 2;
    public const int LobbyMap = 10;
    public const int BattleMap = 21;
    public const int RedBattleX = 8;
    public const int RedBattleY = 18;
    public const int BlueBattleX = 73;
    public const int BlueBattleY = 16;
    public const int TimeLimit = 180;
    public const int MaxTeamMates = 3;

    /// <summary>The team's game mode: 1 = deathmatch, 2 = capture the flag.</summary>
    private const byte CaptureTheFlag = 2;

    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly Inventory _inventory;
    private readonly MapItemService _mapItems;
    private readonly PlayerPersistence _persistence;
    private readonly WorldFeature _world;
    private readonly TeamSlot[] _red = GameConstants.OneBased<TeamSlot>(MaxTeamMates);
    private readonly TeamSlot[] _blue = GameConstants.OneBased<TeamSlot>(MaxTeamMates);
    private long _nextSecond;

    public DeathmatchService(
        ClientSessions sessions,
        ClientListener clients,
        GameContent content,
        GamePackets packets,
        Inventory inventory,
        MapItemService mapItems,
        PlayerPersistence persistence,
        WorldFeature world,
        Combat combat,
        SpellService spells)
    {
        _sessions = sessions;
        _content = content;
        _packets = packets;
        _inventory = inventory;
        _mapItems = mapItems;
        _persistence = persistence;
        _world = world;

        spells.DeathmatchBlocksWarp = BlocksWarp;
        combat.PlayerKilledPlayer += OnPlayerKilledPlayer;
        world.MapChanging += OnMapChanging;
        // After WorldFeature's LeftGame (subscribed first), so the player is re-saved in the lobby.
        clients.SessionClosed += OnSessionClosed;
    }

    public int RedPoints { get; private set; }

    public int BluePoints { get; private set; }

    /// <summary>Seconds left in the running match, 0 when no match is running (VB6 <c>CurrentMatchSeconds</c>).</summary>
    public int CurrentMatchSeconds { get; private set; }

    public void Tick(long now)
    {
        if (now < _nextSecond)
        {
            return;
        }

        _nextSecond = now + 1000;
        if (CurrentMatchSeconds > 0 && --CurrentMatchSeconds == 0)
        {
            CheckForVictory();
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Teams
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>HandleTeamChoice</c>: 1 or 2 joins that team (0 finds no team), 3 and up leaves.</summary>
    public void TeamChoice(ClientSession session, int team, int gameMode)
    {
        if (team < 3)
        {
            AddPlayerToTeam(session, team, gameMode);
        }
        else
        {
            LeaveTeam(session);
        }
    }

    private void AddPlayerToTeam(ClientSession session, int team, int gameMode)
    {
        if (session.Character is not { } c)
        {
            return;
        }

        for (var i = 1; i <= MaxTeamMates; i++)
        {
            if (_red[i].Player == session)
            {
                _packets.PlayerMsg(session, "You are already on the Red team!", ChatColor.BrightRed);
                return;
            }

            if (_blue[i].Player == session)
            {
                _packets.PlayerMsg(session, "You are already on the Blue team!", ChatColor.BrightRed);
                return;
            }
        }

        if (team is TeamRed or TeamBlue)
        {
            var slots = Team((byte)team);
            for (var i = 1; i <= MaxTeamMates; i++)
            {
                var slot = slots[i];
                if (slot.Player is not null)
                {
                    continue;
                }

                slot.Name = session.Name;
                slot.Alive = 1;
                slot.Points = 0;
                slot.Ctf = unchecked((byte)gameMode);
                slot.Player = session;
                session.DeathMatchTeamChoice = (byte)team;
                session.InDeathMatch = true;
                session.DeathMatchIndex = i;
                c.Flag = 0;
                _packets.PlayerMsg(session, team == TeamRed ? "You have joined the Red team!" : "You have joined the Blue team!",
                    team == TeamRed ? ChatColor.Red : ChatColor.Blue);
                _packets.CtfTeam(session, session.DeathMatchTeamChoice);
                return;
            }
        }

        _packets.PlayerMsg(session, "This team is already full.", ChatColor.BrightRed);
    }

    /// <summary>VB6 <c>PlayerLeaveTeam</c>. <paramref name="bypass"/> allows leaving a running match (disconnects).</summary>
    public void LeaveTeam(ClientSession session, bool bypass = false)
    {
        if (session.DeathMatchIndex == 0)
        {
            _packets.PlayerMsg(session, "You are not on a team!", ChatColor.BrightRed);
            return;
        }

        if (session.Character is not { } c)
        {
            return;
        }

        if (session.InDeathMatch)
        {
            if (CurrentMatchSeconds > 0 && session.InGame && !bypass)
            {
                _packets.PlayerMsg(session, "The match has already begun. You cannot leave!", ChatColor.BrightRed);
                return;
            }

            if (OwnSlot(session) is { } slot)
            {
                slot.Clear();
                c.Flag = 0;
                SendCtfMsg($"{session.Name} has left the {TeamName(session.DeathMatchTeamChoice)} team!", ChatColor.BrightGreen);
            }

            _packets.PlayerMsg(session, "You have left the match!", ChatColor.BrightRed);
            _packets.CtfTeam(session, 0);
            session.DeathMatchIndex = 0;
            session.InDeathMatch = false;
            session.DeathMatchTeamChoice = 0;
            TakeFlags(session);
        }

        session.DidTalkToDmTrainer = false;
    }

    // ---------------------------------------------------------------------------------------------
    // Capture the flag
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// VB6 <c>CheckCTFScore</c> + <c>SendScore</c>: a red player bringing the blue flag to a red tile (or the reverse)
    /// scores a point, and the flag goes back to its base.
    /// </summary>
    public bool OnCtfTile(ClientSession session, byte tileTeam)
    {
        var c = session.Character!;
        var enemyFlag = tileTeam == TeamRed ? Inventory.BlueFlag : Inventory.RedFlag;
        if (session.InDeathMatch && session.DeathMatchTeamChoice == tileTeam && _inventory.HasItem(session, enemyFlag) > 0)
        {
            _inventory.Take(session, enemyFlag, 1);
            _packets.Flags(session, 0);
            if (tileTeam == TeamRed)
            {
                RedPoints++;
            }
            else
            {
                BluePoints++;
            }

            c.Flag = 0;
            SendCtfMsg($"{session.Name} has redeemed a point for the {TeamName(tileTeam)} team by capturing the flag!", ChatColor.BrightGreen);
            ReturnFlag(enemyFlag);
        }

        SendScore(session);
        return true;
    }

    /// <summary>VB6 <c>spawnCtfFlag</c>: puts a flag back at its base unless it is already lying on the battle map.</summary>
    private void ReturnFlag(int flag)
    {
        if (BattleMap >= _content.Maps.Length || _mapItems.On(BattleMap).Skip(1).Any(i => i.ItemNum == flag))
        {
            return;
        }

        if (flag == Inventory.RedFlag)
        {
            _mapItems.Spawn(Inventory.RedFlag, 1, BattleMap, RedBattleX, RedBattleY);
        }
        else
        {
            _mapItems.Spawn(Inventory.BlueFlag, 1, BattleMap, BlueBattleX, BlueBattleY);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The match
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// VB6 <c>LaunchMatch</c>: needs three players on each team (or, with <paramref name="startAnyway"/>, one), warps
    /// them to the battle map and puts both flags at their bases.
    /// </summary>
    public void LaunchMatch(bool startAnyway = false)
    {
        if (CurrentMatchSeconds > 0)
        {
            return;
        }

        if (startAnyway)
        {
            if (!_red.Skip(1).Any(s => s.Player is not null) || !_blue.Skip(1).Any(s => s.Player is not null))
            {
                return;
            }

            if (ModesDiffer())
            {
                return;
            }
        }
        else
        {
            for (var i = 1; i <= MaxTeamMates; i++)
            {
                if (_red[i].Player is null || _blue[i].Player is null)
                {
                    return;
                }

                if (_red[i].Ctf == 1 && _blue[i].Ctf == CaptureTheFlag)
                {
                    SendCtfMsg("Match cannot proceed. The game type is not the same!", ChatColor.BrightRed);
                    return;
                }
            }
        }

        RedPoints = 0;
        BluePoints = 0;
        for (var i = 1; i <= MaxTeamMates; i++)
        {
            Start(_blue[i], BlueBattleX, BlueBattleY);
            Start(_red[i], RedBattleX, RedBattleY);
        }

        CurrentMatchSeconds = TimeLimit;
        _packets.ClientTimeToAll(CurrentMatchSeconds);
        _mapItems.Spawn(Inventory.RedFlag, 1, BattleMap, RedBattleX, RedBattleY);
        _mapItems.Spawn(Inventory.BlueFlag, 1, BattleMap, BlueBattleX, BlueBattleY);

        void Start(TeamSlot slot, int x, int y)
        {
            if (slot.Player is not { } player)
            {
                return;
            }

            _world.Warp(player, BattleMap, x, y);
            if (slot.Ctf == 1)
            {
                _packets.PlayerMsg(player, "The match has begun!", ChatColor.BrightCyan);
            }
            else
            {
                _packets.PlayerMsg(player, "Team Capture the Flag has begun!", ChatColor.BrightCyan);
                SendScore(player);
            }
        }

        bool ModesDiffer()
        {
            for (var i = 1; i <= MaxTeamMates; i++)
            {
                if (_red[i].Ctf == 1 && _blue[i].Ctf == CaptureTheFlag)
                {
                    SendCtfMsg("Match cannot proceed. The game type is not the same!", ChatColor.BrightRed);
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// VB6 <c>CheckForDeathmatchVictory</c>: announces the result, rewards the winners, takes one reward from the
    /// losers and returns everyone to the lobby. (VB6 stopped at the first team slot whose player had no character,
    /// leaving the teams full forever; such slots are skipped now.)
    /// </summary>
    public void CheckForVictory()
    {
        if (BluePoints > RedPoints)
        {
            SendCtfMsg("The Blue team has won this match!", ChatColor.BrightGreen);
            SendCtfMsg($"BLUE TEAM: {BluePoints} | RED TEAM: {RedPoints} !", ChatColor.BrightGreen);
            Reward(TeamBlue);
            RemoveReward(TeamRed);
        }
        else if (RedPoints > BluePoints)
        {
            SendCtfMsg("The Red team has won this match!", ChatColor.BrightGreen);
            SendCtfMsg($"Red TEAM: {RedPoints} | BLUE TEAM: {BluePoints} !", ChatColor.BrightGreen);
            Reward(TeamRed);
            RemoveReward(TeamBlue);
        }
        else
        {
            SendCtfMsg("The match resulted in a tie! There is no winner!", ChatColor.BrightGreen);
            SendCtfMsg($"BLUE TEAM: {BluePoints} | RED TEAM: {RedPoints} !", ChatColor.BrightGreen);
        }

        BluePoints = 0;
        RedPoints = 0;
        CurrentMatchSeconds = 0;

        for (var i = 1; i <= MaxTeamMates; i++)
        {
            ReturnToLobby(_blue[i].Player);
            ReturnToLobby(_red[i].Player);
        }

        foreach (var slot in _red.Skip(1).Concat(_blue.Skip(1)))
        {
            slot.Reset();
        }
    }

    private void ReturnToLobby(ClientSession? player)
    {
        if (player is null || !_sessions.IsCurrent(player) || !player.IsPlaying || !player.InDeathMatch)
        {
            return;
        }

        _world.Warp(player, LobbyMap, 5, 5);
        _packets.PlayerMsg(player, "You have been returned to the lobby!", ChatColor.BrightCyan);
        player.InDeathMatch = false;
        player.DeathMatchTeamChoice = 0;
        player.DeathMatchIndex = 0;
        player.Character!.Flag = 0;
        _packets.PlayerMsg(player, "The match is now over!", ChatColor.BrightRed);
        _packets.CtfTeam(player, 0);
        SendScore(player);
        TakeFlags(player);
        _packets.Flags(player, 0);
    }

    /// <summary>VB6 <c>RewardCtf</c> / <c>GiveCtfItem</c>.</summary>
    private void Reward(byte team)
    {
        foreach (var slot in Team(team).Skip(1))
        {
            if (slot.Player is not { Character: { } c } player || !_sessions.IsCurrent(player))
            {
                continue;
            }

            var inv = _inventory.FindOpenSlot(player, RewardItem);
            if (inv != 0)
            {
                c.Inventory[inv].ItemNum = RewardItem;
                c.Inventory[inv].Value += RewardAmount;
                _persistence.SaveAccount(player);
                _packets.InventoryUpdate(player, inv);
            }
        }

        SendCtfMsg($"{TeamName(team)} team won {RewardAmount}  {RewardName} !", team == TeamRed ? ChatColor.Orange : ChatColor.Cyan);
    }

    /// <summary>VB6 <c>RemoveCtfReward</c> / <c>RemoveCtfItem</c>.</summary>
    private void RemoveReward(byte team)
    {
        foreach (var slot in Team(team).Skip(1))
        {
            if (slot.Player is not { Character: { } c } player || !_sessions.IsCurrent(player))
            {
                continue;
            }

            var inv = _inventory.FindItem(player, RewardItem);
            if (inv != 0)
            {
                if (c.Inventory[inv].Value <= 1)
                {
                    c.Inventory[inv].ItemNum = 0;
                    c.Inventory[inv].Value = 0;
                }
                else
                {
                    c.Inventory[inv].Value--;
                }

                _packets.InventoryUpdate(player, inv);
                _persistence.SaveAccount(player);
            }
        }

        SendCtfMsg($"{TeamName(team)} team lost 1  {RewardName} !", team == TeamRed ? ChatColor.Orange : ChatColor.Cyan);
    }

    /// <summary>VB6 <c>AwardPointToTeam</c>: a kill scores for the killer's team, except in capture the flag.</summary>
    private void AwardPoint(ClientSession session)
    {
        if (session.DeathMatchIndex == 0 || !session.InDeathMatch || OwnSlot(session) is not { } slot || slot.Ctf == CaptureTheFlag)
        {
            return;
        }

        if (session.DeathMatchTeamChoice == TeamRed)
        {
            RedPoints++;
        }
        else
        {
            BluePoints++;
        }

        slot.Points++;
        _packets.PlayerMsg(session, "You scored a point for your team!", ChatColor.BrightGreen);
        SendCtfMsg($"{session.Name} scored a point for the {TeamName(session.DeathMatchTeamChoice)} team!", ChatColor.BrightGreen);
    }

    // ---------------------------------------------------------------------------------------------
    // Hooks
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Warp spells don't work for players in a running match on the battle map. (VB6 compared the map of the NPC
    /// the player last talked to, <c>tempplayer.MapNum</c>, instead of the player's map.)
    /// </summary>
    private bool BlocksWarp(ClientSession session) => CurrentMatchSeconds > 0 && session.InDeathMatch && session.Map == BattleMap;

    private void OnPlayerKilledPlayer(ClientSession killer, ClientSession victim)
    {
        if (CurrentMatchSeconds > 0 && victim.InDeathMatch && killer.InDeathMatch && killer.DeathMatchTeamChoice != victim.DeathMatchTeamChoice)
        {
            AwardPoint(killer);
            SendScore(killer);
        }
    }

    /// <summary>
    /// VB6 <c>PlayerWarp</c>: a team member changing maps, other than leaving the lobby or going to the battle map,
    /// loses their team place (but stays flagged as in the deathmatch, as in VB6). VB6 checked the map of the NPC the
    /// player last talked to instead of the destination map.
    /// </summary>
    private void OnMapChanging(ClientSession session, int oldMap, int newMap)
    {
        if (session.DeathMatchTeamChoice is not (TeamRed or TeamBlue) || oldMap == LobbyMap || newMap == BattleMap)
        {
            return;
        }

        if (OwnSlot(session) is { } slot)
        {
            slot.Clear();
            session.Character!.Flag = 0;
            SendCtfMsg($"{session.Name} has left the {TeamName(session.DeathMatchTeamChoice)} team!", ChatColor.BrightGreen);
        }
    }

    /// <summary>VB6 <c>LeftGame</c>: a carried flag goes back to its base and the player is saved in the lobby.</summary>
    private void OnSessionClosed(ClientSession session)
    {
        if (session.Account is null || session.Character is not { } c || !session.InDeathMatch)
        {
            return;
        }

        if (c.Flag == 2)
        {
            ReturnFlag(Inventory.BlueFlag);
        }

        if (c.Flag == 1)
        {
            ReturnFlag(Inventory.RedFlag);
        }

        c.Flag = 0;
        _packets.Flags(session, 0);
        LeaveTeam(session, bypass: true);
        c.Map = LobbyMap;
        c.X = 5;
        c.Y = 5;
        session.InDeathMatch = false;
        session.DeathMatchTeamChoice = 0;
        session.DeathMatchIndex = 0;
        session.DidTalkToDmTrainer = false;
        _persistence.SaveAccount(session);
    }

    // ---------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>SendScore</c>: the score to everyone on the player's map.</summary>
    public void SendScore(ClientSession session) => _packets.CtfScore(session, RedPoints, BluePoints);

    /// <summary>VB6 <c>sendctfmsg</c>: a global-style message to every team member.</summary>
    private void SendCtfMsg(string message, ChatColor color)
    {
        var p = ClientSessions.Packet(ServerPacket.GlobalMsg, message.Length + 12);
        p.WriteString(message);
        p.WriteInt32((int)color);
        for (var i = 1; i <= MaxTeamMates; i++)
        {
            if (_red[i].Player is { } red)
            {
                ClientSessions.SendTo(red, p);
            }

            if (_blue[i].Player is { } blue)
            {
                ClientSessions.SendTo(blue, p);
            }
        }
    }

    private void TakeFlags(ClientSession session)
    {
        if (_inventory.HasItem(session, Inventory.RedFlag) > 0)
        {
            _inventory.Take(session, Inventory.RedFlag, 10);
        }

        if (_inventory.HasItem(session, Inventory.BlueFlag) > 0)
        {
            _inventory.Take(session, Inventory.BlueFlag, 10);
        }
    }

    /// <summary>VB6 used the untrimmed fixed-length item name in the reward messages.</summary>
    private string RewardName => RewardItem < _content.Items.Length ? _content.Items[RewardItem].Name.TrimEnd((char)0) : string.Empty;

    private TeamSlot[] Team(byte team) => team == TeamRed ? _red : _blue;

    private TeamSlot? OwnSlot(ClientSession session)
    {
        if (session.DeathMatchIndex is < 1 or > MaxTeamMates || session.DeathMatchTeamChoice is not (TeamRed or TeamBlue))
        {
            return null;
        }

        var slot = Team(session.DeathMatchTeamChoice)[session.DeathMatchIndex];
        return slot.Player == session ? slot : null;
    }

    private static string TeamName(byte team) => team == TeamRed ? "Red" : "Blue";

    /// <summary>VB6 <c>DeathMatchType</c>.</summary>
    internal sealed class TeamSlot
    {
        public string Name = string.Empty;
        public byte Alive;
        public int Points;
        /// <summary>1 = deathmatch, 2 = capture the flag.</summary>
        public byte Ctf;
        public ClientSession? Player;

        /// <summary>Leaving a team clears the game mode too (VB6 <c>PlayerLeaveTeam</c>).</summary>
        public void Clear()
        {
            Reset();
            Ctf = 0;
        }

        /// <summary>VB6 <c>ResetTeams</c> keeps the game mode.</summary>
        public void Reset()
        {
            Name = string.Empty;
            Alive = 0;
            Points = 0;
            Player = null;
        }
    }
}
