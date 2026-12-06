using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public struct ShapedCraftingIngredient
{
    [Range(0, 14)] public int slotIndex;
    public ItemData item;
    [Min(1)] public int amount;
}

[CreateAssetMenu(fileName = "New Recipe", menuName = "Inventory/Crafting Recipe")]
public class CraftingRecipe : ScriptableObject
{
    public bool isShapeless = false;

    public List<ShapedCraftingIngredient> ingredients = new List<ShapedCraftingIngredient>();

    public ItemData resultItem;
    [Min(1)] public int resultAmount = 1;
}