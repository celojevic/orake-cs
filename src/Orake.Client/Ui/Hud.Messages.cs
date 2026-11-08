using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui;

/// <summary>Battle messages (VB6 modText <c>CreateBattleMsg</c>/<c>DrawBattleMsg</c>) and the buff bar (VB6 <c>DrawBuffs</c>, <c>DrawBuffsDesc</c>, <c>CancelBuffsFromBuffBar</c>).</summary>
public sealed partial class Hud
{
    /// <summary>VB6 <c>MAX_BATTLEMSG</c>. VB6 wrapped the index at this value, so slots 1-5 are used.</summary>
    public const int MaxBattleMessages = 6;

    /// <summary>How long a battle message stays (VB6 <c>DrawBattleMsg</c>'s 7000 ms).</summary>
    public const int BattleMessageMs = 7000;

    /// <summary>The buff bar's position (VB6 <c>DrawBuffs</c>: from x 150, y 105, 28 pixels apart).</summary>
    public const int BuffBarX = 150, BuffBarY = 105;

    private readonly BattleMessage[] _battle = Enumerable.Range(0, MaxBattleMessages + 1).Select(_ => new BattleMessage()).ToArray();
    private readonly int[] _buffBarPosition = new int[MaxBuffs + 1];
    private int _battleIndex;
    private int _battleHighIndex;

    /// <summary>VB6 <c>CreateBattleMsg</c>: a line under the bars for seven seconds; each new one goes 15 pixels lower, cycling.</summary>
    public void CreateBattleMsg(string message, ChatColor color)
    {
        _battleIndex++;
        if (_battleIndex >= MaxBattleMessages)
        {
            _battleIndex = 1;
        }

        var msg = _battle[_battleIndex];
        msg.Text = message;
        msg.Color = color;
        msg.Created = Math.Max(1, Context.Tick);
        msg.Y = (_battleIndex - 1) * 15;
        UpdateBattleHighIndex();
    }

    /// <summary>VB6 <c>DrawBattleMsg</c> for every message (and <c>ClearBattleMsg</c> when one expires).</summary>
    private void DrawBattleMessages()
    {
        var r = Context.Renderer;
        for (var i = 1; i <= _battleHighIndex && i <= MaxBattleMessages; i++)
        {
            var msg = _battle[i];
            if (msg.Created == 0)
            {
                continue;
            }

            if (Context.Tick < msg.Created + BattleMessageMs)
            {
                r.RenderText(msg.Text, 10, msg.Y + 150, (int)msg.Color);
            }
            else
            {
                _battle[i] = new BattleMessage();
                UpdateBattleHighIndex();
            }
        }
    }

    private void UpdateBattleHighIndex()
    {
        for (var i = MaxBattleMessages; i >= 1; i--)
        {
            if (_battle[i].Created > 0)
            {
                _battleHighIndex = Math.Min(i + 1, MaxBattleMessages);
                return;
            }
        }
    }

    private bool BuffBarHidden
    {
        get
        {
            var economy = Context.State.Economy;
            return economy.InBank || economy.InTrade > 0 || economy.InShop > 0;
        }
    }

    /// <summary>VB6 <c>DrawBuffs</c>: each active buff's item or spell icon with its seconds left.</summary>
    private void DrawBuffs()
    {
        if (BuffBarHidden)
        {
            return;
        }

        var r = Context.Renderer;
        var state = Context.State;
        var faded = new Color(255, 255, 255) * (155 / 255f);
        var dx = BuffBarX;
        for (var i = 1; i <= MaxBuffs; i++)
        {
            var buff = state.Combat.Buffs[i];
            if (buff.Type == BuffType.None || buff.Timer <= 0)
            {
                continue;
            }

            r.RenderTexture(TextureSet.Gui, 2, dx, BuffBarY, 0, 0, 26, 26, 36, 36);
            if (buff.ItemNum > 0 && state.Items.Item(buff.ItemNum) is { } item)
            {
                r.RenderTexture(TextureSet.Item, item.Pic, dx, BuffBarY, 0, 0, 26, 26, 32, 32, faded);
                r.RenderText(buff.Timer.ToString(System.Globalization.CultureInfo.InvariantCulture), dx, 118, VbColors.White, 25);
            }
            else if (buff.SpellNum is >= 1 and <= MaxSpells)
            {
                r.RenderTexture(TextureSet.SpellIcon, state.Spells[buff.SpellNum].Icon, dx, BuffBarY, 0, 0, 26, 26, 32, 32, faded);
                r.RenderText(buff.Timer.ToString(System.Globalization.CultureInfo.InvariantCulture), dx, 118, VbColors.White, 25);
            }

            _buffBarPosition[i] = dx;
            dx += 28;
        }
    }

    /// <summary>VB6 <c>DrawBuffsDesc</c>: the item or spell description of the buff under the mouse.</summary>
    private void DrawBuffsDesc()
    {
        if (BuffBarHidden)
        {
            return;
        }

        var state = Context.State;
        for (var i = 1; i <= MaxBuffs; i++)
        {
            var buff = state.Combat.Buffs[i];
            var dx = _buffBarPosition[i];
            if (buff.Type == BuffType.None || buff.Timer <= 0 || !MouseOver(dx, BuffBarY, 26, 26))
            {
                continue;
            }

            if (buff.ItemNum > 0)
            {
                Tooltips.DrawItemDesc(this, buff.ItemNum, dx + 13, BuffBarY + 26);
            }
            else if (buff.SpellNum > 0)
            {
                Tooltips.DrawSpellDesc(this, buff.SpellNum, dx + 13, BuffBarY + 26);
            }
        }
    }

    /// <summary>VB6 <c>CancelBuffsFromBuffBar</c>: right-clicking a buff ends it.</summary>
    private void CancelBuffsFromBuffBar()
    {
        if (BuffBarHidden)
        {
            return;
        }

        var state = Context.State;
        for (var i = 1; i <= MaxBuffs; i++)
        {
            if (MouseOver(_buffBarPosition[i], BuffBarY, 26, 26))
            {
                Context.Client.Combat.SendCancelBuff(i);
                state.Combat.Buffs[i].Type = BuffType.None;
            }
        }
    }

    private sealed class BattleMessage
    {
        public string Text = string.Empty;
        public ChatColor Color;
        public long Created;
        public int Y;
    }
}
