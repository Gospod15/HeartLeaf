using UnityEngine;

public class WorkstationInteractable : TimedInteractableBase
{
    [Header("Recipe Settings")]
    [SerializeField] private ItemData inputItem;
    [SerializeField] private int inputAmount = 1;
    [SerializeField] private ItemData outputItem;
    [SerializeField] private int outputAmount = 1;
    [SerializeField] private float processDuration = 3.0f;

    [Header("Optional Tool Requirement")]
    [SerializeField] private bool requireSharpTool = false;

    public override bool CanInteract(TimedInteractionContext context)
    {
        if (inputItem == null || outputItem == null || context.inventory == null)
            return false;

        if (requireSharpTool && !(context.equippedItem is WeaponItemData w && w.isSharp))
            return false;

        return context.inventory.HasItem(inputItem, inputAmount);
    }

    protected override float GetRequiredDuration(TimedInteractionContext context)
    {
        return processDuration;
    }

    protected override void OnInteractionCompleted(TimedInteractionContext context)
    {
        if (context.inventory == null || !context.inventory.HasItem(inputItem, inputAmount))
            return;

        context.inventory.RemoveItem(inputItem, inputAmount);

        if (!context.inventory.AddItem(outputItem, outputAmount))
        {
            for (int i = 0; i < outputAmount; i++)
                ItemInWorldManager.SpawnDrop(outputItem, transform.position, 1);
        }
    }
}