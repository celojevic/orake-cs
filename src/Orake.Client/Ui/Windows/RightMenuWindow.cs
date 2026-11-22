using Orake.Client.Graphics;
using Orake.Common.Game;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The menu that opens when right-clicking the targeted player (VB6 <c>DrawRightMenu</c>, <c>RightMenu_MouseDown</c>,
/// <c>RightMenu_MouseUp</c>): trade, party, guild invite, block, the kill count and close. It follows the player.
/// </summary>
/// <remarks>VB6 left the window open (and clickable) when the target was lost; it now closes.</remarks>
public sealed class RightMenuWindow(Hud hud) : HudWindow(hud, GuiWindowId.RightMenu)
{
    private const int Trade = 1, Party = 2, Guild = 3, Close = 4, Block = 5;

    /// <summary>VB6 <c>RightMenuButtonState</c>, 1-based: 2 while pressed.</summary>
    private readonly byte[] _state = new byte[6];

    private int TargetPlayer => State.Combat.TargetType == TargetType.Player ? State.Combat.Target : 0;

    public override void Update(double elapsedMs)
    {
        if (Visible && TargetPlayer is < 1 or > GameConstants.MaxPlayers)
        {
            Hud.SetVisible(Id, false);
        }
    }

    /// <summary>The text "buttons": label, y offset in the window (VB6's 24, 38, 52, 68 and height - 25).</summary>
    private IEnumerable<(int Index, string Label, int Y)> Items()
    {
        yield return (Trade, "[Trade]", 24);
        yield return (Party, "[Party]", 38);
        yield return (Guild, "[Guild]", 52);
        yield return (Block, "[Block]", 68);
        yield return (Close, "[Close]", Area.Height - 25);
    }

    private (int X, int Y, int Width) Place(string label, int offsetY)
    {
        var width = R.TextWidth(label);
        return (Area.X + (Area.Width / 2) - (width / 2), Area.Y + offsetY, width);
    }

    /// <summary>VB6 <c>DrawRightMenu</c>: moves the window onto the target and draws it.</summary>
    public override void Draw()
    {
        var target = TargetPlayer;
        if (target is < 1 or > GameConstants.MaxPlayers)
        {
            return;
        }

        var player = State.Players[target];
        var camera = Context.Camera;
        var area = Area;
        area.X = camera.ToScreenX(player.X * 32) + player.XOffset;
        area.Y = camera.ToScreenY(player.Y * 32) + player.YOffset;
        R.RenderTextureRectangle(area.X, area.Y, area.Width, area.Height);

        var title = $"{player.Name} Lv {player.Level}";
        var (tx, ty, _) = Place(title, 10);
        R.RenderText(title, tx, ty, VbColors.White);
        foreach (var (index, label, offset) in Items())
        {
            var (x, y, width) = Place(label, offset);
            int colour;
            if (_state[index] == GuiButton.Clicked)
            {
                colour = VbColors.Grey;
            }
            else if (MouseOver(x, y, width, 14))
            {
                colour = VbColors.Cyan;
                Hud.HoverSound(1000 + index);
            }
            else
            {
                colour = index == Close ? VbColors.BrightRed : VbColors.Yellow;
                Hud.HoverSoundEnded(1000 + index);
            }

            R.RenderText(label, x, y, colour);
        }

        var (kx, ky, _) = Place("  Kills :", 85);
        R.RenderText("Kills: " + player.KillCount, kx, ky, VbColors.Orange);
    }

    /// <summary>VB6 <c>RightMenu_MouseDown</c>: presses the item under the mouse.</summary>
    public override void MouseDown(MouseButton button)
    {
        foreach (var (index, label, offset) in Items())
        {
            var (x, y, width) = Place(label, offset);
            if (MouseOver(x, y, width, 14))
            {
                _state[index] = GuiButton.Clicked;
            }
        }
    }

    /// <summary>VB6 <c>RightMenu_MouseUp</c>: releasing on a pressed item acts on the target and closes the menu.</summary>
    public override void MouseUp(MouseButton button)
    {
        var target = TargetPlayer;
        foreach (var (index, label, offset) in Items())
        {
            var (x, y, width) = Place(label, offset);
            if (MouseOver(x, y, width, 14) && _state[index] == GuiButton.Clicked)
            {
                Act(index, target);
                Hud.PlaySound(Hud.SoundButtonClick);
                Hud.SetVisible(Id, false);
            }

            _state[index] = GuiButton.Normal;
        }
    }

    private void Act(int index, int target)
    {
        var self = target == State.MyIndex;
        switch (index)
        {
            case Trade when target > 0:
                if (self)
                {
                    Hud.CreateBattleMsg("Cannot trade with yourself.", ChatColor.BrightRed);
                }
                else
                {
                    Client.Trade.SendTradeRequest();
                }

                break;
            case Party when target > 0:
                if (self)
                {
                    Client.Party.SendPartyLeave();
                }
                else
                {
                    Client.Party.SendPartyRequest();
                }

                break;
            case Guild when target > 0:
                if (self)
                {
                    Hud.CreateBattleMsg("Cannot invite yourself.", ChatColor.BrightRed);
                }
                else
                {
                    Client.Social.InviteToGuild(State.Players[target].Name);
                }

                break;
            case Block when target > 0:
                Client.Social.SendAddBlock(State.Players[target].Name.Trim());
                break;
        }
    }
}
