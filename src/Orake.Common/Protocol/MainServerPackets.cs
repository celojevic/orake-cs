namespace Orake.Common.Protocol;

/// <summary>Packets the main server sends to game servers (VB6 <c>ServerPackets</c> in the main server).</summary>
public enum MainToGamePacket
{
    PlayerOnline = 1,
    PlayerOnlineToServer,
    PlayerDataToServer,
    PlayerBankToServer,
    CheckOnline,
    RemovePlayerSlot,
    GuildData,
    SecurityFile,
    PlayerMsg,
    RedeemItem,
    AddName,
    Ping,
}

/// <summary>Packets game servers send to the main server (VB6 <c>ClientPackets</c> in the main server).</summary>
public enum GameToMainPacket
{
    PlayerOnline = 1,
    RemovePlayerOnline,
    CheckOnline,
    PlayerDataToServer,
    PlayerBankToServer,
    PlayerStatus,
    GuildData,
    SecurityFile,
    RedeemCode,
    AddName,
    Ping,
}
