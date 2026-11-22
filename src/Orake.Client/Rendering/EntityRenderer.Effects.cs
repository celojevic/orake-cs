using Orake.Client.Core.State;
using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Rendering;

public sealed partial class EntityRenderer
{
    /// <summary>VB6 <c>AnimColumns</c>: animation sheets are 5 frames of 192x192 across.</summary>
    private const int AnimColumns = 5, AnimFrameSize = 192;

    /// <summary>VB6 <c>BarWidth_NpcHP</c>/<c>BarWidth_NpcHP_Max</c>: the drawn and target widths of the elastic NPC bars.</summary>
    private readonly int[] _npcBarWidth = new int[MaxMapNpcs + 1];
    private readonly int[] _npcBarTarget = new int[MaxMapNpcs + 1];

    /// <summary>VB6 <c>BarWidth_PlayerHP</c>/<c>BarWidth_PlayerHP_Max</c>.</summary>
    private readonly int[] _playerBarWidth = new int[MaxPlayers + 1];
    private readonly int[] _playerBarTarget = new int[MaxPlayers + 1];

    private int _targetFrame;
    private long _targetTimer;

    /// <summary>VB6 <c>CheckAnimInstance</c>: advances an animation's frames on both layers; clears it when both are done.</summary>
    private void CheckAnimInstance(int index)
    {
        var instance = State.Visuals.Animations[index];
        if (instance.Animation <= 0 || instance.Animation >= MaxAnimations)
        {
            return;
        }

        var definition = State.Animations[instance.Animation];
        var now = Now;
        for (var layer = 0; layer <= 1; layer++)
        {
            if (!instance.Used[layer])
            {
                continue;
            }

            if (instance.FrameIndex[layer] == 0)
            {
                instance.FrameIndex[layer] = 1;
            }

            if (instance.LoopIndex[layer] == 0)
            {
                instance.LoopIndex[layer] = 1;
            }

            if (instance.Timer[layer] + definition.LoopTime[layer] <= now)
            {
                if (instance.FrameIndex[layer] >= definition.Frames[layer])
                {
                    instance.LoopIndex[layer]++;
                    if (instance.LoopIndex[layer] > definition.LoopCount[layer])
                    {
                        instance.Used[layer] = false;
                    }
                    else
                    {
                        instance.FrameIndex[layer] = 1;
                    }
                }
                else
                {
                    instance.FrameIndex[layer]++;
                }

                instance.Timer[layer] = now;
            }
        }

        if (!instance.Used[0] && !instance.Used[1])
        {
            State.Visuals.Animations[index] = new AnimationInstance();
        }
    }

    /// <summary>VB6 <c>DrawAnimation i, layer</c> for every animation instance on that layer (0 below, 1 above).</summary>
    public void DrawAnimations(int layer)
    {
        if (!HasAny(TextureSet.Animation))
        {
            return;
        }

        for (var i = 1; i <= CombatVisuals.RingSize; i++)
        {
            if (State.Visuals.Animations[i].Used[layer])
            {
                DrawAnimation(i, layer);
            }
        }
    }

    /// <summary>VB6 <c>DrawAnimation</c>: a 192x192 frame centred on its tile, or on the player, NPC or pet it follows.</summary>
    private void DrawAnimation(int index, int layer)
    {
        var instance = State.Visuals.Animations[index];
        if (instance.Animation is < 1 or > MaxAnimations)
        {
            State.Visuals.Animations[index] = new AnimationInstance();
            return;
        }

        var sprite = State.Animations[instance.Animation].Sprite[layer];
        if (Tex(TextureSet.Animation, sprite) is not { } texture)
        {
            return;
        }

        var frameIndex = Math.Max(1, instance.FrameIndex[layer]);
        var top = AnimFrameSize * ((frameIndex - 1) / AnimColumns);
        var left = AnimFrameSize * ((frameIndex - 1) % AnimColumns);
        const int half = AnimFrameSize / 2;

        int x = 0, y = 0;
        var lockIndex = instance.LockIndex;
        switch (instance.LockType)
        {
            case TargetType.Player:
                // Stays at 0,0 when the player has gone, as in VB6.
                if (IsOnMyMap(lockIndex))
                {
                    var player = State.Players[lockIndex];
                    x = (player.X * PicX) + 16 - half + player.XOffset;
                    y = (player.Y * PicY) + 16 - half + player.YOffset;
                }

                break;

            case TargetType.Npc:
                if (State.MapNpcs.At(lockIndex) is not { Num: > 0 } npc || npc.Hp <= 0)
                {
                    State.Visuals.Animations[index] = new AnimationInstance();
                    return;
                }

                x = (npc.X * PicX) + 16 - half + npc.XOffset;
                y = (npc.Y * PicY) + 16 - half + npc.YOffset;
                break;

            case TargetType.Pet:
                if (lockIndex is < 1 or > MaxPlayers || !State.Players[lockIndex].Pet.Alive)
                {
                    State.Visuals.Animations[index] = new AnimationInstance();
                    return;
                }

                var pet = State.Players[lockIndex].Pet;
                x = (pet.X * PicX) + 16 - half + pet.XOffset;
                y = (pet.Y * PicY) + 16 - half + pet.YOffset;
                break;

            default:
                x = (instance.X * 32) + 16 - half;
                y = (instance.Y * 32) + 16 - half;
                break;
        }

        R.RenderTexture(texture, Cam.ToScreenX(x), Cam.ToScreenY(y - 20), left, top, AnimFrameSize, AnimFrameSize, AnimFrameSize, AnimFrameSize);
    }

    /// <summary>
    /// The flight half of VB6 <c>DrawProjectile</c>: arrows fly at their target at 0.3 px/ms and spin; Poison Wars
    /// arrows fly a quarter tile a frame in their direction. Projectiles that arrive, leave the map, hit a wall or hit
    /// another player are removed.
    /// </summary>
    /// <remarks>
    /// VB6 stored the heading in a Long, rounding it to whole radians, so arrows wobbled towards their target; the exact
    /// heading is used here. VB6 also stopped removing projectiles for the frame after the first Poison Wars removal.
    /// </remarks>
    private void UpdateProjectiles(double elapsedMs)
    {
        var list = State.Visuals.Projectiles;
        var map = State.Map;
        var maxX = map.MaxX * PicX;
        var maxY = map.MaxY * PicY;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            var p = list[i];
            if (p.Graphic <= 0)
            {
                list.RemoveAt(i);
                continue;
            }

            if (p.IsPoisonWars)
            {
                switch (p.Dir)
                {
                    case Direction.Up:
                        p.Y = Math.Max(0, p.Y - (PicY / 4));
                        p.Rotate = 0;
                        break;
                    case Direction.Right:
                        p.X = Math.Min(maxX, p.X + (PicX / 4));
                        p.Rotate = 90;
                        break;
                    case Direction.Down:
                        p.Y = Math.Min(maxY, p.Y + (PicY / 4));
                        p.Rotate = 180;
                        break;
                    case Direction.Left:
                        p.X = Math.Max(0, p.X - (PicX / 4));
                        p.Rotate = 270;
                        break;
                }

                if (PoisonWarsArrowStops(p))
                {
                    list.RemoveAt(i);
                }

                continue;
            }

            var radians = EntityRules.Bearing(p.X, p.Y, p.TargetX, p.TargetY) * Math.PI / 180;
            p.X += EntityRules.VbLong(Math.Sin(radians) * elapsedMs * 0.3);
            p.Y -= EntityRules.VbLong(Math.Cos(radians) * elapsedMs * 0.3);
            if (p.RotateSpeed > 0)
            {
                p.Rotate += (float)(p.RotateSpeed * elapsedMs * 0.01);
                while (p.Rotate > 360)
                {
                    p.Rotate -= 360;
                }
            }

            if (Math.Abs(p.X - p.TargetX) < 20 && Math.Abs(p.Y - p.TargetY) < 20)
            {
                list.RemoveAt(i);
            }
        }
    }

    /// <summary>VB6 <c>DrawProjectile</c>'s erase loop for a Poison Wars arrow.</summary>
    private bool PoisonWarsArrowStops(Projectile p)
    {
        var map = State.Map;
        var tileX = p.X / (double)PicX;
        var tileY = p.Y / (double)PicY;
        if (tileX <= 0 || tileX >= map.MaxX || tileY <= 0 || tileY >= map.MaxY)
        {
            return true;
        }

        var tx = EntityRules.VbLong(tileX);
        var ty = EntityRules.VbLong(tileY);
        if (map.Tiles[tx, ty].Type == (byte)TileType.Blocked)
        {
            return true;
        }

        for (var n = 1; n <= PlayerHighIndex; n++)
        {
            if (n != State.MyIndex && IsOnMyMap(n) && State.Players[n].X == tileX && State.Players[n].Y == tileY)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The drawing half of VB6 <c>DrawProjectile</c>.</summary>
    public void DrawProjectiles()
    {
        foreach (var p in State.Visuals.Projectiles)
        {
            if (Tex(TextureSet.Projectile, p.Graphic) is { } texture)
            {
                R.RenderTexture(texture, Cam.ToScreenX(p.X), Cam.ToScreenY(p.Y), 0, 0, PicX, PicY, PicX, PicY, null, p.Rotate);
            }
        }
    }

    /// <summary>The 20 ms elastic bar timer of VB6 <c>GameLoop</c> (the map part: NPC and player HP bars).</summary>
    private void UpdateBars()
    {
        for (var i = 1; i <= MaxMapNpcs; i++)
        {
            if (State.MapNpcs[i].Num > 0)
            {
                _npcBarWidth[i] = EntityRules.SetBarWidth(_npcBarTarget[i], _npcBarWidth[i]);
            }
        }

        for (var i = 1; i <= PlayerHighIndex; i++)
        {
            if (IsOnMyMap(i))
            {
                _playerBarWidth[i] = EntityRules.SetBarWidth(_playerBarTarget[i], _playerBarWidth[i]);
            }
        }
    }

    /// <summary>
    /// VB6 <c>DrawBars</c>: our cast bar, our HP bar (elastic) and other players' HP bars, under them while hurt. The
    /// NPC bars were commented out in VB6 and aren't drawn (VB6 still set their target width, on a different scale
    /// from the target panel's, which only made the two fight; that is left out).
    /// </summary>
    public void DrawBars()
    {
        if (State.Me is not { } me)
        {
            return;
        }

        var bars = R.Textures.Get(MiscTexture.Bars);
        var sWidth = bars.Width;
        var sHeight = bars.Height / 4;
        var myIndex = State.MyIndex;

        // Cast time bar.
        var combat = State.Combat;
        if (combat.SpellBuffer is > 0 and <= MaxPlayerSpells)
        {
            var spellNum = combat.PlayerSpells[combat.SpellBuffer].Spell;
            if (spellNum is > 0 and <= MaxSpells && State.Spells[spellNum].CastTime > 0)
            {
                var x = (me.X * PicX) + me.XOffset + 16 - (sWidth / 2);
                var y = (me.Y * PicY) + me.YOffset + 35 + sHeight + 1;
                var width = EntityRules.VbLong((Now - combat.SpellBufferTimer) / (State.Spells[spellNum].CastTime * 1000.0) * sWidth);
                R.RenderTexture(bars, Cam.ToScreenX(x), Cam.ToScreenY(y), 0, sHeight * 3, sWidth, sHeight, sWidth, sHeight);
                R.RenderTexture(bars, Cam.ToScreenX(x), Cam.ToScreenY(y), 0, sHeight * 2, Math.Min(width, sWidth), sHeight, Math.Min(width, sWidth), sHeight);
            }
        }

        // Our health bar.
        var mine = combat.Players[myIndex];
        if (mine.Hp > 0 && mine.Hp < mine.MaxHp)
        {
            var x = (me.X * PicX) + me.XOffset + 16 - (sWidth / 2);
            var y = (me.Y * PicY) + me.YOffset + 35;
            _playerBarTarget[myIndex] = EntityRules.VbLong(mine.Hp / (double)mine.MaxHp * sWidth);
            R.RenderTexture(bars, Cam.ToScreenX(x), Cam.ToScreenY(y), 0, sHeight, sWidth, sHeight, sWidth, sHeight);
            var width = _playerBarWidth[myIndex];
            R.RenderTexture(bars, Cam.ToScreenX(x), Cam.ToScreenY(y), 0, 0, width, sHeight, width, sHeight);
        }

        // Other players' health bars.
        for (var i = 1; i <= PlayerHighIndex; i++)
        {
            if (i == myIndex || !IsOnMyMap(i))
            {
                continue;
            }

            var other = combat.Players[i];
            if (other.Hp > 0 && other.Hp < other.MaxHp)
            {
                var player = State.Players[i];
                var x = (player.X * PicX) + player.XOffset + 16 - (sWidth / 2);
                var y = (player.Y * PicY) + player.YOffset + 35;
                var width = EntityRules.VbLong(other.Hp / (double)other.MaxHp * sWidth);
                R.RenderTexture(bars, Cam.ToScreenX(x), Cam.ToScreenY(y), 0, sHeight, sWidth, sHeight, sWidth, sHeight);
                R.RenderTexture(bars, Cam.ToScreenX(x), Cam.ToScreenY(y), 0, 0, width, sHeight, width, sHeight);
            }
        }
    }

    /// <summary>VB6 <c>DrawHover</c> for the player or NPC under the mouse (not our current target).</summary>
    public void DrawHovers()
    {
        var combat = State.Combat;
        var curX = Context.CursorTileX;
        var curY = Context.CursorTileY;
        for (var i = 1; i <= PlayerHighIndex; i++)
        {
            var player = State.Players[i];
            if (IsOnMyMap(i) && player.X == curX && player.Y == curY && !(combat.TargetType == TargetType.Player && combat.Target == i))
            {
                DrawHover((player.X * 32) + player.XOffset, (player.Y * 32) - 30 + player.YOffset);
            }
        }

        for (var i = 1; i <= State.MapNpcs.HighIndex; i++)
        {
            var npc = State.MapNpcs[i];
            if (npc.Num > 0 && npc.X == curX && npc.Y == curY && !(combat.TargetType == TargetType.Npc && combat.Target == i))
            {
                DrawHover((npc.X * 32) + npc.XOffset, (npc.Y * 32) - 30 + npc.YOffset);
            }
        }
    }

    /// <summary>VB6 <c>DrawHover</c>: the right half of the target texture, clipped at the screen's top and left.</summary>
    private void DrawHover(int x, int y)
    {
        var texture = R.Textures.Get(MiscTexture.Target);
        var width = texture.Width / 2;
        var height = texture.Height;
        int left = texture.Width / 2, top = 0;
        var right = left + width;
        x = Cam.ToScreenX(x - EntityRules.VbLong((width - 32) / 2.0));
        y = Cam.ToScreenY(y);
        if (y < 0)
        {
            top -= y;
            y = 0;
        }

        if (x < 0)
        {
            left -= x;
            x = 0;
        }

        R.RenderTexture(texture, x, y, left, top, right - left, height - top, right - left, height - top);
    }

    /// <summary>VB6 <c>DrawTarget</c> on our current target, bobbing every 200 ms, and <c>DrawTargetDetails</c>.</summary>
    public void DrawTarget()
    {
        var combat = State.Combat;
        int x, y;
        if (combat.Target <= 0)
        {
            return;
        }

        if (combat.TargetType == TargetType.Player && combat.Target <= MaxPlayers)
        {
            var player = State.Players[combat.Target];
            x = (player.X * 32) + player.XOffset;
            y = (player.Y * 32) + player.YOffset - 10;
        }
        else if (combat.TargetType == TargetType.Npc && State.MapNpcs.At(combat.Target) is { } npc)
        {
            x = (npc.X * 32) + npc.XOffset;
            y = (npc.Y * 32) + npc.YOffset - 10;
        }
        else
        {
            return;
        }

        var texture = R.Textures.Get(MiscTexture.Target);
        var width = texture.Width / 2;
        var height = texture.Height;
        int left = 0, top = 0;
        x = Cam.ToScreenX(x - EntityRules.VbLong((width - 32) / 2.0));
        y = Cam.ToScreenY(y - 20);
        if (y < 0)
        {
            top -= y;
            y = 0;
        }

        if (x < 0)
        {
            left -= x;
            x = 0;
        }

        if (_targetTimer < Now)
        {
            _targetFrame = _targetFrame == 1 ? 0 : _targetFrame + 1;
            _targetTimer = Now + 200;
        }

        DrawTargetDetails();
        if (_targetFrame == 0)
        {
            R.RenderTexture(texture, x, y - 2, left, top, width - left, height - top + 4, width - left, height - top);
        }
        else
        {
            R.RenderTexture(texture, x, y, left, top, width - left, height - top, width - left, height - top);
        }
    }

    /// <summary>VB6 <c>DrawTargetDetails</c>: a targeted NPC's name, level and elastic HP bar at the top of the screen.</summary>
    private void DrawTargetDetails()
    {
        var combat = State.Combat;
        if (combat.TargetType != TargetType.Npc || State.MapNpcs.At(combat.Target) is not { Num: > 0 } npc || npc.Hp == 0)
        {
            return;
        }

        var definition = State.Npcs[npc.Num];
        var gui13 = R.Textures.Get(TextureSet.Gui, 13);
        var guiWidth = gui13?.Width ?? 0;
        var guiHeight = gui13?.Height ?? 0;
        var centerX = EntityRules.VbLong((R.ScreenWidth / 2.0) - (guiWidth / 2.0) + PicX);
        var y = 90;
        R.RenderText(definition.Name.Trim(), centerX, y, VbColors.Yellow);
        R.RenderText("Lvl: " + definition.Level, centerX + 138, y, VbColors.Yellow);

        const int barWidth = 171;
        y += 15;
        if (definition.Hp > 0)
        {
            _npcBarTarget[combat.Target] = EntityRules.VbLong(npc.Hp / (double)definition.Hp * barWidth);
        }

        R.RenderTexture(gui13, centerX, y, 0, 0, _npcBarTarget[combat.Target], guiHeight, _npcBarWidth[combat.Target], guiHeight);
        var hp = npc.Hp.ToString(System.Globalization.CultureInfo.InvariantCulture);
        R.RenderText(hp, centerX + (barWidth / 2) - EntityRules.VbLong(R.TextWidth(hp) / 2.0), y, VbColors.White);
    }
}
