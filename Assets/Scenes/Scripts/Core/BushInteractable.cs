using UnityEngine;

public class BushInteractable : TimedInteractableBase
{
    private enum BushActionType
    {
        None,
        HarvestBerries,
        StripBark
    }

    [Header("Visuals")]
    [SerializeField] private SpriteRenderer bushRenderer;
    [SerializeField] private Sprite bushWithBerriesSprite;
    [SerializeField] private Sprite bushWithoutBerriesSprite;
    [SerializeField] private Sprite depletedBushSprite;

    [Header("Berries Settings")]
    [SerializeField] private bool hasBerries = false;
    [SerializeField] private ItemData berryItem;
    [SerializeField] private int berryAmount = 2;
    [SerializeField] private float berryHarvestTime = 1.5f;

    [Header("Bark / Bast (Лико) Settings")]
    [SerializeField] private ItemData barkItem;
    [Tooltip("Скільки разів можна зняти лико з цього куща")]
    [SerializeField] private int maxBarkHarvests = 2;
    [Tooltip("Скільки одиниць лика випадає за одне зрізання")]
    [SerializeField] private int barkAmountPerHarvest = 1;
    [SerializeField] private float barkHarvestTime = 2.2f;
    [SerializeField] private bool requireSharpToolForBark = true;

    [Header("After Depletion")]
    [Tooltip("Видаляти кущ зі світу, коли лико закінчиться")]
    [SerializeField] private bool destroyBushWhenDepleted = false;
    [Tooltip("Класти предмети одразу в інвентар чи викидати на землю")]
    [SerializeField] private bool addDirectlyToInventory = true;

    private int remainingBarkHarvests;
    private BushActionType activeAction = BushActionType.None;

    private void Awake()
    {
        if (bushRenderer == null)
            bushRenderer = GetComponentInChildren<SpriteRenderer>();

        remainingBarkHarvests = Mathf.Max(0, maxBarkHarvests);
        UpdateBushVisual();
    }

    private BushActionType ResolveAvailableAction(TimedInteractionContext context)
    {
        if (hasBerries && berryItem != null)
            return BushActionType.HarvestBerries;

        if (remainingBarkHarvests > 0 && barkItem != null)
        {
            if (!requireSharpToolForBark || IsEquippedItemSharp(context.equippedItem))
                return BushActionType.StripBark;
        }

        return BushActionType.None;
    }

    private bool IsEquippedItemSharp(ItemData item)
    {
        if (item == null) return false;
        if (item is WeaponItemData weapon)
            return weapon.isSharp;

        return false;
    }

    public override bool CanInteract(TimedInteractionContext context)
    {
        return ResolveAvailableAction(context) != BushActionType.None;
    }

    protected override float GetRequiredDuration(TimedInteractionContext context)
    {
        BushActionType action = ResolveAvailableAction(context);
        return action switch
        {
            BushActionType.HarvestBerries => berryHarvestTime,
            BushActionType.StripBark => barkHarvestTime,
            _ => 1f
        };
    }

    public override void StartOrContinueInteraction(TimedInteractionContext context, float deltaTime)
    {
        BushActionType nextAction = ResolveAvailableAction(context);

        if (nextAction != activeAction)
        {
            currentProgressTime = 0f;
            activeAction = nextAction;
        }

        base.StartOrContinueInteraction(context, deltaTime);
    }

    protected override void OnInteractionCompleted(TimedInteractionContext context)
    {
        BushActionType completedAction = activeAction;
        activeAction = BushActionType.None;

        if (completedAction == BushActionType.HarvestBerries)
        {
            GiveReward(context, berryItem, berryAmount);
            hasBerries = false;
            UpdateBushVisual();
            return;
        }

        if (completedAction == BushActionType.StripBark)
        {
            GiveReward(context, barkItem, barkAmountPerHarvest);
            remainingBarkHarvests = Mathf.Max(0, remainingBarkHarvests - 1);
            UpdateBushVisual();

            if (remainingBarkHarvests <= 0 && destroyBushWhenDepleted)
            {
                if (TryGetComponent(out WorldObject worldObj))
                    worldObj.DestroyWorldObject();
                else
                    Destroy(gameObject);
            }
        }
    }

    private void GiveReward(TimedInteractionContext context, ItemData item, int amount)
    {
        if (item == null || amount <= 0) return;

        int addedCount = 0;
        int remainingToDrop = amount;

        if (addDirectlyToInventory && context.inventory != null)
        {
            for (int i = 0; i < amount; i++)
            {
                if (context.inventory.AddItem(item, 1))
                {
                    addedCount++;
                    remainingToDrop--;
                }
                else
                {
                    break;
                }
            }
        }

        if (addedCount > 0 && LootUIText.Instance != null)
        {
            LootUIText.Instance.ShowLoot(item, addedCount);
        }

        for (int i = 0; i < remainingToDrop; i++)
        {
            Vector3 dropPos = transform.position + new Vector3(
                Random.Range(-0.35f, 0.35f),
                Random.Range(-0.25f, 0.25f),
                0f
            );
            ItemInWorldManager.SpawnDrop(item, dropPos, 1);
        }
    }

    private void UpdateBushVisual()
    {
        if (bushRenderer == null) return;

        if (hasBerries && bushWithBerriesSprite != null)
        {
            bushRenderer.sprite = bushWithBerriesSprite;
            return;
        }

        if (remainingBarkHarvests <= 0 && depletedBushSprite != null)
        {
            bushRenderer.sprite = depletedBushSprite;
            return;
        }

        if (bushWithoutBerriesSprite != null)
        {
            bushRenderer.sprite = bushWithoutBerriesSprite;
        }
    }
}