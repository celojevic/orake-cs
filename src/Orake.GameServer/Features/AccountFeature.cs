using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.Common.Auth;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Storage;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Account creation, login and the character screen (VB6 HandleNewAccount, HandleLogin, HandleRequestNewChar,
/// HandleAddChar, HandleRequestUseChar, HandleRequestDelChar). Credentials go through <see cref="IAuthenticator"/>.
/// </summary>
public sealed class AccountFeature : IGameFeature
{
    private const string BannedMessage = "You have been banned from Orake Classic and can no longer play.";
    private const string AlreadyConnectedMessage = "You are already connected to the game!";
    private const string BadCredentialsMessage = "Incorrect password or username.";
    private const string NameInUseMessage = "Sorry, but that name is in use!";
    private const string InvalidNameMessage = "Invalid name. Only letters, numbers, spaces, and underscores are allowed in names.";
    private const string AccountLengthMessage = "Your account name must be between 3 and 12 characters long. Your password must be between 3 and 20 characters long.";

    private readonly GameServerOptions _options;
    private readonly ClientSessions _sessions;
    private readonly ClientListener _clients;
    private readonly IAuthenticator _auth;
    private readonly IAccountStore _accounts;
    private readonly ICharacterNameRegistry _names;
    private readonly ISecurityList _security;
    private readonly MainServerLink _mainServer;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly PlayerStats _stats;
    private readonly PlayerPersistence _persistence;
    private readonly WorldFeature _worldFeature;
    private readonly ILogger<AccountFeature> _logger;
    private readonly (int Major, int Minor, int Revision) _requiredVersion;

    public AccountFeature(
        IOptions<GameServerOptions> options,
        ClientSessions sessions,
        ClientListener clients,
        IAuthenticator auth,
        IAccountStore accounts,
        ICharacterNameRegistry names,
        ISecurityList security,
        MainServerLink mainServer,
        GameContent content,
        GameWorld world,
        GamePackets packets,
        PlayerStats stats,
        PlayerPersistence persistence,
        WorldFeature worldFeature,
        ILogger<AccountFeature> logger)
    {
        _options = options.Value;
        _sessions = sessions;
        _clients = clients;
        _auth = auth;
        _accounts = accounts;
        _names = names;
        _security = security;
        _mainServer = mainServer;
        _content = content;
        _world = world;
        _packets = packets;
        _stats = stats;
        _persistence = persistence;
        _worldFeature = worldFeature;
        _logger = logger;
        var parts = _options.RequiredClientVersion.Split('.').Select(int.Parse).ToArray();
        _requiredVersion = (parts[0], parts[1], parts[2]);
    }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.NewAccount, HandleNewAccountAsync);
        router.Register(ClientPacket.DelAccount, (_, _) => { }); // disabled in VB6 too
        router.Register(ClientPacket.Login, HandleLoginAsync);
        router.Register(ClientPacket.UseChar, HandleUseCharTrap);
        router.Register(ClientPacket.RequestNewChar, HandleRequestNewChar);
        router.Register(ClientPacket.AddChar, HandleAddCharAsync);
        router.Register(ClientPacket.RequestUseChar, HandleRequestUseCharAsync);
        router.Register(ClientPacket.RequestDelChar, HandleRequestDelCharAsync);
    }

    /// <summary>VB6 <c>isAlphaNumeric</c>: letters, digits, spaces and underscores; empty is not allowed.</summary>
    public static bool IsValidName(string name) =>
        name.Length > 0 && name.All(c => c == ' ' || c == '_' || c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9');

    /// <summary>Character names being checked and added to the list of names right now (see HandleAddCharAsync).</summary>
    private readonly HashSet<string> _namesBeingTaken = new(StringComparer.OrdinalIgnoreCase);

    private void Alert(ClientSession session, string message, bool close = false) => _clients.AlertMsg(session, message, close);

    private bool IsOnlineElsewhere(string login) =>
        _mainServer.Online.Skip(1).Any(p => string.Equals(VbString.TrimToNull(p.LoginName), VbString.TrimToNull(login), StringComparison.OrdinalIgnoreCase));

    private bool IsOnOtherServer(ClientSession session) =>
        _mainServer.Online.Skip(1).Any(p =>
            string.Equals(p.LoginName.Trim(), session.Login, StringComparison.OrdinalIgnoreCase) && p.ServerNum != _options.ServerNumber);

    // ---------------------------------------------------------------------------------------------

    private async Task HandleNewAccountAsync(ClientSession session, PacketReader reader)
    {
        if (session.IsPlaying || session.IsLoggedIn || session.LoginInProgress)
        {
            return;
        }

        var name = reader.ReadString();
        var password = reader.ReadString();
        var email = reader.ReadString();
        var mac = reader.ReadString();
        var hardwareId = reader.ReadString();
        session.Features = reader.Remaining >= 4 ? (ClientFeatures)reader.ReadInt32() : ClientFeatures.None;

        var trimmedName = VbString.TrimToNull(name);
        var trimmedPassword = VbString.TrimToNull(password);
        if (trimmedName.Length is < 3 or > GameConstants.AccountLength || trimmedPassword.Length is < 3 or > GameConstants.NameLength)
        {
            Alert(session, AccountLengthMessage, close: true);
            return;
        }

        if (!name.All(c => c == ' ' || c == '_' || c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'))
        {
            Alert(session, InvalidNameMessage, close: true);
            return;
        }

        session.LoginInProgress = true;
        try
        {
            // Checked here as well as by the authenticator, so a provider swap can never overwrite existing game data.
            if (await _accounts.ExistsAsync(name))
            {
                if (_sessions.IsCurrent(session))
                {
                    Alert(session, "Sorry, that account name is already taken!", close: true);
                }

                return;
            }

            var account = new Account
            {
                Login = VbString.ToFixed(name, GameConstants.AccountLength),
                EmailAddress = VbString.ToFixed(email, GameConstants.EmailLength),
                MacAddress = mac,
                Hdid = hardwareId,
            };

            var result = await _auth.RegisterAsync(new Credentials(name, password, mac, hardwareId, session.Connection.RemoteIp), email, account);
            if (!_sessions.IsCurrent(session))
            {
                return;
            }

            if (result.Status == AuthStatus.LoginTaken)
            {
                Alert(session, "Sorry, that account name is already taken!", close: true);
                return;
            }

            if (!result.Succeeded)
            {
                Alert(session, "Account creation is unavailable right now. Please try again later.", close: true);
                return;
            }

            session.Account = account;
            session.Banks = new PlayerBanks();
            _persistence.SaveAccount(session);
            _persistence.SaveBanks(session);
            _logger.LogInformation("Account {Login} created from {Ip}", account.LoginName, session.Connection.RemoteIp);

            _packets.Classes(session, newCharacterOnly: false);
            _packets.CharacterList(session);
        }
        finally
        {
            session.LoginInProgress = false;
        }
    }

    private async Task HandleLoginAsync(ClientSession session, PacketReader reader)
    {
        if (session.IsPlaying || session.IsLoggedIn || session.LoginInProgress)
        {
            return;
        }

        var name = reader.ReadString();
        if (!IsValidName(name))
        {
            Alert(session, "Invalid name. Only letters, numbers, spaces, and underscores are allowed.");
            return;
        }

        session.LoginInProgress = true;
        try
        {
            if (await _security.GetAsync(SecurityListKind.AccountLock, name) == "1")
            {
                Alert(session, "This account has been locked and is not currently accessible.");
                return;
            }

            if (_sessions.FindByLogin(name) is not null)
            {
                Alert(session, "You are already logged in.");
                return;
            }

            var password = reader.ReadString();
            var mac = reader.ReadString();
            var hardwareId = reader.ReadString();
            var version = (reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            session.Features = reader.Remaining >= 4 ? (ClientFeatures)reader.ReadInt32() : ClientFeatures.None;
            if (version != _requiredVersion)
            {
                Alert(session, "You have an outdated client! Please get the update by restarting Steam!");
                return;
            }

            if (await _security.GetAsync(SecurityListKind.Mac, mac) == "1" || await _security.GetAsync(SecurityListKind.HardDisk, hardwareId) == "1")
            {
                Alert(session, BannedMessage);
                return;
            }

            if (_world.IsShuttingDown)
            {
                Alert(session, "Server is either rebooting or being shutdown.");
                return;
            }

            if (name.Length < 3 || password.Length < 3)
            {
                Alert(session, "Your name and password must be at least three characters in length.");
                return;
            }

            if (IsOnlineElsewhere(name))
            {
                Alert(session, AlreadyConnectedMessage, close: true);
                return;
            }

            AuthResult result;
            Account? account;
            try
            {
                result = await _auth.AuthenticateAsync(new Credentials(name, password, mac, hardwareId, session.Connection.RemoteIp));
                account = result.Succeeded ? await _accounts.LoadAsync(name) : null;
            }
            catch (InvalidDataException ex)
            {
                // Never let a player in on an account that didn't load right: the next save would overwrite it.
                _logger.LogError(ex, "Could not load the account of {Login}", name);
                if (_sessions.IsCurrent(session))
                {
                    Alert(session, "Your account could not be loaded. Please contact the staff.");
                }

                return;
            }
            if (!_sessions.IsCurrent(session))
            {
                return;
            }

            if (account is null)
            {
                Alert(session, result.Status == AuthStatus.Unavailable
                    ? "Login is unavailable right now. Please try again later."
                    : BadCredentialsMessage);
                return;
            }

            // Other connections ran while this one waited for storage: one of them may hold the account by now.
            if (_sessions.FindByLogin(name) is not null)
            {
                Alert(session, "You are already logged in.");
                return;
            }

            if (IsOnlineElsewhere(name))
            {
                Alert(session, AlreadyConnectedMessage, close: true);
                return;
            }

            // Accounts created before MAC/HDID tracking get them on first login.
            var filledIds = false;
            if (account.MacAddress.Length == 0 && account.Hdid.Length == 0)
            {
                account.MacAddress = mac;
                account.Hdid = hardwareId;
                filledIds = true;
            }

            session.Account = account;
            session.Banks = await _accounts.LoadBanksAsync(account.LoginName);
            if (!_sessions.IsCurrent(session))
            {
                return;
            }

            if (filledIds)
            {
                _persistence.SaveAccount(session);
            }

            _logger.LogInformation("{Login} logged in from {Ip}", account.LoginName, session.Connection.RemoteIp);
            _packets.Classes(session, newCharacterOnly: false);
            _packets.CharacterList(session);
            if (_requiredVersion.CompareTo((2, 1, 0)) >= 0)
            {
                // Added in 2.1.0. Older clients call DestroyGame on any packet id they don't know.
                _packets.MenuWornEquipment(session);
            }
        }
        finally
        {
            session.LoginInProgress = false;
        }
    }

    /// <summary>
    /// CUseChar is never sent by the real client (it uses CRequestUseChar); VB6 used it as a trap for packet
    /// editors. It is logged and the client disconnected.
    /// </summary>
    private void HandleUseCharTrap(ClientSession session, PacketReader reader)
    {
        _logger.LogWarning("Client {Slot} ({Ip}, login '{Login}') sent the CUseChar trap packet", session.Slot, session.Connection.RemoteIp, session.Login);
        Alert(session, "Got you!", close: true);
    }

    private bool SelectCharacterSlot(ClientSession session, int slot)
    {
        if (slot is < 1 or > GameConstants.MaxPlayerCharacters || !session.IsLoggedIn)
        {
            return false;
        }

        if (IsOnOtherServer(session))
        {
            Alert(session, AlreadyConnectedMessage, close: true);
            return false;
        }

        session.CurrentCharacter = slot;
        return true;
    }

    private void ReadClientRevisions(ClientSession session, PacketReader reader)
    {
        for (var i = 1; i <= 9; i++)
        {
            session.ClientRevisions[i] = reader.ReadInt16();
        }
    }

    private void HandleRequestNewChar(ClientSession session, PacketReader reader)
    {
        if (SelectCharacterSlot(session, reader.ReadInt32()) && !session.IsPlaying)
        {
            _packets.Classes(session, newCharacterOnly: true);
        }
    }

    private async Task HandleRequestUseCharAsync(ClientSession session, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        ReadClientRevisions(session, reader);
        if (!SelectCharacterSlot(session, slot) || session.IsPlaying)
        {
            return;
        }

        session.Banks = await _accounts.LoadBanksAsync(session.Login);
        if (_sessions.IsCurrent(session))
        {
            _worldFeature.UseCharacter(session);
        }
    }

    private async Task HandleRequestDelCharAsync(ClientSession session, PacketReader reader)
    {
        if (!SelectCharacterSlot(session, reader.ReadInt32()) || session.IsPlaying)
        {
            return;
        }

        var character = session.Character!;
        var name = VbString.TrimToNull(character.Name);
        if (name.Length > 0)
        {
            await _names.RemoveAsync(name);
        }

        session.Account!.Characters[session.CurrentCharacter] = new Character();
        _persistence.SaveAccount(session);
        _packets.CharacterList(session);
    }

    private async Task HandleAddCharAsync(ClientSession session, PacketReader reader)
    {
        if (session.IsPlaying || !session.IsLoggedIn)
        {
            return;
        }

        var name = reader.ReadString();
        var sex = reader.ReadInt32();
        var classNum = reader.ReadInt32();
        var spriteChoice = reader.ReadInt32();
        ReadClientRevisions(session, reader);

        if (VbString.TrimToNull(name).Length < 3)
        {
            Alert(session, "Character name must be at least three characters in length.");
            return;
        }

        if (!IsValidName(VbString.Trim(name)))
        {
            Alert(session, InvalidNameMessage);
            return;
        }

        if (sex is < 0 or > 1 || classNum is < 1 or > GameConstants.MaxClasses || spriteChoice is < 0 or > 10)
        {
            return;
        }

        if (session.Character is not { } character)
        {
            return;
        }

        if (VbString.TrimToNull(character.Name).Length > 0)
        {
            Alert(session, "Character already exists!");
            return;
        }

        // Other connections' packets are handled while this one waits for the list of names, so the name is held
        // from the check until it is in the list: two characters made at the same moment can't both get it.
        var held = name.Trim();
        if (!_namesBeingTaken.Add(held))
        {
            Alert(session, NameInUseMessage);
            return;
        }

        try
        {
            var nameTaken = await _names.IsTakenAsync(name)
                || _sessions.Playing.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (!_sessions.IsCurrent(session) || session.IsPlaying)
            {
                return;
            }

            if (nameTaken)
            {
                Alert(session, NameInUseMessage);
                return;
            }

            var playerClass = _content.Classes[classNum];
            var sprites = sex == (int)Sex.Male ? playerClass.MaleSprites : playerClass.FemaleSprites;
            if (spriteChoice >= sprites.Length)
            {
                return; // VB6 crashed here (subscript out of range).
            }

            CreateCharacter(session, character, name, (byte)sex, classNum, sprites[spriteChoice]);
            await _names.AddAsync(name);
        }
        finally
        {
            _namesBeingTaken.Remove(held);
        }

        _persistence.SaveAccount(session);
        _logger.LogInformation("{Login} created character {Name}", session.Login, name);

        if (_sessions.IsCurrent(session))
        {
            _worldFeature.UseCharacter(session);
        }
    }

    /// <summary>VB6 <c>AddChar</c>: a level-1 character at the start position with the class's items and spells.</summary>
    private void CreateCharacter(ClientSession session, Character c, string name, byte sex, int classNum, int sprite)
    {
        var playerClass = _content.Classes[classNum];
        c.Name = VbString.ToFixed(name, GameConstants.AccountLength);
        c.Sex = sex;
        c.Class = classNum;
        c.Sprite = sprite;
        c.SpriteOld = sprite;
        c.Level = 1;

        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            c.Stats[s] = Math.Max(playerClass.Stats[s], 1);
            c.StatExp[s] = 0;
        }

        c.Dir = (byte)Direction.Down;
        c.Map = WorldFeature.StartMap;
        c.X = WorldFeature.StartX;
        c.Y = WorldFeature.StartY;
        c.Vitals[(int)Vital.Hp] = _stats.MaxVital(session, Vital.Hp);
        c.Vitals[(int)Vital.Mp] = _stats.MaxVital(session, Vital.Mp);

        for (var n = 1; n <= playerClass.StartItemCount; n++)
        {
            var itemNum = playerClass.StartItems[n];
            if (itemNum <= 0 || itemNum >= _content.Items.Length || VbString.TrimToNull(_content.Items[itemNum].Name).Length == 0)
            {
                continue;
            }

            var item = _content.Items[itemNum];
            c.Inventory[n].ItemNum = itemNum;
            c.Inventory[n].Value = playerClass.StartValues[n];
            if (item.Random != 0)
            {
                var rand = c.RandomInventory[n];
                rand.Prefix = VbString.ToFixed(string.Empty, GameConstants.NameLength);
                rand.Suffix = VbString.ToFixed(string.Empty, GameConstants.NameLength);
                rand.Rarity = 2; // RARITY_COMMON
                rand.Damage = item.Data2;
                rand.Speed = item.Speed;
                for (var s = 1; s <= GameConstants.StatCount; s++)
                {
                    rand.Stats[s] = item.AddStat[s];
                }
            }
        }

        for (var n = 1; n <= playerClass.StartSpellCount; n++)
        {
            var spellNum = playerClass.StartSpells[n];
            if (spellNum > 0 && spellNum < _content.Spells.Length && VbString.TrimToNull(_content.Spells[spellNum].Name).Length > 0)
            {
                c.Spells[n] = spellNum;
            }
        }

        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            PlayerStats.SetNextLevel(c, (Stat)s);
        }

        c.Spec = 100;
    }
}
