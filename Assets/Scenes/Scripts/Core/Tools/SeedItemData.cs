using UnityEngine;

[CreateAssetMenu(fileName = "New Seed", menuName = "Inventory/Farming/Seed")]
public class SeedItemData : ToolItemData
{
    public CropData cropToPlant;


    public override bool Use(ToolUseContext context)
    {
        if (context.plantSystem == null || context.inventory == null || cropToPlant == null)
            return false;

        bool planted = context.plantSystem.PlantCrop(cropToPlant, context.targetWorldPos, context.groundTilemap);
        if (planted)
        {
            if (HotbarController.instance != null)
            {
                int slotIdx = HotbarController.instance.SelectedRealSlotIndex;
                var slots = context.inventory.Slots;
                if (slotIdx >= 0 && slotIdx < slots.Count && slots[slotIdx].item == this)
                {
                    context.inventory.RemoveFromSlot(slotIdx, 1);
                    return true;
                }
            }

            context.inventory.RemoveItem(this, 1);
            return true;
        }
        return false;
    }
}