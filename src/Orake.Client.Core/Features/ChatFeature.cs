using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;

namespace Orake.Client.Core.Features;

/// <summary>
/// Chat and on-screen messages: the chat box (VB6 <c>AddText</c>), map/global/guild/staff chat, whispers, chat
/// bubbles, battle messages, action messages and the boss banner.
/// </summary>
public sealed class ChatFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>A line was added to the chat box (VB6 <c>AddText</c>).</summary>
    public event Action<ChatLine>? ChatLineAdded;

    /// <summary>A message in the battle message area (VB6 <c>CreateBattleMsg</c>).</summary>
    public event Action<string, ChatColor>? BattleMessage;

    /// <summary>Floating text on the map at tile (x, y) (VB6 <c>CreateActionMsg</c>); the renderer animates it.</summary>
    public event Action<ActionMessage>? ActionMessageShown;

    /// <summary>A chat bubble was set over a player or NPC (VB6 <c>AddChatBubble</c>).</summary>
    public event Action<ChatBubble>? ChatBubbleAdded;

    /// <summary>The boss banner changed (VB6 <c>BossMsg</c>).</summary>
    public event Action<BossMessage>? BossMessageChanged;

    /// <summary>Hide global chat (VB6 <c>Options.MuteGlobal</c>).</summary>
    public bool MuteGlobal { get; set; }

    /// <summary>The clock used for chat timestamps (VB6 <c>Now</c>); replaceable for tests.</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    public override void Register()
    {
        Handle(ServerPacket.GlobalMsg, ReadAndAddText);
        Handle(ServerPacket.AdminMsg, ReadAndAddText);
        Handle(ServerPacket.MapMsg, ReadAndAddText);
        Handle(ServerPacket.PlayerMsg, HandlePlayerMsg);
        Handle(ServerPacket.SayMsg, HandleSayMsg);
        Handle(ServerPacket.BattleMsg, HandleBattleMsg);
        Handle(ServerPacket.ActionMsg, HandleActionMsg);
        Handle(ServerPacket.BossMsg, HandleBossMsg);
        Handle(ServerPacket.ChatBubble, HandleChatBubble);
        Handle(ServerPacket.ClearChatBubble, HandleClearChatBubble);
    }

    // ---- Senders (VB6 modClientTCP) ----

    /// <summary>Map chat (VB6 <c>SayMsg</c>).</summary>
    public void SendSayMsg(string text) => SendText(ClientPacket.SayMsg, text);

    /// <summary>Global chat (VB6 <c>BroadcastMsg</c>).</summary>
    public void SendBroadcastMsg(string text) => SendText(ClientPacket.BroadcastMsg, text);

    /// <summary>VB6 <c>EmoteMsg</c> (the server ignores it, as VB6 did).</summary>
    public void SendEmoteMsg(string text) => SendText(ClientPacket.EmoteMsg, text);

    /// <summary>Staff chat (VB6 <c>AdminMsg</c>).</summary>
    public void SendAdminMsg(string text) => SendText(ClientPacket.AdminMsg, text);

    /// <summary>A whisper (VB6 <c>PlayerMsg</c>): the target name goes first.</summary>
    public void SendPlayerMsg(string text, string to)
    {
        var p = Packet(ClientPacket.PlayerMsg, text.Length + to.Length + 8);
        p.WriteString(to);
        p.WriteString(text);
        Send(p);
    }

    /// <summary>Replies to whoever whispered last (the VB6 /r command). Does nothing when nobody has.</summary>
    public void SendReply(string text)
    {
        if (State.Chat.LastWhisper.Length > 0)
        {
            SendPlayerMsg(text, State.Chat.LastWhisper);
        }
    }

    /// <summary>Guild chat (VB6 <c>modGuild.GuildMsg</c>).</summary>
    public void SendGuildMsg(string text) => SendText(ClientPacket.SayGuild, text);

    private void SendText(ClientPacket id, string text)
    {
        var p = Packet(id, text.Length + 8);
        p.WriteString(text);
        Send(p);
    }

    // ---- Shared with other features ----

    /// <summary>Adds a line to the chat box (VB6 <c>AddText</c>).</summary>
    public void AddText(string text, ChatColor color)
    {
        var line = new ChatLine(text, color);
        var lines = State.Chat.Lines;
        lines.Add(line);
        if (lines.Count > ChatState.MaxLines)
        {
            lines.RemoveRange(0, lines.Count - ChatState.MaxLines);
        }

        ChatLineAdded?.Invoke(line);
    }

    /// <summary>Shows a battle message (VB6 <c>CreateBattleMsg</c>).</summary>
    public void AddBattleMessage(string text, ChatColor color) => BattleMessage?.Invoke(text, color);

    private string Timestamp => "[" + Clock().ToString("HH:mm") + "] ";

    // ---- Handlers (VB6 modHandleData) ----

    /// <summary>GlobalMsg, AdminMsg and MapMsg: a message and a colour sent as a Long.</summary>
    private void ReadAndAddText(PacketReader r)
    {
        var message = r.ReadString();
        var color = (ChatColor)(byte)r.ReadInt32();
        AddText(message, color);
    }

    private void HandlePlayerMsg(PacketReader r)
    {
        var message = r.ReadString();
        var color = (ChatColor)(byte)r.ReadInt32();
        AddText(Timestamp + message, color);

        // Remember who whispered us for /r.
        if (message.StartsWith("From ", StringComparison.Ordinal))
        {
            var rest = message[5..];
            var colon = rest.IndexOf(':');
            State.Chat.LastWhisper = colon >= 0 ? rest[..colon] : rest;
        }
    }

    private void HandleSayMsg(PacketReader r)
    {
        var name = r.ReadString();
        var access = r.ReadByte();
        var isMember = r.ReadByte();
        var message = r.ReadString();
        var channel = r.ReadByte();

        if (State.Social.IsBlocked(name))
        {
            return;
        }

        string header;
        switch (channel)
        {
            case 1:
                header = "[Map] ";
                break;
            case 2:
                if (MuteGlobal)
                {
                    return;
                }

                header = "[Global] ";
                break;
            case 3:
                header = r.ReadString(); // the guild tag, e.g. "[KNT] "
                break;
            case 4:
                header = "[AdminMsg] ";
                break;
            default:
                header = string.Empty;
                break;
        }

        ChatColor color;
        if (channel == 4)
        {
            color = ChatColor.BrightGreen;
        }
        else if (isMember == 1 && access < (byte)AccessLevel.Mapper)
        {
            color = ChatColor.Cyan;
        }
        else
        {
            color = (AccessLevel)access switch
            {
                AccessLevel.Mapper => ChatColor.Orange,
                AccessLevel.Developer => ChatColor.Pink,
                AccessLevel.Creator => ChatColor.Yellow,
                _ => ChatColor.White,
            };
        }

        // Guild chat is always orange.
        if (channel == 3)
        {
            color = ChatColor.Orange;
        }

        AddText(Timestamp + header + name + ": " + message, color);
    }

    private void HandleBattleMsg(PacketReader r)
    {
        var text = r.ReadString();
        var color = (ChatColor)(byte)r.ReadInt32();
        AddBattleMessage(text, color);
    }

    private void HandleActionMsg(PacketReader r)
    {
        var message = r.ReadString();
        var color = (ChatColor)(byte)r.ReadInt32();
        var type = (ActionMessageType)r.ReadInt32();
        var x = r.ReadInt32();
        var y = r.ReadInt32();
        ActionMessageShown?.Invoke(new ActionMessage(message, color, type, x, y));
    }

    private void HandleBossMsg(PacketReader r)
    {
        var boss = State.Chat.Boss;
        boss.Message = r.ReadString();
        boss.Color = (ChatColor)(byte)r.ReadInt32();
        boss.Created = Environment.TickCount64;
        BossMessageChanged?.Invoke(boss);
    }

    /// <summary>VB6 <c>AddChatBubble</c>: reuses the target's bubble when it already has one.</summary>
    private void HandleChatBubble(PacketReader r)
    {
        var target = r.ReadInt32();
        var targetType = (TargetType)r.ReadInt32();
        var message = r.ReadString();
        var color = (ChatColor)(byte)r.ReadInt32();

        var chat = State.Chat;
        chat.BubbleIndex++;
        if (chat.BubbleIndex < 1 || chat.BubbleIndex > ChatState.MaxChatBubbles)
        {
            chat.BubbleIndex = 1;
        }

        var index = chat.BubbleIndex;
        for (var i = 1; i <= ChatState.MaxChatBubbles; i++)
        {
            if (chat.Bubbles[i].TargetType == targetType && chat.Bubbles[i].Target == target)
            {
                if (chat.BubbleIndex > 1)
                {
                    chat.BubbleIndex--;
                }

                index = i;
                break;
            }
        }

        var bubble = chat.Bubbles[index];
        bubble.Target = target;
        bubble.TargetType = targetType;
        bubble.Message = message;
        bubble.Color = color;
        bubble.Created = Environment.TickCount64;
        bubble.Active = true;
        ChatBubbleAdded?.Invoke(bubble);
    }

    /// <summary>
    /// VB6 <c>ClearChatBubble</c>: a map NPC died. VB6 cleared the first bubble whose target number matched, which
    /// could be a player's bubble; only NPC bubbles are cleared now.
    /// </summary>
    private void HandleClearChatBubble(PacketReader r)
    {
        var npc = r.ReadByte();
        if (npc is < 1 or > GameConstants.MaxMapNpcs)
        {
            return;
        }

        var chat = State.Chat;
        chat.BubbleIndex--;
        for (var i = 1; i <= ChatState.MaxChatBubbles; i++)
        {
            var bubble = chat.Bubbles[i];
            if (bubble.Target == npc && bubble.TargetType == TargetType.Npc)
            {
                chat.Bubbles[i] = new ChatBubble();
                break;
            }
        }
    }
}

/// <summary>A floating map message (VB6 <c>ActionMsg</c>).</summary>
public readonly record struct ActionMessage(string Message, ChatColor Color, ActionMessageType Type, int X, int Y);
