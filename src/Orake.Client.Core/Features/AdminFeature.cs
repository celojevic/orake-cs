using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>Staff commands and windows (VB6 admin senders in <c>modClientTCP</c>, <c>frmAdminPanel</c>, <c>frmMapReport</c>).</summary>
public sealed class AdminFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>The admin panel's player list arrived; show the panel (VB6 <c>frmAdminPanel</c>).</summary>
    public event Action? AdminPanelOpened;

    /// <summary>The map report arrived; show it (VB6 <c>frmMapReport</c>).</summary>
    public event Action? MapReportOpened;

    public override void Register()
    {
        Handle(ServerPacket.AdminPanel, HandleAdminPanel);
        Handle(ServerPacket.MapReport, HandleMapReport);
    }

    // ---- Senders (VB6 modClientTCP) ----

    /// <summary>Warp to a player (VB6 <c>WarpMeTo</c>).</summary>
    public void SendWarpMeTo(string name) => SendName(ClientPacket.WarpMeTo, name);

    /// <summary>Warp a player to us (VB6 <c>WarpToMe</c>).</summary>
    public void SendWarpToMe(string name) => SendName(ClientPacket.WarpToMe, name);

    /// <summary>Warp to a map, keeping our position (VB6 <c>WarpTo</c>).</summary>
    public void SendWarpTo(int map) => SendInt(ClientPacket.WarpTo, map);

    /// <summary>Warp to a tile on this map (VB6 <c>AdminWarp</c>, right click on the map).</summary>
    public void SendAdminWarp(int x, int y)
    {
        var p = Packet(ClientPacket.AdminWarp, 12);
        p.WriteInt32(x);
        p.WriteInt32(y);
        Send(p);
    }

    /// <summary>VB6 <c>SendSetAccess</c>: the level travels as a Long.</summary>
    public void SendSetAccess(string name, AccessLevel access) => SendNameAndInt(ClientPacket.SetAccess, name, (int)access);

    /// <summary>VB6 <c>SendSetSprite</c>.</summary>
    public void SendSetSprite(string name, int sprite) => SendNameAndInt(ClientPacket.SetSprite, name, sprite);

    /// <summary>VB6 <c>SendKick</c>.</summary>
    public void SendKick(string name, string reason = "") => SendNameAndReason(ClientPacket.KickPlayer, name, reason);

    /// <summary>VB6 <c>SendWarn</c>.</summary>
    public void SendWarn(string name, string reason = "") => SendNameAndReason(ClientPacket.WarnPlayer, name, reason);

    /// <summary>VB6 <c>SendAccountLock</c> (name and reason trimmed).</summary>
    public void SendAccountLock(string name, string reason = "") =>
        SendNameAndReason(ClientPacket.AccountLockPlayer, VbString.Trim(name), VbString.Trim(reason));

    /// <summary>VB6 <c>SendBan</c> (name and reason trimmed); <paramref name="toggle"/> is the server's ban kind flag.</summary>
    public void SendBan(string name, string reason = "", byte toggle = 0) =>
        SendNameReasonAndToggle(ClientPacket.BanPlayer, VbString.Trim(name), VbString.Trim(reason), toggle);

    /// <summary>VB6 <c>SendMutePlayer</c>: toggle 1 mutes, 0 unmutes.</summary>
    public void SendMutePlayer(string name, string reason = "", byte toggle = 1) =>
        SendNameReasonAndToggle(ClientPacket.MutePlayer, name, reason, toggle);

    /// <summary>VB6 <c>SendFreezePlayer</c>: toggle 1 freezes, 0 unfreezes.</summary>
    public void SendFreezePlayer(string name, string reason = "", byte toggle = 1) =>
        SendNameReasonAndToggle(ClientPacket.FreezePlayer, name, reason, toggle);

    /// <summary>VB6 <c>SendJailPlayer</c>: toggle 1 jails, 0 releases.</summary>
    public void SendJailPlayer(string name, string reason = "", byte toggle = 1) =>
        SendNameReasonAndToggle(ClientPacket.JailPlayer, name, reason, toggle);

    /// <summary>VB6 <c>SendBanList</c>.</summary>
    public void SendBanList() => SendFlag(ClientPacket.BanList);

    /// <summary>VB6 <c>SendBanDestroy</c>.</summary>
    public void SendBanDestroy() => SendFlag(ClientPacket.BanDestroy);

    /// <summary>VB6 <c>SendMapRespawn</c>.</summary>
    public void SendMapRespawn() => SendFlag(ClientPacket.MapRespawn);

    /// <summary>VB6 <c>SendMOTDChange</c> (the server ignores it, as VB6 did).</summary>
    public void SendMotdChange(string motd) => SendName(ClientPacket.SetMotd, motd);

    /// <summary>VB6 <c>SendSpawnItem</c>: puts an item at our feet.</summary>
    public void SendSpawnItem(int itemNum, int amount)
    {
        var p = Packet(ClientPacket.SpawnItem, 12);
        p.WriteInt32(itemNum);
        p.WriteInt32(amount);
        Send(p);
    }

    /// <summary>VB6 <c>SendRequestLevelUp</c> (staff only on the server).</summary>
    public void SendRequestLevelUp() => SendFlag(ClientPacket.RequestLevelUp);

    /// <summary>VB6 <c>SendMark</c>: adds account marks.</summary>
    public void SendMark(string name, int amount, string reason = "")
    {
        var p = Packet(ClientPacket.Mark, name.Length + reason.Length + 12);
        p.WriteString(name);
        p.WriteInt32(amount);
        p.WriteString(reason);
        Send(p);
    }

    /// <summary>VB6 <c>SendRemMark</c>.</summary>
    public void SendRemoveMark(string name, int amount) => SendNameAndInt(ClientPacket.RMark, name, amount);

    /// <summary>Sends a player a captcha (VB6 <c>SendCapMark</c>).</summary>
    public void SendCaptcha(string name) => SendName(ClientPacket.Capt, name);

    /// <summary>Toggles our invisibility (VB6 <c>Sendinvisible</c>).</summary>
    public void SendInvisible() => SendFlag(ClientPacket.Invisible);

    /// <summary>VB6 <c>RequestAdminPanel</c>.</summary>
    public void SendRequestAdminPanel() => Send(Packet(ClientPacket.RequestAdminPanel, 4));

    /// <summary>VB6 <c>SendMapReport</c>.</summary>
    public void SendMapReport() => Send(Packet(ClientPacket.MapReport, 4));

    private void SendFlag(ClientPacket id)
    {
        var p = Packet(id, 8);
        p.WriteByte(1);
        Send(p);
    }

    private void SendInt(ClientPacket id, int value)
    {
        var p = Packet(id, 8);
        p.WriteInt32(value);
        Send(p);
    }

    private void SendName(ClientPacket id, string name)
    {
        var p = Packet(id, name.Length + 8);
        p.WriteString(name);
        Send(p);
    }

    private void SendNameAndInt(ClientPacket id, string name, int value)
    {
        var p = Packet(id, name.Length + 12);
        p.WriteString(name);
        p.WriteInt32(value);
        Send(p);
    }

    private void SendNameAndReason(ClientPacket id, string name, string reason)
    {
        var p = Packet(id, name.Length + reason.Length + 12);
        p.WriteString(name);
        p.WriteString(reason);
        Send(p);
    }

    private void SendNameReasonAndToggle(ClientPacket id, string name, string reason, byte toggle)
    {
        var p = Packet(id, name.Length + reason.Length + 13);
        p.WriteString(name);
        p.WriteString(reason);
        p.WriteByte(toggle);
        Send(p);
    }

    // ---- Handlers (VB6 modHandleData) ----

    /// <summary>The players online; only staff see the panel.</summary>
    private void HandleAdminPanel(PacketReader r)
    {
        if (State.Me is not { } me || me.Access < (byte)AccessLevel.Monitor)
        {
            return;
        }

        var count = r.ReadInt32();
        if (count is < 1 or > MaxPlayers)
        {
            return;
        }

        var players = State.Admin.PanelPlayers;
        players.Clear();
        for (var i = 1; i <= count; i++)
        {
            players.Add(VbString.Trim(r.ReadString()));
        }

        AdminPanelOpened?.Invoke();
    }

    private void HandleMapReport(PacketReader r)
    {
        var report = State.Admin.MapReport;
        for (var map = 1; map <= MaxMaps; map++)
        {
            report[map] = r.ReadString();
        }

        MapReportOpened?.Invoke();
    }
}
