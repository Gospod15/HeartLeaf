// MonsterCombatant.cs
using UnityEngine;

public class MonsterCombatant : CharacterEntity
{
    [Header("Monster Combat")]
    [SerializeField] private float attackCooldown = 0.85f;
    [SerializeField] private float attackStaminaCost = 6f;
    [SerializeField] private bool destroyOnDeath = true;

    private float lastAttackTime = -99f;

    public float AttackCooldown => Mathf.Max(0.25f, attackCooldown);
    public bool CanAttack => !IsDead && Time.time >= lastAttackTime + AttackCooldown && CurrentStamina >= attackStaminaCost;

    protected override void Awake()
    {
        base.Awake();
        staminaRegenPerSecond = Mathf.Max(staminaRegenPerSecond, 15f);
    }

    public bool TryAttack(IDamageable target)
    {
        if (target == null || target.IsDead || !CanAttack) return false;
        if (!TrySpendStamina(attackStaminaCost)) return false;

        lastAttackTime = Time.time;
        float damage = loadout != null ? loadout.GetAttackDamage() : 4f;
        target.TakeDamage(damage, gameObject);
        return true;
    }

    public float ConsumeDoorHitCooldown()
    {
        lastAttackTime = Time.time;
        return loadout != null ? loadout.GetAttackDamage() : 4f;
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

        if (destroyOnDeath)
            Destroy(gameObject);
        else
            gameObject.SetActive(false);
    }
}