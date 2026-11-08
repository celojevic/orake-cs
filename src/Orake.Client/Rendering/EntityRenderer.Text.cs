using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Rendering;

public sealed partial class EntityRenderer
{
    /// <summary>VB6 <c>ChatBubbleWidth</c>.</summary>
    private const int ChatBubbleWidth = 200;

    /// <summary>The item picture shown beside staff names (VB6 <c>Tex_Item(517)</c>).</summary>
    private const int StaffBadgeItem = 517;

    /// <summary>VB6 <c>DrawPlayerName</c>, <c>DrawPetName</c>, <c>DrawNpcName</c>.</summary>
    public void DrawNames()
    {
        for (var i = 1; i <= PlayerHighIndex; i++)
        {
            if (!IsOnMyMap(i))
            {
                continue;
            }

            if (!State.Players[i].Invisible || CanSeeInvisible)
            {
                DrawPlayerName(i);
            }

            if (State.Players[i].Pet.Alive)
            {
                DrawPetName(i);
            }
        }

        for (var i = 1; i <= State.MapNpcs.HighIndex; i++)
        {
            if (State.MapNpcs[i].Num is > 0 and <= MaxNpcs)
            {
                DrawNpcName(i);
            }
        }
    }

    /// <summary>
    /// VB6 <c>DrawPlayerName</c>: "Name [LvN]" coloured by rank (bright red for player killers) with a shadow, the guild
    /// tag above it in the guild's colour, the staff badge or the two chosen items beside it, the CTF team below, and
    /// "You've been slain!" while dead.
    /// </summary>
    private void DrawPlayerName(int index)
    {
        var player = State.Players[index];
        var colour = EntityRules.PlayerNameColor(player.Pk, player.Access, player.IsMember != 0);
        var guildText = player.GuildTag.Trim();
        var name = player.Name.Trim() + " [Lv" + player.Level + "]";

        var baseX = Cam.ToScreenX(player.X * PicX) + player.XOffset + (PicX / 2);
        var textX = baseX - EntityRules.VbLong(R.TextWidth(name) / 2.0);
        var text2X = baseX - EntityRules.VbLong(R.TextWidth(guildText) / 2.0);
        int textY, text2Y;
        if (Tex(TextureSet.Character, player.Sprite) is not { } texture)
        {
            textY = Cam.ToScreenY(player.Y * PicY) + player.YOffset - 16;
            text2Y = Cam.ToScreenY(player.Y * PicY) + player.YOffset;
        }
        else
        {
            textY = Cam.ToScreenY(player.Y * PicY) + player.YOffset - EntityRules.VbLong(texture.Height / 8.0);
            text2Y = textY - 12;
        }

        if (ShowPlayerNames)
        {
            R.RenderText(name, textX + 1, textY - 11, VbColors.Black);
            R.RenderText(name, textX, textY - 12, colour);
            if (guildText.Length > 0)
            {
                R.RenderText(guildText, text2X + 1, text2Y - 11, VbColors.Black);
                R.RenderText(guildText, text2X, text2Y - 12, player.GuildColor);
            }

            var black = VbColors.Get(VbColors.Black);
            if (player.Access >= (byte)AccessLevel.Monitor)
            {
                var badge = Tex(TextureSet.Item, StaffBadgeItem);
                R.RenderTexture(badge, textX - 29, textY - 14, 0, 0, 32, 32, 32, 32, black);
                R.RenderTexture(badge, textX - 30, textY - 15, 0, 0, 32, 32, 32, 32);
            }
            else
            {
                // VB6 drew these only below the item count (n < numitems), so the last item picture never showed.
                if (Tex(TextureSet.Item, player.ItemLeft) is { } leftItem)
                {
                    R.RenderTexture(leftItem, textX - 31, textY - 14, 0, 0, 32, 32, 32, 32, black);
                    R.RenderTexture(leftItem, textX - 32, textY - 15, 0, 0, 32, 32, 32, 32);
                }

                if (Tex(TextureSet.Item, player.ItemRight) is { } rightItem)
                {
                    var after = textX + R.TextWidth(name);
                    R.RenderTexture(rightItem, after + 3, textY - 14, 0, 0, 32, 32, 32, 32, black);
                    R.RenderTexture(rightItem, after + 4, textY - 15, 0, 0, 32, 32, 32, 32);
                }
            }
        }

        switch (player.CtfTeam)
        {
            case 1:
                R.RenderText("Red Team", text2X - 20, text2Y + 80, VbColors.Red);
                break;
            case 2:
                R.RenderText("Blue Team", text2X - 20, text2Y + 80, VbColors.Blue);
                break;
        }

        if (State.Combat.Players[index].InDeath)
        {
            R.RenderText("You've been slain!", textX, textY, VbColors.Red);
        }
    }

    /// <summary>
    /// VB6 <c>DrawNpcName</c>: the name coloured by behaviour, the level of hostile NPCs coloured against ours, and a
    /// yellow [?] over the NPC our current quest task needs or [!] over a quest giver.
    /// </summary>
    private void DrawNpcName(int index)
    {
        var npc = State.MapNpcs[index];
        var definition = State.Npcs[npc.Num];
        var myLevel = State.Me?.Level ?? 0;
        var behaviourColour = EntityRules.NpcBehaviourColor(definition.Behaviour);
        var levelColour = EntityRules.NpcLevelColor(definition.Behaviour, definition.Level, myLevel);
        var name = definition.Name.Trim();
        var level = "Level " + definition.Level;
        var baseX = Cam.ToScreenX(npc.X * PicX) + npc.XOffset + (PicX / 2);
        var textX = baseX - EntityRules.VbLong(R.TextWidth(name) / 2.0);
        var text2X = baseX - EntityRules.VbLong(R.TextWidth(level) / 2.0);
        var sheet = Tex(TextureSet.Character, definition.Sprite);
        var screenY = Cam.ToScreenY(npc.Y * PicY) + npc.YOffset;
        int textY, text2Y;
        if (sheet is null)
        {
            textY = screenY - 12;
            text2Y = screenY;
        }
        else
        {
            text2Y = screenY - EntityRules.VbLong(sheet.Height / 8.0);
            textY = text2Y + 12;
        }

        R.RenderText(name, textX + 1, textY - 11, VbColors.Black);
        R.RenderText(name, textX, textY - 12, behaviourColour);
        if (EntityRules.IsHostileBehaviour(definition.Behaviour))
        {
            R.RenderText(level, text2X + 1, text2Y - 11, VbColors.Black);
            R.RenderText(level, text2X, text2Y - 12, levelColour);
        }

        if (QuestMarker(npc.Num, definition) is not { } marker)
        {
            return;
        }

        var markX = baseX - EntityRules.VbLong(R.TextWidth(marker) / 2.0);
        var markY = sheet is null ? screenY - 16 : screenY - EntityRules.VbLong(sheet.Height / 8.0);

        // VB6: "Not Behaviour = FRIENDLY Or Behaviour = SHOPKEEPER", so only friendly NPCs get the lower spot.
        var raise = definition.Behaviour != EntityRules.BehaviourFriendly ? 12 : 0;
        R.RenderText(marker, markX + 1, markY - 11 - raise, VbColors.Black);
        R.RenderText(marker, markX, markY - 12 - raise, VbColors.Yellow);
    }

    /// <summary>
    /// The quest mark over an NPC (VB6 <c>DrawNpcName</c>'s quest loop): [?] for a current task, [!] for a giver.
    /// VB6 skipped quests whose name was "", which a fixed-length name never is, so every quest slot is checked.
    /// </summary>
    private string? QuestMarker(int npcNum, NpcDefinition definition)
    {
        var quests = State.Quests;
        for (var i = 1; i <= MaxQuests; i++)
        {
            var quest = quests.Definitions[i];
            var progress = quests.Progress[i];
            if (progress.Status == QuestState.Started && progress.ActualTask is > 0 and <= MaxQuestTasks
                && quest.Tasks[progress.ActualTask].Npc == npcNum)
            {
                return "[?]";
            }

            if ((progress.Status == QuestState.NotStarted || progress.Status == QuestState.CompletedButRepeatable) && definition.Quest == 1)
            {
                return "[!]";
            }
        }

        return null;
    }

    /// <summary>VB6 <c>DrawPetName</c>: "Owner's Pet", coloured by the pet's level for fighting pets.</summary>
    private void DrawPetName(int index)
    {
        var player = State.Players[index];
        var pet = player.Pet;
        var text = player.Name.Trim() + "'s " + pet.Name.Trim();
        var colour = EntityRules.PetNameColor(pet.AttackBehaviour, pet.Level, State.Me?.Level ?? 0);
        var x = (pet.X * PicX) + pet.XOffset + (PicX / 2) - (R.TextWidth(text) / 2);
        var y = (pet.Y * PicY) + pet.YOffset - 32 + 12;
        if (Tex(TextureSet.Character, pet.Sprite) is { } sheet)
        {
            y = (pet.Y * PicY) + pet.YOffset - EntityRules.VbLong(sheet.Height / 8.0) + 12;
        }

        R.RenderText(text, Cam.ToScreenX(x + 1), Cam.ToScreenY(y - 11), VbColors.Black);
        R.RenderText(text, Cam.ToScreenX(x), Cam.ToScreenY(y - 12), colour);
    }

    /// <summary>VB6 <c>DrawChatBubble</c> for every active bubble; bubbles close after 5 seconds.</summary>
    public void DrawChatBubbles()
    {
        var bubbles = State.Chat.Bubbles;
        for (var i = 1; i <= ChatState.MaxChatBubbles; i++)
        {
            if (bubbles[i].Active)
            {
                DrawChatBubble(bubbles[i]);
            }
        }
    }

    /// <summary>
    /// VB6 <c>DrawChatBubble</c>: the message wrapped to 200 px in a box from GUI 25 with a point, over the speaker.
    /// VB6 drew a bubble whose player had left our map at the screen's corner; it isn't drawn here.
    /// </summary>
    private void DrawChatBubble(ChatBubble bubble)
    {
        int x, y;
        if (bubble.TargetType == TargetType.Player && IsOnMyMap(bubble.Target))
        {
            var player = State.Players[bubble.Target];
            x = Cam.ToScreenX((player.X * 32) + player.XOffset) + 16;
            y = Cam.ToScreenY((player.Y * 32) + player.YOffset) - 72;
        }
        else if (bubble.TargetType == TargetType.Npc && State.MapNpcs.At(bubble.Target) is { } npc)
        {
            x = Cam.ToScreenX((npc.X * 32) + npc.XOffset) + 16;
            y = Cam.ToScreenY((npc.Y * 32) + npc.YOffset) - 50;
        }
        else
        {
            CloseIfExpired(bubble);
            return;
        }

        var font = R.Fonts.Default;
        var lines = EntityRules.WordWrap(bubble.Message, ChatBubbleWidth, c => font.Width(c.ToString()));
        var maxWidth = lines.Count == 0 ? 0 : lines.Max(R.TextWidth);
        var x2 = x - (maxWidth / 2);
        var y2 = y - (lines.Count * 12);
        var height = lines.Count * 12;
        var gui = R.Textures.Get(TextureSet.Gui, 25);

        R.RenderTexture(gui, x2 - 9, y2 - 5, 0, 0, 9, 5, 9, 5);
        R.RenderTexture(gui, x2 + maxWidth, y2 - 5, 119, 0, 9, 5, 9, 5);
        R.RenderTexture(gui, x2, y2 - 5, 10, 0, maxWidth, 5, 5, 5);
        R.RenderTexture(gui, x2 - 9, y, 0, 19, 9, 6, 9, 6);
        R.RenderTexture(gui, x2 + maxWidth, y, 119, 19, 9, 6, 9, 6);
        R.RenderTexture(gui, x2, y, 10, 19, (maxWidth / 2) - 5, 6, 9, 6);
        R.RenderTexture(gui, x2 + (maxWidth / 2) + 6, y, 10, 19, (maxWidth / 2) - 5, 6, 9, 6);
        R.RenderTexture(gui, x2 - 9, y2, 0, 6, 9, height, 9, 1);
        R.RenderTexture(gui, x2 + maxWidth, y2, 119, 6, 9, height, 9, 1);
        R.RenderTexture(gui, x2, y2, 9, 5, maxWidth, height, 1, 1);
        R.RenderTexture(gui, x - 5, y, 58, 19, 11, 11, 11, 11);

        // Measured with the default font but drawn in Georgia, as VB6 did.
        foreach (var line in lines)
        {
            R.RenderText(R.Fonts.Georgia, line, x - EntityRules.VbLong(R.TextWidth(line) / 2.0), y2, VbColors.White);
            y2 += 12;
        }

        CloseIfExpired(bubble);
    }

    private static void CloseIfExpired(ChatBubble bubble)
    {
        if (bubble.Created + 5000 < Now)
        {
            bubble.Active = false;
        }
    }

    /// <summary>VB6 <c>DrawActionMsg</c> for every message, in the numbers font.</summary>
    public void DrawActionMessages()
    {
        var now = Now;
        for (var i = 1; i <= ActionMessages.Size; i++)
        {
            if (ActionMessages.Step(i, now, R.ScreenWidth, R.TextWidth) is not { } frame)
            {
                continue;
            }

            var msg = ActionMessages.Slots[frame.Slot];
            if (frame.WithBanner)
            {
                R.RenderTextureRectangle(-2, 107, R.ScreenWidth + 4, 28);
            }

            var x = frame.OnMap ? Cam.ToScreenX(frame.X) : frame.X;
            var y = frame.OnMap ? Cam.ToScreenY(frame.Y) : frame.Y;
            R.RenderText(R.Fonts.Numbers, msg.Message, x, y, msg.Color, 255 - frame.Alpha);
        }
    }

    /// <summary>VB6 <c>DrawBossMsg</c>: the banner across the screen for 15 seconds.</summary>
    public void DrawBossMessage()
    {
        var boss = State.Chat.Boss;
        if (boss.Created == 0)
        {
            return;
        }

        if (Now < boss.Created + 15000)
        {
            var message = boss.Message.Trim();
            var x = (R.ScreenWidth / 2) - EntityRules.VbLong(R.TextWidth(message) / 2.0);
            R.RenderTextureRectangle(-2, 107, R.ScreenWidth + 4, 28);
            R.RenderText(message, x, 114, (int)boss.Color);
        }
        else
        {
            boss.Message = string.Empty;
            boss.Created = 0;
            boss.Color = 0;
        }
    }
}
