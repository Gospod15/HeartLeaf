using UnityEngine;

public class NpcCombatant : CharacterEntity
{
    [Header("NPC References")]
    [SerializeField] private NpcMovement npcMovement;
    [SerializeField] private NPCInteractable npcInteractable;

    protected override void Awake()
    {
        base.Awake();

        if (npcMovement == null) npcMovement = GetComponent<NpcMovement>();
        if (npcInteractable == null) npcInteractable = GetComponent<NPCInteractable>();

        if (npcInteractable != null && !string.IsNullOrEmpty(npcInteractable.DisplayName))
            entityName = npcInteractable.DisplayName;
    }

    public override void TakeDamage(float rawDamage, GameObject attacker = null)
    {
        base.TakeDamage(rawDamage, attacker);

        if (!IsDead && EntityHealthBarUI.Instance != null)
            EntityHealthBarUI.Instance.ShowForTarget(this);
    }

    protected override void HandleDeath()
    {
        base.HandleDeath();

        if (EntityHealthBarUI.Instance != null)
            EntityHealthBarUI.Instance.HideIfTarget(this);

        if (npcMovement != null)
            npcMovement.SetNoAI(true);

        if (npcInteractable != null)
            npcInteractable.enabled = false;

        gameObject.SetActive(false);
    }
}