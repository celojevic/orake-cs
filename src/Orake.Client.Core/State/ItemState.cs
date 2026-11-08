using Orake.Common.Game;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.State;

/// <summary>
/// Item content and what we carry: VB6 <c>Item()</c>, <c>Shop()</c>, <c>Recipe()</c>, <c>PlayerInv()</c>,
/// <c>Player().RandInv</c>/<c>RandEq</c>/<c>Equipment</c>, <c>MapItem()</c> and <c>Player().EventOpen</c>.
/// Arrays are 1-based like the VB6 ones.
/// </summary>
public sealed class ItemState
{
    /// <summary>Item definitions (VB6 <c>Item()</c>), filled by UpdateItem.</summary>
    public ItemDefinition[] Definitions { get; } = OneBased<ItemDefinition>(MaxItems);

    /// <summary>Shop definitions (VB6 <c>Shop()</c>), filled by UpdateShop.</summary>
    public ShopDefinition[] Shops { get; } = OneBased<ShopDefinition>(MaxShops);

    /// <summary>Recipe definitions (VB6 <c>Recipe()</c>), filled by UpdateRecipe. VB6 <c>ClearRecipe</c> starts the result count at 1.</summary>
    public RecipeDefinition[] Recipes { get; } = NewRecipes();

    /// <summary>Which recipes the server has described (VB6 <c>HasRecipeInformation</c>).</summary>
    public bool[] HasRecipe { get; } = new bool[MaxRecipes + 1];

    /// <summary>Our inventory (VB6 <c>PlayerInv()</c>).</summary>
    public InventorySlot[] Inventory { get; } = OneBased<InventorySlot>(MaxPlayerInventory);

    /// <summary>Random-roll stats of our inventory items (VB6 <c>Player(MyIndex).RandInv</c>).</summary>
    public RandomItemStats[] RandomInventory { get; } = OneBased<RandomItemStats>(MaxPlayerInventory);

    /// <summary>Worn item numbers, [player slot, equipment slot] (VB6 <c>Player().Equipment</c>); others' come from MapWornEq.</summary>
    public int[,] Equipment { get; } = new int[MaxPlayers + 1, EquipmentCount + 1];

    /// <summary>Random-roll stats of our worn items (VB6 <c>Player(MyIndex).RandEq</c>).</summary>
    public RandomItemStats[] RandomEquipment { get; } = OneBased<RandomItemStats>(EquipmentCount);

    /// <summary>Items lying on the current map (VB6 <c>MapItem()</c>); cleared on map change.</summary>
    public ClientMapItem[] MapItems { get; } = OneBased<ClientMapItem>(MaxMapItems);

    /// <summary>Opened map keys/doors per event (VB6 <c>Player(MyIndex).EventOpen</c>), set by MapKey.</summary>
    public byte[] EventOpen { get; } = new byte[MaxEvents + 1];

    /// <summary>The recipe choice the server offered (VB6 <c>PossibleRecipes</c>/<c>CanDoPossibleRecipes</c>); empty when none.</summary>
    public IReadOnlyList<PossibleRecipe> PossibleRecipes { get; set; } = [];

    /// <summary>A worn item of a player (VB6 <c>GetPlayerEquipment</c>); 0 when out of range.</summary>
    public int EquipmentOf(int playerIndex, EquipmentSlot slot) =>
        playerIndex is >= 1 and <= MaxPlayers ? Equipment[playerIndex, (int)slot] : 0;

    /// <summary>The definition of an item number, or null when out of range.</summary>
    public ItemDefinition? Item(int itemNum) => itemNum is >= 1 and <= MaxItems ? Definitions[itemNum] : null;

    /// <summary>VB6 <c>ClearMapItems</c>.</summary>
    public void ClearMapItems()
    {
        for (var i = 1; i < MapItems.Length; i++)
        {
            MapItems[i] = new ClientMapItem();
        }
    }

    private static RecipeDefinition[] NewRecipes()
    {
        var recipes = OneBased<RecipeDefinition>(MaxRecipes);
        foreach (var r in recipes)
        {
            r.ResultCount = 1;
        }

        return recipes;
    }
}

/// <summary>An item on the map (VB6 client <c>MapItemRec</c>). <see cref="PlayerName"/> is who may pick it up for now.</summary>
public sealed class ClientMapItem
{
    public string PlayerName = string.Empty;
    public int Num;
    public int Value;
    public int X;
    public int Y;

    public bool IsEmpty => Num == 0;
}

/// <summary>One entry of the recipe selector: the recipe and whether we can make it now.</summary>
public readonly record struct PossibleRecipe(int Recipe, bool CanMake);
