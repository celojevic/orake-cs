using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>Accounts, the character screen and entering the game.</summary>
public sealed class LoginFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>The version reported at login (VB6 <c>App.Major/Minor/Revision</c>); the server rejects other versions.</summary>
    public (int Major, int Minor, int Revision) ClientVersion { get; set; } = (2, 1, 0);

    /// <summary>The selected character slot (VB6 <c>SelectedChar</c>), 1-based.</summary>
    public int SelectedCharacter { get; set; } = 1;

    public override void Register()
    {
        Handle(ServerPacket.AlertMsg, HandleAlertMsg);
        Handle(ServerPacket.LoginOk, HandleLoginOk);
        Handle(ServerPacket.NewCharClasses, r =>
        {
            ReadClasses(r);
            Events.RaiseNewCharacterScreen();
        });
        Handle(ServerPacket.ClassesData, ReadClasses);
        Handle(ServerPacket.CharData, HandleCharData);
        Handle(ServerPacket.MenuWornEquipment, HandleMenuWornEquipment);
        Handle(ServerPacket.InGame, HandleInGame);
        Handle(ServerPacket.HighIndex, r => State.PlayerHighIndex = r.ReadInt32());
        Handle(ServerPacket.PlayersOnline, _ => { }); // VB6 handler is empty
        Handle(ServerPacket.UpdatePlayerRevision, HandleUpdatePlayerRevision);
    }

    // ---- Senders (VB6 modClientTCP) ----

    public void SendNewAccount(string name, string password, string email, string macAddress = "", string hardDiskId = "",
        ClientFeatures features = ClientFeatures.CompactLogin)
    {
        var p = Packet(ClientPacket.NewAccount);
        p.WriteString(name);
        p.WriteString(password);
        p.WriteString(email);
        p.WriteString(macAddress);
        p.WriteString(hardDiskId);
        if (features != ClientFeatures.None)
        {
            p.WriteInt32((int)features); // not VB6, as in SendLogin
        }

        Send(p);
    }

    public void SendDelAccount(string name, string password)
    {
        var p = Packet(ClientPacket.DelAccount);
        p.WriteString(name);
        p.WriteString(password);
        Send(p);
    }

    /// <param name="features">What to ask for beyond the VB6 protocol; <see cref="ClientFeatures.None"/> logs in as the
    /// VB6 client did.</param>
    public void SendLogin(string name, string password, string macAddress = "", string hardDiskId = "",
        ClientFeatures features = ClientFeatures.CompactLogin)
    {
        var p = Packet(ClientPacket.Login);
        p.WriteString(name);
        p.WriteString(password);
        p.WriteString(macAddress);
        p.WriteString(hardDiskId);
        p.WriteInt32(ClientVersion.Major);
        p.WriteInt32(ClientVersion.Minor);
        p.WriteInt32(ClientVersion.Revision);
        if (features != ClientFeatures.None)
        {
            p.WriteInt32((int)features); // not VB6; the server reads it only when it's there
        }

        Send(p);
    }

    /// <summary>Creates a character in the slot chosen with <see cref="SendRequestNewChar"/>.</summary>
    public void SendAddChar(string name, Sex sex, int classNumber, int sprite)
    {
        var p = Packet(ClientPacket.AddChar);
        p.WriteString(name);
        p.WriteInt32((int)sex);
        p.WriteInt32(classNumber);
        p.WriteInt32(sprite);
        WriteDataRevisions(p);
        Send(p);
    }

    /// <summary>VB6 <c>SendUseChar</c> (an older path; the character screen uses <see cref="SendRequestUseChar"/>).</summary>
    public void SendUseChar(int characterSlot)
    {
        var p = Packet(ClientPacket.UseChar, 8);
        p.WriteInt32(characterSlot);
        Send(p);
    }

    public void SendRequestNewChar(int? slot = null)
    {
        SelectedCharacter = slot ?? SelectedCharacter;
        var p = Packet(ClientPacket.RequestNewChar, 8);
        p.WriteInt32(SelectedCharacter);
        Send(p);
    }

    public void SendRequestUseChar(int? slot = null)
    {
        SelectedCharacter = slot ?? SelectedCharacter;
        var p = Packet(ClientPacket.RequestUseChar);
        p.WriteInt32(SelectedCharacter);
        WriteDataRevisions(p);
        Send(p);
    }

    public void SendRequestDelChar(int? slot = null)
    {
        SelectedCharacter = slot ?? SelectedCharacter;
        var p = Packet(ClientPacket.RequestDelChar, 8);
        p.WriteInt32(SelectedCharacter);
        Send(p);
    }

    /// <summary>Tells the server whether this is the DevSuite (1) or the game client (0); sent on entering the game.</summary>
    public void SendDevSuite(bool isDevSuite = false)
    {
        var p = Packet(ClientPacket.DevSuite, 8);
        p.WriteByte(isDevSuite ? (byte)1 : (byte)0);
        Send(p);
    }

    // ---- Handlers (VB6 modHandleData) ----

    private void HandleAlertMsg(PacketReader r)
    {
        var message = r.ReadString();
        State.InGame = false;
        Events.RaiseAlert(message);

        // VB6 closed the socket after these messages.
        if (message is "You got logged in from another computer." or "You have been kicked by the server owner!"
            or "You have been banned from Orake Classic and can no longer play." or "You have been banned by the server!")
        {
            Client.Disconnect();
        }
    }

    private void HandleLoginOk(PacketReader r)
    {
        State.MyIndex = r.ReadInt32();
        State.PlayerHighIndex = r.ReadInt32();
        Events.RaiseLoggedIn();
    }

    private void ReadClasses(PacketReader r)
    {
        for (var i = 1; i <= MaxClasses; i++)
        {
            var c = State.Classes[i];
            c.Name = r.ReadString();
            c.MaxHp = r.ReadInt32();
            c.MaxMp = r.ReadInt32();
            c.MaleSprites = ReadSpriteList(r);
            c.FemaleSprites = ReadSpriteList(r);
            for (var s = 1; s <= StatCount; s++)
            {
                c.Stats[s] = r.ReadInt32();
            }
        }

        // The list is 0..upper bound inclusive.
        static int[] ReadSpriteList(PacketReader r)
        {
            var upper = r.ReadInt32();
            if (upper < 0 || upper > r.Remaining / 4)
            {
                return [0];
            }

            var sprites = new int[upper + 1];
            for (var x = 0; x <= upper; x++)
            {
                sprites[x] = r.ReadInt32();
            }

            return sprites;
        }
    }

    private void HandleCharData(PacketReader r)
    {
        for (var i = 1; i <= MaxPlayerCharacters; i++)
        {
            var c = State.Characters[i];
            c.Name = r.ReadString();
            c.Level = r.ReadInt32();
            c.Class = r.ReadInt32();
            c.Sex = (Sex)r.ReadInt32();
            c.Sprite = r.ReadInt32();
        }

        SelectedCharacter = 1;
        Events.RaiseCharacterScreen();
    }

    private void HandleMenuWornEquipment(PacketReader r)
    {
        for (var n = 1; n <= MaxPlayerCharacters; n++)
        {
            for (var slot = 1; slot <= EquipmentCount; slot++)
            {
                State.MenuEquipment[n, slot] = r.ReadInt32();
            }
        }
    }

    private void HandleInGame(PacketReader r)
    {
        State.IsPvp = r.ReadByte() != 0;
        State.WorldBlessTimer1 = r.ReadInt32();
        State.WorldBlessTimer2 = r.ReadInt32();
        State.InGame = true;

        SendDevSuite();
        // VB6 reset Player(Index) where Index was always 1 (the CallWindowProc argument), not MyIndex; the intent was
        // our own logout timer.
        if (State.Me is { } me)
        {
            me.TenSecondLogoutTimer = 0;
        }

        Events.RaiseEnteredGame();
    }

    private void HandleUpdatePlayerRevision(PacketReader r)
    {
        for (var i = 1; i <= Core.State.ClientState.MaxDataRevision; i++)
        {
            State.DataRevisions[i] = r.ReadInt16();
        }

        Client.Cache.SaveDataRevisions(State.DataRevisions);
    }

    private void WriteDataRevisions(PacketWriter p)
    {
        for (var i = 1; i <= Core.State.ClientState.MaxDataRevision; i++)
        {
            p.WriteInt16(State.DataRevisions[i]);
        }
    }
}
