using Orake.Client.Graphics;
using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Rendering;

public sealed partial class EntityRenderer
{
    /// <summary>VB6 <c>NotedTransparency</c>: how much more see-through a noted item is.</summary>
    private const int NotedTransparency = 45;

    /// <summary>VB6 <c>DrawBlood</c> for every splat: shown for 20 seconds.</summary>
    public void DrawBlood()
    {
        var visuals = State.Visuals;
        var now = Now;
        for (var i = 1; i <= Core.State.CombatVisuals.RingSize; i++)
        {
            var blood = visuals.Blood[i];
            if (blood.Sprite < 1 || blood.Timer + 20000 < now)
            {
                continue;
            }

            R.RenderTexture(MiscTexture.Blood, Cam.ToScreenX(blood.X * PicX), Cam.ToScreenY(blood.Y * PicY), (blood.Sprite - 1) * PicX, 0, PicX, PicY, PicX, PicY);
        }
    }

    /// <summary>VB6 <c>DrawMapItem</c> for every item on the map.</summary>
    public void DrawMapItems()
    {
        if (!HasAny(TextureSet.Item))
        {
            return;
        }

        var items = State.Items.MapItems;
        for (var i = 1; i < items.Length; i++)
        {
            if (items[i].Num > 0)
            {
                DrawMapItem(i);
            }
        }
    }

    /// <summary>
    /// VB6 <c>DrawMapItem</c>: an item someone else may pick up first (not us or our party) is hidden. Noted stacks sit
    /// on a note. While the crawl key is held, the names of the items on that tile are listed above it.
    /// </summary>
    private void DrawMapItem(int index)
    {
        var mapItem = State.Items.MapItems[index];
        if (State.Items.Item(mapItem.Num) is not { } item || Tex(TextureSet.Item, item.Pic) is not { } texture)
        {
            return;
        }

        var owner = mapItem.PlayerName.Trim();
        if (owner.Length > 0 && owner != State.Me?.Name.Trim() && !IsPartyMemberName(owner))
        {
            return;
        }

        if (TutorialType == 3 && TutorialIndex == mapItem.Num)
        {
            DrawTutorialSelector(mapItem.X, mapItem.Y);
        }

        var x = Cam.ToScreenX(mapItem.X * PicX);
        var y = Cam.ToScreenY(mapItem.Y * PicY);
        if (item.Noted != 0 && item.Stackable != 0)
        {
            R.RenderTexture(MiscTexture.Note, x, y, 0, 0, 32, 32, 32, 32);
            R.RenderTexture(texture, x + 4, y + 4, 0, 0, 24, 24, 32, 32, Rgba(255 - item.R, 255 - item.G, 255 - item.B, 255 - item.A - NotedTransparency));
        }
        else
        {
            R.RenderTexture(texture, x, y, 0, 0, 32, 32, 32, 32, Rgba(255 - item.R, 255 - item.G, 255 - item.B, 255 - item.A));
        }

        if (!IsCrawlKeyDown())
        {
            return;
        }

        // Stack the names of everything on this tile. VB6 coloured every name by this item's rarity.
        var colour = EntityRules.RarityColor(item.Rarity);
        var textY = Cam.ToScreenY((mapItem.Y * PicY) - 14);
        var items = State.Items.MapItems;
        for (var i = 1; i < items.Length; i++)
        {
            if (items[i].Num > 0 && items[i].X == mapItem.X && items[i].Y == mapItem.Y && State.Items.Item(items[i].Num) is { } other)
            {
                var name = other.Name.Trim();
                R.RenderText(name, Cam.ToScreenX((items[i].X * PicX) + 16) - EntityRules.VbLong(R.TextWidth(name) / 2.0), textY, colour);
                textY -= 12;
            }
        }
    }

    private bool IsPartyMemberName(string name)
    {
        var party = State.Party;
        if (party.Leader <= 0)
        {
            return false;
        }

        for (var i = 1; i < party.Members.Length; i++)
        {
            var member = party.Members[i];
            if (member is > 0 and <= MaxPlayers && State.Players[member].Name.Trim() == name)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// VB6 <c>DrawMapResource</c>: the node's normal or exhausted image, standing on its tile, see-through while a
    /// player is behind it. VB6 let the last player in its loop decide the transparency; any player behind it does now.
    /// </summary>
    private void DrawMapResource(int index)
    {
        var node = State.MapResources.Nodes[index];
        var map = State.Map;
        if (node.X < 0 || node.Y < 0 || node.X > map.MaxX || node.Y > map.MaxY)
        {
            return;
        }

        var master = map.Tiles[node.X, node.Y].Data1;
        if (master is < 1 or > MaxResources || State.Resources[master].ResourceImage == 0)
        {
            return;
        }

        var definition = State.Resources[master];
        var sprite = node.State switch
        {
            0 => definition.ResourceImage,
            1 => definition.ExhaustedImage,
            _ => 0,
        };

        // VB6: "cut down everything if we're editing".
        if (Context.InMapEditor)
        {
            sprite = definition.ExhaustedImage;
        }

        if (Tex(TextureSet.Resource, sprite) is not { } texture)
        {
            return;
        }

        var rec = new SpriteFrame(0, 0, texture.Width, texture.Height);
        var x = (node.X * PicX) - EntityRules.VbLong(texture.Width / 2.0) + 16;
        var y = (node.Y * PicY) - texture.Height + 32;

        if (TutorialType == 2 && TutorialIndex == master)
        {
            DrawTutorialSelector(node.X, node.Y);
        }

        // VB6 compared tiles: a player above the node's tile, within its height and half width, is behind it.
        var alpha = 255;
        for (var i = 1; i <= PlayerHighIndex; i++)
        {
            if (!IsOnMyMap(i))
            {
                continue;
            }

            var player = State.Players[i];
            if (player.Y < node.Y && player.Y > node.Y - (texture.Height / 32.0)
                && player.X >= node.X - (texture.Width / 2.0 / 32) && player.X <= node.X + (texture.Width / 2.0 / 32))
            {
                alpha = 150;
            }
        }

        DrawResource(sprite, alpha, x, y, rec);
    }

    /// <summary>VB6 <c>DrawResource</c>.</summary>
    private void DrawResource(int sprite, int alpha, int x, int y, SpriteFrame rec)
    {
        if (Tex(TextureSet.Resource, sprite) is not { } texture)
        {
            return;
        }

        R.RenderTexture(texture, Cam.ToScreenX(x), Cam.ToScreenY(y), rec.Left, rec.Top, rec.Width, rec.Height, rec.Width, rec.Height, Rgba(255, 255, 255, alpha));
    }
}
