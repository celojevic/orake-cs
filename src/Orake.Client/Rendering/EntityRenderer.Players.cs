using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Common.Game;

namespace Orake.Client.Rendering;

public sealed partial class EntityRenderer
{
    /// <summary>VB6 <c>PaperdollOrder</c> (set in <c>Main</c>): the order worn items are drawn over the body, 1-based.</summary>
    internal static readonly EquipmentSlot[] PaperdollOrder =
    [
        default,
        EquipmentSlot.Ring, EquipmentSlot.CostumeRing, EquipmentSlot.Boots, EquipmentSlot.Legs, EquipmentSlot.CostumeLegs,
        EquipmentSlot.Armor, EquipmentSlot.CostumeArmor, EquipmentSlot.Helmet, EquipmentSlot.Cosmetic, EquipmentSlot.Shield,
        EquipmentSlot.Weapon, EquipmentSlot.Aura, EquipmentSlot.CostumeRing2, EquipmentSlot.Necklace, EquipmentSlot.Gloves,
    ];

    private int _tutorialAnim;
    private long _tutorialAnimTimer;

    /// <summary>
    /// Costumes show on safe maps (VB6 <c>Map.Moral = MAP_MORAL_SAFE Or MAP_MORAL_NPCSINGLE</c>). VB6 also checked
    /// <c>CheckServer = 3</c>, which was never true (all four server ports were the same, so the first case won).
    /// </summary>
    private bool CostumesShown => (MapMoral)State.Map.Moral is MapMoral.Safe or MapMoral.NpcSingle;

    private int Equipment(int index, EquipmentSlot slot) => State.Items.EquipmentOf(index, slot);

    /// <summary>The paperdoll of an item, 0 when none (VB6 <c>Item(n).Paperdoll</c>).</summary>
    private int PaperdollOf(int itemNum) => State.Items.Item(itemNum)?.Paperdoll ?? 0;

    /// <summary>VB6 <c>DrawPlayer</c>: the body, paperdolls in order, aura, the CTF flag; also sets our roof threshold.</summary>
    private void DrawPlayer(int index)
    {
        var player = State.Players[index];
        var combat = State.Combat.Players[index];
        var sprite = player.Sprite;
        if (Tex(TextureSet.Character, sprite) is not { } texture)
        {
            return;
        }

        var now = Now;
        var anim = _playerAnim[index];
        var weapon = Equipment(index, EquipmentSlot.Weapon);
        var attackSpeed = weapon > 0 ? State.Items.Item(weapon)?.Speed ?? 1000 : 1000;
        var attackShowing = combat.AttackTimer + (attackSpeed / 2.0) > now;
        var slashing = attackShowing && combat.Attacking;
        var frame = 0;
        if (!EntityRules.IsAnimated(sprite))
        {
            if (!attackShowing)
            {
                frame = EntityRules.WalkFrame(player.Dir, player.XOffset, player.YOffset, anim.Step);
            }
        }
        else
        {
            frame = EntityRules.IdleFrame(anim, now);
        }

        // The attack shows for the weapon's speed.
        if (combat.AttackTimer + attackSpeed < now)
        {
            combat.Attacking = false;
            combat.AttackTimer = 0;
        }

        var slashFrame = slashing ? EntityRules.SlashFrame(anim, now, 3, attackSpeed / 8) : 0;
        var rec = EntityRules.Frame(texture.Width, texture.Height, player.Dir, frame, slashing, slashFrame, 4);

        // Our threshold (inside a roofed area) for the roof layer (VB6 Player(MyIndex).Threshold).
        if (State.Me is { } me && me.X >= 0 && me.Y >= 0 && me.X <= State.Map.MaxX && me.Y <= State.Map.MaxY)
        {
            State.Events.Threshold = State.Map.Tiles[me.X, me.Y].Layers[(int)MapLayer.Roof].Tileset > 0 ? (byte)1 : (byte)0;
        }

        var x = (player.X * PicX) + player.XOffset - EntityRules.VbLong(((texture.Width / 8.0) - 32) / 2);
        var y = texture.Height / 4.0 > 32
            ? (player.Y * PicY) + player.YOffset - EntityRules.VbLong(((texture.Height / 4.0) + 12) / 2)
            : (player.Y * PicY) + player.YOffset;

        var transformed = player.Transformed > 0;
        var ring = Equipment(index, EquipmentSlot.Ring);
        var costumeRing = Equipment(index, EquipmentSlot.CostumeRing);

        // Facing down, rings are behind the body.
        if (!transformed && player.Dir == Direction.Down)
        {
            DrawRings(ring, costumeRing, x, y, rec);
        }

        var flashing = now <= State.Session.PlayerFlashUntil[index];
        DrawSprite(sprite, x, y, rec, flash: flashing);

        if (!transformed && player.Dir != Direction.Up)
        {
            DrawPaperdoll(PaperdollOf(Equipment(index, EquipmentSlot.Aura)), x, y, rec);
        }

        var flag = State.Minigames.Flags[index];
        if (flag > 0)
        {
            DrawPaperdoll(flag == 1 ? 16 : 15, x, y, rec);
        }

        if (transformed)
        {
            return;
        }

        for (var i = 2; i < PaperdollOrder.Length; i++)
        {
            var slot = PaperdollOrder[i];
            if (slot is EquipmentSlot.Ring or EquipmentSlot.CostumeRing)
            {
                continue;
            }

            var paperdoll = PaperdollOf(Equipment(index, slot));

            // VB6 skipped the costume armour (order 7) on maps where items aren't lost.
            if (paperdoll <= 0 || (i == 7 && State.Map.LoseItems == 0))
            {
                continue;
            }

            var draw = slot switch
            {
                // A cosmetic with a paperdoll replaces the helmet.
                EquipmentSlot.Helmet => PaperdollOf(Equipment(index, EquipmentSlot.Cosmetic)) <= 0,

                // Costumes replace armour and legs where they show.
                EquipmentSlot.Armor => !(PaperdollOf(Equipment(index, EquipmentSlot.CostumeArmor)) > 0 && CostumesShown),
                EquipmentSlot.Legs => !(PaperdollOf(Equipment(index, EquipmentSlot.CostumeLegs)) > 0 && CostumesShown),
                EquipmentSlot.CostumeArmor or EquipmentSlot.CostumeLegs => CostumesShown,

                // Facing up the aura is drawn over everything instead of after the body.
                EquipmentSlot.Aura => player.Dir == Direction.Up,
                _ => true,
            };

            if (draw)
            {
                DrawPaperdoll(paperdoll, x, y, rec);
            }
        }

        if (player.Dir != Direction.Down)
        {
            DrawRings(ring, costumeRing, x, y, rec);
        }
    }

    /// <summary>The ring and costume ring paperdolls (the costume ring shows instead on safe maps).</summary>
    private void DrawRings(int ring, int costumeRing, int x, int y, SpriteFrame rec)
    {
        var ringDoll = PaperdollOf(ring);
        var costumeDoll = PaperdollOf(costumeRing);
        if (ringDoll > 0 && !(costumeDoll > 0 && CostumesShown))
        {
            DrawPaperdoll(ringDoll, x, y, rec);
        }

        if (costumeDoll > 0 && CostumesShown)
        {
            DrawPaperdoll(costumeDoll, x, y, rec);
        }
    }

    /// <summary>VB6 <c>DrawPaperdoll</c>: a paperdoll sheet frame at map pixels; a flash draws it half transparent.</summary>
    private void DrawPaperdoll(int sprite, int x, int y, SpriteFrame rec, int a = 255, int r = 255, int g = 255, int b = 255, bool flash = false)
    {
        if (Tex(TextureSet.Paperdoll, sprite) is not { } texture)
        {
            return;
        }

        var alpha = flash ? EntityRules.VbLong(a / 2.0) : a;
        R.RenderTexture(texture, Cam.ToScreenX(x), Cam.ToScreenY(y), rec.Left, rec.Top, rec.Width, rec.Height, rec.Width, rec.Height, Rgba(r, g, b, alpha));
    }

    /// <summary>VB6 <c>DrawSprite</c>: a character sheet frame at map pixels; a flash draws it half transparent.</summary>
    private void DrawSprite(int sprite, int x, int y, SpriteFrame rec, int a = 255, int r = 255, int g = 255, int b = 255, bool flash = false)
    {
        if (Tex(TextureSet.Character, sprite) is not { } texture)
        {
            return;
        }

        var alpha = flash ? EntityRules.VbLong(a / 2.0) : a;
        R.RenderTexture(texture, Cam.ToScreenX(x), Cam.ToScreenY(y), rec.Left, rec.Top, rec.Width, rec.Height, rec.Width, rec.Height, Rgba(r, g, b, alpha));
    }

    /// <summary>
    /// VB6 <c>DrawShadow</c>: the shadow under a sprite. VB6 defined it (with <c>hasShadow</c>) but never called it,
    /// so it isn't drawn here either; kept for completeness.
    /// </summary>
    internal void DrawShadow(int sprite, int x, int y)
    {
        if (EntityRules.HasShadow(sprite))
        {
            R.RenderTexture(MiscTexture.Shadow, Cam.ToScreenX(x), Cam.ToScreenY(y), 0, 0, 32, 32, 32, 32);
        }
    }

    /// <summary>VB6 <c>DrawBone</c>: a dead player is a bone (item picture 245).</summary>
    private void DrawBone(int index)
    {
        var player = State.Players[index];
        R.RenderTexture(Tex(TextureSet.Item, 245), Cam.ToScreenX(player.X * PicX), Cam.ToScreenY(player.Y * PicY), 0, 0, PicX, PicY, PicX, PicY);
    }

    /// <summary>VB6 <c>DrawPet</c>.</summary>
    private void DrawPet(int index)
    {
        var pet = State.Players[index].Pet;
        var combat = State.Combat.Players[index];
        var sprite = pet.Sprite;
        if (Tex(TextureSet.Character, sprite) is not { } texture)
        {
            return;
        }

        var now = Now;
        var anim = _petAnim[index];
        const int attackSpeed = 1000;
        var attackShowing = combat.PetAttackTimer + (attackSpeed / 2) > now;
        var slashing = attackShowing && combat.PetAttacking;
        var frame = 0;
        if (!EntityRules.IsAnimated(sprite))
        {
            if (slashing)
            {
                frame = 1;
            }
            else if (!attackShowing)
            {
                frame = EntityRules.WalkFrame(pet.Dir, pet.XOffset, pet.YOffset, anim.Step);
            }
        }
        else
        {
            frame = EntityRules.IdleFrame(anim, now);
        }

        if (combat.PetAttackTimer + attackSpeed < now)
        {
            combat.PetAttacking = false;
            combat.PetAttackTimer = 0;
        }

        var slashFrame = slashing ? EntityRules.SlashFrame(anim, now, 5, 90) : 0;
        var rec = EntityRules.Frame(texture.Width, texture.Height, pet.Dir, frame, slashing, slashFrame, 2);
        var x = (pet.X * PicX) + pet.XOffset - EntityRules.VbLong(((texture.Width / 8.0) - 32) / 2);
        var y = texture.Height / 4.0 > 32
            ? (pet.Y * PicY) + pet.YOffset - EntityRules.VbLong(texture.Height / 4.0 / 2)
            : (pet.Y * PicY) + pet.YOffset;
        DrawSprite(sprite, x, y, rec);
    }

    /// <summary>VB6 <c>DrawNpc</c>: the NPC's sprite tinted by its definition's colour, half transparent while flashing.</summary>
    private void DrawNpc(int slot)
    {
        var npc = State.MapNpcs[slot];
        if (npc.Num is < 1 or > GameConstants.MaxNpcs)
        {
            return;
        }

        var definition = State.Npcs[npc.Num];
        var sprite = definition.Sprite;
        if (Tex(TextureSet.Character, sprite) is not { } texture)
        {
            return;
        }

        var now = Now;
        var anim = _npcAnim[slot];
        const int attackSpeed = 1000;
        var slashing = false;
        var frame = 0;
        if (!EntityRules.IsAnimated(sprite))
        {
            if (npc.AttackTimer + (attackSpeed / 2) > now)
            {
                if (npc.Attacking)
                {
                    slashing = true;
                    frame = 1;
                }
            }
            else
            {
                frame = EntityRules.WalkFrame(npc.Dir, npc.XOffset, npc.YOffset, anim.Step);
            }
        }
        else
        {
            // VB6 never showed the attack of an always-animated NPC.
            frame = EntityRules.IdleFrame(anim, now);
        }

        if (npc.AttackTimer + attackSpeed < now)
        {
            npc.Attacking = false;
            npc.AttackTimer = 0;
        }

        if (TutorialType == 1 && TutorialIndex == npc.Num)
        {
            DrawTutorialSelector(npc.X, npc.Y);
        }

        var slashFrame = slashing ? EntityRules.SlashFrame(anim, now, 5, 90) : 0;
        var rec = EntityRules.Frame(texture.Width, texture.Height, npc.Dir, frame, slashing, slashFrame, 2);
        var x = (npc.X * PicX) + npc.XOffset - EntityRules.VbLong(((texture.Width / 8.0) - 32) / 2);
        var y = texture.Height / 4.0 > 32
            ? (npc.Y * PicY) + npc.YOffset - EntityRules.VbLong(texture.Height / 4.0 / 2)
            : (npc.Y * PicY) + npc.YOffset;

        var flashing = now <= State.Session.NpcFlashUntil[slot];
        DrawSprite(sprite, x, y, rec, 255 - definition.A, 255 - definition.R, 255 - definition.G, 255 - definition.B, flashing);
    }

    /// <summary>VB6 <c>DrawTutSelector</c>: the animated tutorial ring (GUI 49, 8 frames of 96 px, 150 ms each).</summary>
    private void DrawTutorialSelector(int x, int y)
    {
        if (_tutorialAnimTimer < Now)
        {
            _tutorialAnim = (_tutorialAnim + 1) % 8;
            _tutorialAnimTimer = Now + 150;
        }

        var posX = (x * PicX) - 32;
        var posY = (y * PicY) - 32;
        R.RenderTexture(TextureSet.Gui, 49, Cam.ToScreenX(posX), Cam.ToScreenY(posY), 96 * _tutorialAnim, 0, 96, 96, 96, 96);
    }
}
