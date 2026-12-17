using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>
/// Recipes and crafting (VB6 client <c>modCrafting</c>). The recipe editor's senders (<c>SendRequestEditRecipes</c>,
/// <c>SendSaveRecipe</c>) belong to the DevSuite and are not ported here: the game client's copy of
/// <c>SendSaveRecipe</c> lacked the revision that both servers read, so it never worked from the game client.
/// </summary>
public sealed class CraftingFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>The recipe amounts the selector offers (VB6 <c>POSSIBLE_AMOUNTS</c>; -1 means as many as possible).</summary>
    public static IReadOnlyList<int> PossibleAmounts { get; } = [1, 5, 10, -1];

    /// <summary>
    /// The server offers recipes to choose from (VB6 <c>HandlePossibleRecipes</c>: shows the recipe selector, or hides
    /// it when the list is empty). Choose with <see cref="SendSelectRecipe"/>.
    /// </summary>
    public event Action<IReadOnlyList<PossibleRecipe>>? RecipesOffered;

    /// <summary>A recipe definition arrived (UpdateRecipe); VB6 saved it to <c>data files\recipes</c> here.</summary>
    public event Action<int>? RecipeUpdated;

    private ItemState Items => State.Items;

    public override void Register()
    {
        // Recipes have their own wire layout rather than the raw VB6 record, but are cached like the other content
        // (VB6 SaveRecipe), so the server sends them only when their revision changes.
        ContentRecords.LoadCachedFileLayout(Client, DataRevision.Recipe, Items.Recipes);
        for (var i = 1; i < Items.Recipes.Length; i++)
        {
            Items.HasRecipe[i] = Items.Recipes[i].Name.Trim('\0', ' ').Length > 0;
        }

        Handle(ServerPacket.UpdateRecipe, HandleUpdateRecipe);
        Handle(ServerPacket.PossibleRecipes, HandlePossibleRecipes);
    }

    // ---- Senders ----

    /// <summary>Asks for one recipe's definition (VB6 <c>SendRequestRecipe</c>).</summary>
    public void SendRequestRecipe(int recipe)
    {
        if (recipe is < 1 or > MaxRecipes)
        {
            return;
        }

        var p = Packet(ClientPacket.RequestRecipe, 8);
        p.WriteInt32(recipe);
        Send(p);
    }

    /// <summary>Asks for every recipe definition (VB6 <c>SendRequestRecipes</c>).</summary>
    public void SendRequestRecipes()
    {
        var p = Packet(ClientPacket.RequestRecipes, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>Crafts a recipe from the selector <paramref name="count"/> times (VB6 <c>SendSelectRecipe</c>; -1 = as many as possible).</summary>
    public void SendSelectRecipe(int recipe, int count = 1)
    {
        Items.PossibleRecipes = [];
        var p = Packet(ClientPacket.SelectRecipe, 12);
        p.WriteInt32(recipe);
        p.WriteInt32(count);
        Send(p);
    }

    /// <summary>
    /// Drags an inventory item onto a map tile, e.g. a crafting station (VB6 <c>SendDragItemTile</c>). Like VB6,
    /// nothing is sent while a bank or shop is open or for an empty slot.
    /// </summary>
    public void SendDragItemTile(int inventorySlot, int x, int y)
    {
        if (State.Economy.InBank || State.Economy.InShop > 0 || inventorySlot is < 1 or > MaxPlayerInventory
            || Items.Item(Items.Inventory[inventorySlot].ItemNum) is null)
        {
            return;
        }

        var p = Packet(ClientPacket.DragItemTile, 16);
        p.WriteInt32(inventorySlot);
        p.WriteInt32(x);
        p.WriteInt32(y);
        Send(p);
    }

    // ---- Handlers ----

    /// <summary>VB6 didn't range-check the recipe number.</summary>
    private void HandleUpdateRecipe(PacketReader r)
    {
        var index = r.ReadInt32();
        var recipe = new RecipeDefinition
        {
            Name = r.ReadString(),
            Type = (byte)r.ReadInt32(),
            ItemId = r.ReadInt32(),
            ItemCount = r.ReadInt32(),
            TileRecipe = r.ReadByte(),
            SecondItem = r.ReadInt32(),
            ResultItem = r.ReadInt32(),
            ResultCount = r.ReadInt32(),
            ToolRequired = r.ReadInt32(),
            Exp = r.ReadInt32(),
            LevelReq = r.ReadInt32(),
        };
        if (index is < 1 or > MaxRecipes || r.HasFailed)
        {
            return;
        }

        Items.Recipes[index] = recipe;
        Items.HasRecipe[index] = true;
        ContentRecords.SaveFileLayout(Client, DataRevision.Recipe, index, recipe);
        RecipeUpdated?.Invoke(index);
    }

    private void HandlePossibleRecipes(PacketReader r)
    {
        var count = r.ReadInt32();
        var offered = new List<PossibleRecipe>();
        if (count > 0 && count <= r.Remaining / 5)
        {
            for (var i = 0; i < count; i++)
            {
                var recipe = r.ReadInt32();
                offered.Add(new PossibleRecipe(recipe, r.ReadByte() != 0));

                // VB6 asked for recipes it hadn't been told about yet.
                if (recipe is >= 1 and <= MaxRecipes && !Items.HasRecipe[recipe])
                {
                    SendRequestRecipe(recipe);
                }
            }
        }

        Items.PossibleRecipes = offered;
        RecipesOffered?.Invoke(offered);
    }
}
