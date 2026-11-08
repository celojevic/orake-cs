using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;
using Orake.GameServer.World;

namespace Orake.GameServer.Features;

/// <summary>
/// Crafting at craft tiles (VB6 modCrafting: HandleDragItemTile, HandleSelectRecipe, HandleRequestRecipe(s),
/// ItemDraggedToTile, DoRecipeLogic and helpers). The recipe editor (RequestEditRecipe/SaveRecipe) is Phase 4.
/// </summary>
public sealed class CraftingFeature : IGameFeature
{
    /// <summary>VB6 MAX_COUNT: the largest ingredient/product count and production run.</summary>
    private const int MaxCount = 1500;

    private static readonly string[] ToolNames = ["Unknown", "Hatchet", "Rod", "Pickaxe", "Sick", "Crafting tools", "Magic Bottle"];

    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly PlayerStats _stats;
    private readonly Progression _progression;
    private readonly Inventory _inventory;

    public CraftingFeature(GameContent content, GamePackets packets, PlayerStats stats, Progression progression, Inventory inventory)
    {
        _content = content;
        _packets = packets;
        _stats = stats;
        _progression = progression;
        _inventory = inventory;
    }

    /// <summary>After each item is crafted: (player, product item). For quest "gather" tasks (VB6 CheckTasks GOGATHER).</summary>
    public Action<ClientSession, int>? ItemCrafted { get; set; }

    public void Register(ClientPacketRouter router)
    {
        router.Register(ClientPacket.RequestRecipes, (session, _) => SendAllRecipes(session));
        router.Register(ClientPacket.RequestRecipe, HandleRequestRecipe);
        router.Register(ClientPacket.DragItemTile, HandleDragItemTile);
        router.Register(ClientPacket.SelectRecipe, HandleSelectRecipe);

        // VB6 HandleAcceptAlchy answered SAlchyQuestion, which the server no longer sends (the alchemy spell converts
        // without asking). It trusted TempInvSlot, which any Cast packet sets, so a forged packet sold any stack
        // anywhere for a quarter of its price with no spell, mana or cooldown. The packet is ignored.
        router.Register(ClientPacket.AcceptAlchy, (_, _) => { });
    }

    private RecipeDefinition? Recipe(int index) => index is >= 1 and <= GameConstants.MaxRecipes && index < _content.Recipes.Length ? _content.Recipes[index] : null;

    // ---------------------------------------------------------------------------------------------
    // Packets
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>SendRecipes(Index, True)</c>.</summary>
    private void SendAllRecipes(ClientSession session)
    {
        for (var i = 1; i < _content.Recipes.Length && i <= GameConstants.MaxRecipes; i++)
        {
            if (VbString.TrimToNull(_content.Recipes[i].Name).Length > 0)
            {
                _packets.Recipe(session, i);
            }
        }
    }

    private void HandleRequestRecipe(ClientSession session, PacketReader reader)
    {
        var index = reader.ReadInt32();
        if (!reader.HasFailed && Recipe(index) is not null)
        {
            _packets.Recipe(session, index);
        }
    }

    /// <summary>VB6 <c>SendPossibleRecipes</c>: each recipe and whether it can be made now (True is sent as 255).</summary>
    private void SendPossibleRecipes(ClientSession session, List<int> recipes)
    {
        var p = ClientSessions.Packet(ServerPacket.PossibleRecipes, 8 + (recipes.Count * 5));
        p.WriteInt32(recipes.Count);
        foreach (var r in recipes)
        {
            p.WriteInt32(r);
            p.WriteByte(CanDoRecipe(session, r) ? (byte)255 : (byte)0);
        }

        ClientSessions.SendTo(session, p);
    }

    // ---------------------------------------------------------------------------------------------
    // Dragging an item onto a craft tile
    // ---------------------------------------------------------------------------------------------

    /// <summary>VB6 <c>HandleDragItemTile</c> / <c>ItemDraggedToTile</c>.</summary>
    private void HandleDragItemTile(ClientSession session, PacketReader reader)
    {
        var slot = reader.ReadInt32();
        var x = reader.ReadInt32();
        var y = reader.ReadInt32();
        if (reader.HasFailed || !session.IsPlaying || slot is < 1 or > GameConstants.MaxPlayerInventory)
        {
            return;
        }

        var c = session.Character!;
        var map = _content.Maps[c.Map];
        if (x < 0 || x > map.MaxX || y < 0 || y > map.MaxY || map.Tiles[x, y].Type != (byte)TileType.Craft)
        {
            return;
        }

        var itemNum = c.Inventory[slot].ItemNum;
        if (!_inventory.IsValidItem(itemNum))
        {
            return;
        }

        if (Math.Sqrt(((x - c.X) * (x - c.X)) + ((y - c.Y) * (y - c.Y))) > 3)
        {
            _packets.PlayerMsg(session, "You must stand closer to the crafting tile.", ChatColor.BrightRed);
            return;
        }

        // Stations refuse some tool types (item Data3).
        var station = map.Tiles[x, y].Data1;
        var tool = _content.Items[itemNum].Data3;
        var refused = station switch
        {
            1 or 5 => tool is 6 or 11,
            2 => tool is 5 or 11,
            3 or 4 => tool is 5 or 6 or 11,
            _ => false,
        };
        if (refused)
        {
            _packets.PlayerMsg(session, "You cannot craft at this station.", ChatColor.BrightRed);
            return;
        }

        session.CraftSlotA = slot;
        session.CraftSlotB = -1;

        // VB6 GetItemToTileRecipe: tile recipes for this item at this station, plus any tile recipe needing the
        // dragged item as its tool (at any station).
        var recipes = new List<int>();
        var item = _content.Items[itemNum];
        for (var i = 1; i < _content.Recipes.Length && i <= GameConstants.MaxRecipes; i++)
        {
            var r = _content.Recipes[i];
            if (r.TileRecipe == 0)
            {
                continue;
            }

            if ((r.ItemId == itemNum && r.Type == station)
                || (r.ToolRequired > 0 && item.Data3 == r.ToolRequired && item.Type is >= (byte)ItemType.Weapon and <= (byte)ItemType.Ring))
            {
                recipes.Add(i);
            }
        }

        if (recipes.Count > 0)
        {
            SendPossibleRecipes(session, recipes);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Crafting
    // ---------------------------------------------------------------------------------------------

    private void HandleSelectRecipe(ClientSession session, PacketReader reader)
    {
        var recipe = reader.ReadInt32();
        var count = reader.ReadInt32();
        if (!reader.HasFailed && session.IsPlaying)
        {
            Craft(session, recipe, session.CraftSlotA, session.CraftSlotB, count);
        }
    }

    /// <summary>
    /// VB6 <c>Not Recipe.TileRecipe And SecondItem &gt; 0</c>. <c>Not</c> on a Byte is bitwise, so this is true for
    /// every TileRecipe value except 255: tile recipes (TileRecipe = 1) with a second item need and use it too.
    /// </summary>
    private static bool NeedsSecondItem(RecipeDefinition r) => r.TileRecipe != 255 && r.SecondItem > 0;

    /// <summary>VB6 <c>DoRecipeLogic</c>: makes the recipe <paramref name="count"/> times (0 or -1: as often as possible).</summary>
    public bool Craft(ClientSession session, int recipeIndex, int slotA, int slotB, int count)
    {
        if (session.Character is not { } c || Recipe(recipeIndex) is not { } r
            || slotA is < 1 or > GameConstants.MaxPlayerInventory || slotB is < -1 or > GameConstants.MaxPlayerInventory || count is < -1 or > MaxCount)
        {
            return false;
        }

        if (!CanUseRecipe(session, r, showMessages: true))
        {
            return false;
        }

        var product = ItemName(r.ResultItem);
        if (ItemCount(session, r.ItemId) < r.ItemCount)
        {
            _packets.BattleMsg(session, $"You need {r.ItemCount} {ItemName(r.ItemId)} to craft a {product}.", ChatColor.Red);
            return false;
        }

        if (NeedsSecondItem(r) && ItemCount(session, r.SecondItem) < 1)
        {
            _packets.BattleMsg(session, $"You need one {ItemName(r.SecondItem)} to craft a {product}.", ChatColor.Red);
            return false;
        }

        if (!HasInventorySpaceFor(session, r))
        {
            _packets.BattleMsg(session, _inventory.IsStackable(r.ResultItem)
                ? $"You need a free inventory slot to craft a {product}."
                : $"You need {r.ResultCount} free inventory spaces to craft a {product}.", ChatColor.Red);
            return false;
        }

        if (r.ToolRequired > 0 && !HasTool(session, r.ToolRequired))
        {
            var tool = r.ToolRequired < ToolNames.Length ? ToolNames[r.ToolRequired] : ToolNames[0];
            _packets.BattleMsg(session, $"You need a {tool} to create a {product}.", ChatColor.Red);
            return false;
        }

        var skill = SkillOf(r);
        if (skill is { } s && r.Type != 5 && c.Stats[(int)s] < r.LevelReq)
        {
            _packets.BattleMsg(session, $"You do not meet the {s} requirement to do this.", ChatColor.Red);
            return false;
        }

        int firstSlot, secondSlot;
        if (c.Inventory[slotA].ItemNum == r.ItemId)
        {
            (firstSlot, secondSlot) = (slotA, slotB);
        }
        else
        {
            (firstSlot, secondSlot) = (slotB, slotA);
        }

        var made = 0;
        while (true)
        {
            TakeItems(session, r.ItemId, r.ItemCount, firstSlot);
            if (NeedsSecondItem(r))
            {
                TakeItems(session, r.SecondItem, 1, secondSlot);
            }

            GiveProduct(session, r.ResultItem, r.ResultCount);

            // Slayer (type 5) recipes give no experience, as in VB6.
            if (skill is { } exp && r.Type != 5)
            {
                _progression.GiveExperience(session, exp, r.Exp);
            }

            ItemCrafted?.Invoke(session, r.ResultItem);

            made++;
            if ((count > 0 && made >= count) || !CanDoRecipe(session, recipeIndex) || !HasInventorySpaceFor(session, r))
            {
                break;
            }
        }

        return true;
    }

    private static Stat? SkillOf(RecipeDefinition r) => r.Type switch
    {
        1 => Stat.Crafting,
        2 => Stat.Alchemy,
        3 => Stat.Cooking,
        4 => Stat.Smithing,
        5 => Stat.Slayer,
        _ => null,
    };

    /// <summary>VB6 <c>CanDoRecipe</c>: whether the recipe can be made right now (no messages).</summary>
    private bool CanDoRecipe(ClientSession session, int recipeIndex)
    {
        if (session.Character is null || Recipe(recipeIndex) is not { } r || !CanUseRecipe(session, r, showMessages: false))
        {
            return false;
        }

        return ItemCount(session, r.ItemId) >= r.ItemCount
            && (!NeedsSecondItem(r) || ItemCount(session, r.SecondItem) >= 1)
            && (r.ToolRequired <= 0 || HasTool(session, r.ToolRequired));
    }

    /// <summary>VB6 <c>CanPlayerUseRecipe</c>: the skill level, and a craft tile within 3 tiles.</summary>
    private bool CanUseRecipe(ClientSession session, RecipeDefinition r, bool showMessages)
    {
        var c = session.Character!;
        if (r.LevelReq > 0 && SkillOf(r) is { } skill && _stats.Stat(session, skill) < r.LevelReq)
        {
            if (showMessages)
            {
                var verb = r.Type switch { 1 => "craft", 2 => "brew", 3 => "cook", 4 => "smelt", _ => "create" };

                // VB6 Str$() puts a space before positive numbers.
                _packets.BattleMsg(session, $"You need at least {skill} level  {r.LevelReq} to {verb} this item!", ChatColor.BrightRed);
            }

            return false;
        }

        // Like VB6, the last column and row of the map are not searched.
        var map = _content.Maps[c.Map];
        for (var x = c.X - 3; x <= c.X + 3; x++)
        {
            if (x < 0 || x >= map.MaxX)
            {
                continue;
            }

            for (var y = c.Y - 3; y <= c.Y + 3; y++)
            {
                if (y >= 0 && y < map.MaxY && map.Tiles[x, y].Type == (byte)TileType.Craft)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private string ItemName(int itemNum)
    {
        if (!_inventory.IsValidItem(itemNum))
        {
            return itemNum.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        var name = _content.Items[itemNum].Name;
        return name.Length == 0 ? itemNum.ToString(System.Globalization.CultureInfo.InvariantCulture) : VbString.Trim(name);
    }

    /// <summary>VB6 <c>GetPlayerItemCount</c> (modCrafting): stack values, or one per slot.</summary>
    private int ItemCount(ClientSession session, int itemNum)
    {
        if (!_inventory.IsValidItem(itemNum))
        {
            return 0;
        }

        var stackable = _inventory.IsStackable(itemNum);
        return session.Character!.Inventory.Skip(1).Where(s => s.ItemNum == itemNum).Sum(s => stackable ? s.Value : 1);
    }

    /// <summary>VB6 <c>HasTool</c>: any carried or worn item whose Data3 is the tool type.</summary>
    private bool HasTool(ClientSession session, int tool)
    {
        var c = session.Character!;
        return c.Inventory.Skip(1).Any(s => _inventory.IsValidItem(s.ItemNum) && _content.Items[s.ItemNum].Data3 == tool)
            || c.Equipment.Skip(1).Take(GameConstants.EquipmentCount).Any(e => _inventory.IsValidItem(e) && _content.Items[e].Data3 == tool);
    }

    /// <summary>
    /// VB6 <c>HasInventorySpaceFor</c>: free slots, counting slots of a non-stackable first ingredient as free; a
    /// stackable product only needs its existing stack or one slot. VB6 also compared inventory slot numbers with
    /// item numbers in two places (counting unrelated slots as free, so ingredients were taken and the product lost);
    /// those two checks are left out.
    /// </summary>
    private bool HasInventorySpaceFor(ClientSession session, RecipeDefinition r)
    {
        if (!_inventory.IsValidItem(r.ItemId) || r.ItemCount is < 1 or > MaxCount || r.SecondItem < 0 || r.SecondItem > GameConstants.MaxItems
            || !_inventory.IsValidItem(r.ResultItem) || r.ResultCount is < 1 or > MaxCount)
        {
            return false;
        }

        var stackableProduct = _inventory.IsStackable(r.ResultItem);
        var free = 0;
        foreach (var slot in session.Character!.Inventory.Skip(1))
        {
            if (slot.ItemNum == 0 || (slot.ItemNum == r.ItemId && _content.Items[r.ItemId].Stackable != 1))
            {
                free++;
            }
            else if (slot.ItemNum == r.ResultItem && stackableProduct)
            {
                return true;
            }
        }

        return (stackableProduct ? 1 : r.ResultCount) <= free;
    }

    /// <summary>VB6 <c>TakePlayerCraftingItems</c>: from the dragged slot first, then the rest of the inventory.</summary>
    private void TakeItems(ClientSession session, int itemNum, int count, int startSlot)
    {
        var inv = session.Character!.Inventory;
        var stackable = _inventory.IsStackable(itemNum);
        var taken = 0;
        if (startSlot is >= 1 and <= GameConstants.MaxPlayerInventory && inv[startSlot].ItemNum == itemNum)
        {
            if (stackable && inv[startSlot].Value > count)
            {
                taken = count;
                inv[startSlot].Value -= count;
            }
            else
            {
                taken = stackable ? inv[startSlot].Value : 1;
                inv[startSlot].ItemNum = 0;
                inv[startSlot].Value = 0;
            }

            _packets.InventoryUpdate(session, startSlot);
        }

        for (var i = 1; i <= GameConstants.MaxPlayerInventory && taken < count; i++)
        {
            if (inv[i].ItemNum != itemNum)
            {
                continue;
            }

            if (stackable && inv[i].Value > count - taken)
            {
                inv[i].Value -= count - taken;
                taken = count;
            }
            else
            {
                taken += stackable ? inv[i].Value : 1;
                inv[i].ItemNum = 0;
                inv[i].Value = 0;
            }

            _packets.InventoryUpdate(session, i);
        }
    }

    /// <summary>
    /// VB6 <c>GivePlayerCraftingItems</c>: a stackable product is added to its stack (or a free slot); a
    /// non-stackable product gives one item whatever the recipe's count.
    /// </summary>
    private void GiveProduct(ClientSession session, int itemNum, int count)
    {
        var inv = session.Character!.Inventory;
        if (_inventory.IsStackable(itemNum))
        {
            for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
            {
                if (inv[i].ItemNum == itemNum && (long)inv[i].Value + count <= int.MaxValue)
                {
                    inv[i].Value += count;
                    _packets.InventoryUpdate(session, i);
                    return;
                }
            }
        }

        for (var i = 1; i <= GameConstants.MaxPlayerInventory; i++)
        {
            if (inv[i].ItemNum == 0)
            {
                inv[i].ItemNum = itemNum;
                inv[i].Value = _inventory.IsStackable(itemNum) ? count : 1;
                _packets.InventoryUpdate(session, i);
                return;
            }
        }
    }
}
