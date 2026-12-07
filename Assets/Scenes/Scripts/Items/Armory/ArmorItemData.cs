using UnityEngine;

public enum ArmorSlotType
{
    Head,
    Chest,
    Legs
}

[CreateAssetMenu(fileName = "New Armor", menuName = "Inventory/Armor Item")]
public class ArmorItemData : ItemData
{
    public ArmorSlotType armorSlotType = ArmorSlotType.Chest;

    public int maxDurability = 100;

    public float defenseCoefficient = 5f;

    [Range(0f, 1f)]
    public float damageReductionPercent = 0.15f;

    private void OnEnable()
    {
        itemType = ItemType.Armor;
        isStackable = false;
        maxStackSize = 1;
    }

    public override string GetTooltipStats()
    {
        return $"Slot: {armorSlotType}\nDefense: +{defenseCoefficient} ({Mathf.RoundToInt(damageReductionPercent * 100)}%)\nDurability: {maxDurability}";
    }
}