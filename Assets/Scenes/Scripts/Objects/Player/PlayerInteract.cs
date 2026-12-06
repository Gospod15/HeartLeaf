using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerInteractor : MonoBehaviour
{
    [Header("Interaction Settings")]
    [SerializeField] private float interactionRadius = 2.0f;
    [SerializeField] private LayerMask worldItemsLayer;
    [SerializeField] private LayerMask interactablesLayer;
    [Tooltip("Слои для длительных действий (кусты на слое органики, станки, костры и т.д.)")]
    [SerializeField] private LayerMask timedInteractablesLayer;
    [SerializeField] private bool allowHoldLeftMouseForTimed = true;

    [Header("System References")]
    [SerializeField] private PlantPlantsScript plantSystem;
    [SerializeField] private Camera mainCamera;

    private PlayerStats playerStats;
    private ItemData equippedItem;
    private ITimedInteractable activeTimedInteractable;

    public bool IsPerformingTimedAction =>
        activeTimedInteractable != null && activeTimedInteractable.BlocksPlayerMovement;

    private void Awake()
    {
        if (plantSystem == null) plantSystem = FindFirstObjectByType<PlantPlantsScript>();
        if (mainCamera == null) mainCamera = Camera.main;
        playerStats = GetComponent<PlayerStats>();
    }

    public void SetEquippedItem(ItemData item)
    {
        equippedItem = item;
    }

    private void Update()
    {
        if ((playerStats != null && playerStats.IsDead) ||
            (UIManager.Instance != null && UIManager.Instance.IsGameplayInputBlocked))
        {
            CancelTimedInteraction();
            if (NPCNameplateUI.Instance != null)
                NPCNameplateUI.Instance.Hide();
            return;
        }

        UpdateInteractableHighlight();

        if (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame)
        {
            TryInteract();
        }

        HandleTimedInteractions();
    }

    private void HandleTimedInteractions()
    {
        bool holdingE = Keyboard.current != null && Keyboard.current.eKey.isPressed;
        bool holdingLMB = allowHoldLeftMouseForTimed && Mouse.current != null && Mouse.current.leftButton.isPressed;

        if (!holdingE && !holdingLMB)
        {
            CancelTimedInteraction();
            return;
        }

        TimedInteractionContext context = new TimedInteractionContext
        {
            interactor = gameObject,
            playerStats = playerStats,
            inventory = InventoryManager.instance,
            equippedItem = equippedItem
        };

        ITimedInteractable target = FindClosestTimedInteractable(context, preferCursor: holdingLMB && !holdingE);
        if (target == null)
        {
            CancelTimedInteraction();
            return;
        }

        if (activeTimedInteractable != null && activeTimedInteractable != target)
        {
            activeTimedInteractable.CancelInteraction();
        }

        activeTimedInteractable = target;
        activeTimedInteractable.StartOrContinueInteraction(context, Time.deltaTime);
    }

    private void CancelTimedInteraction()
    {
        if (activeTimedInteractable != null)
        {
            activeTimedInteractable.CancelInteraction();
            activeTimedInteractable = null;
        }
    }

    private LayerMask GetTimedSearchMask()
    {
        int combined = interactablesLayer.value | timedInteractablesLayer.value;
        return combined != 0 ? combined : ~0;
    }

    private ITimedInteractable FindClosestTimedInteractable(TimedInteractionContext context, bool preferCursor)
    {
        int mask = GetTimedSearchMask();

        if (preferCursor && mainCamera != null && Mouse.current != null)
        {
            Vector2 screenPos = Mouse.current.position.ReadValue();
            Vector3 worldPos = mainCamera.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -mainCamera.transform.position.z));
            worldPos.z = 0f;

            Collider2D[] cursorHits = Physics2D.OverlapCircleAll(worldPos, 0.45f, mask);
            for (int i = 0; i < cursorHits.Length; i++)
            {
                if (cursorHits[i] == null) continue;
                ITimedInteractable timed = cursorHits[i].GetComponentInParent<ITimedInteractable>();
                if (timed != null && timed.CanInteract(context))
                {
                    float dist = Vector2.Distance(transform.position, ((MonoBehaviour)timed).transform.position);
                    if (dist <= timed.InteractionRange)
                        return timed;
                }
            }

            return null;
        }

        Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, interactionRadius, mask);
        ITimedInteractable best = null;
        float bestDistSqr = float.MaxValue;
        Vector2 origin = transform.position;

        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i] == null) continue;
            ITimedInteractable timed = hits[i].GetComponentInParent<ITimedInteractable>();
            if (timed == null || !timed.CanInteract(context)) continue;

            Vector3 targetPos = ((MonoBehaviour)timed).transform.position;
            float distSqr = ((Vector2)targetPos - origin).sqrMagnitude;
            if (distSqr <= timed.InteractionRange * timed.InteractionRange && distSqr < bestDistSqr)
            {
                bestDistSqr = distSqr;
                best = timed;
            }
        }

        return best;
    }

    private void UpdateInteractableHighlight()
    {
        if (NPCNameplateUI.Instance == null) return;

        IInteractable closest = FindClosestInteractable();
        if (closest is MonoBehaviour mb && mb.TryGetComponent(out NPCInteractable npc))
        {
            NPCNameplateUI.Instance.ShowForTarget(npc.transform, npc.DisplayName, true);
        }
        else
        {
            NPCNameplateUI.Instance.Hide();
        }
    }

    public bool TryOpenNearbyChest()
    {
        if (playerStats != null && playerStats.IsDead) return false;
        if (interactablesLayer.value == 0) return false;

        Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, interactionRadius, interactablesLayer);
        ChestStorage bestChest = null;
        float bestDistSqr = float.MaxValue;
        Vector2 origin = transform.position;

        foreach (var hit in hits)
        {
            if (!hit.TryGetComponent(out ChestStorage chest))
                chest = hit.GetComponentInParent<ChestStorage>();

            if (chest == null || !chest.CanInteract(gameObject))
                continue;

            float distSqr = ((Vector2)hit.transform.position - origin).sqrMagnitude;
            if (distSqr < bestDistSqr)
            {
                bestDistSqr = distSqr;
                bestChest = chest;
            }
        }

        if (bestChest != null)
        {
            bestChest.Interact(gameObject);
            return true;
        }

        return false;
    }

    private void TryInteract()
    {
        ItemInWorldManager closestItem = FindClosestWorldItem();
        if (closestItem != null)
        {
            closestItem.Pickup();
            return;
        }

        IInteractable closestInteractable = FindClosestInteractable();
        if (closestInteractable != null)
        {
            closestInteractable.Interact(gameObject);
            return;
        }

        if (plantSystem != null && plantSystem.TryHarvestPlant(transform.position))
        {
            return;
        }
    }

    private ItemInWorldManager FindClosestWorldItem()
    {
        if (worldItemsLayer.value == 0) return null;

        Collider2D[] itemHits = Physics2D.OverlapCircleAll(transform.position, interactionRadius, worldItemsLayer);
        ItemInWorldManager bestItem = null;
        float bestDistSqr = float.MaxValue;
        Vector2 origin = transform.position;

        foreach (var hit in itemHits)
        {
            if (!hit.TryGetComponent(out ItemInWorldManager itemInWorld))
                itemInWorld = hit.GetComponentInParent<ItemInWorldManager>();

            if (itemInWorld == null) continue;

            float distSqr = ((Vector2)hit.transform.position - origin).sqrMagnitude;
            if (distSqr < bestDistSqr)
            {
                bestDistSqr = distSqr;
                bestItem = itemInWorld;
            }
        }

        return bestItem;
    }

    private IInteractable FindClosestInteractable()
    {
        if (interactablesLayer.value == 0) return null;

        Collider2D[] interactableHits = Physics2D.OverlapCircleAll(transform.position, interactionRadius, interactablesLayer);
        IInteractable bestTarget = null;
        float bestDistSqr = float.MaxValue;
        Vector2 origin = transform.position;

        foreach (var hit in interactableHits)
        {
            if (!hit.TryGetComponent(out IInteractable interactable))
                interactable = hit.GetComponentInParent<IInteractable>();

            if (interactable == null || interactable is ChestStorage || !interactable.CanInteract(gameObject))
                continue;

            float distSqr = ((Vector2)hit.transform.position - origin).sqrMagnitude;
            if (distSqr < bestDistSqr)
            {
                bestDistSqr = distSqr;
                bestTarget = interactable;
            }
        }

        return bestTarget;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, interactionRadius);
    }
}