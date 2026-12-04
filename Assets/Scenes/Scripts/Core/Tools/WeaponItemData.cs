using UnityEngine;

[CreateAssetMenu(fileName = "New Weapon", menuName = "Inventory/Weapons/Weapon")]
public class WeaponItemData : ToolItemData
{
    [Header("Weapon Stats")]
    public float baseDamage = 10f;
    public bool isSharp = true;
    public bool isRanged = false;
    public float hitRadius = 0.75f;
    public ItemData requiredAmmo;
    public LayerMask targetLayers = ~0;

    public float GetFinalDamage()
    {
        float multiplier = rarity switch
        {
            ItemRarity.Rare => 1.3f,
            ItemRarity.Epic => 1.7f,
            ItemRarity.Legendary => 2.3f,
            _ => 1.0f
        };
        return baseDamage * multiplier;
    }

    public override string GetTooltipStats()
    {
        string weaponType = isRanged ? "Ranged" : "Melee";
        return $"{weaponType}\nDamage: {GetFinalDamage():0.#}\nAttack Speed: {GetFinalSpeed():0.##}";
    }

    public override bool Use(ToolUseContext context)
    {
        if (isRanged && requiredAmmo != null)
        {
            if (context.inventory == null || !context.inventory.HasItem(requiredAmmo, 1))
                return false;

            context.inventory.RemoveItem(requiredAmmo, 1);
        }

        if (!isSharp && !isRanged)
            return false;

        GameObject attacker = context.playerStats != null ? context.playerStats.gameObject : null;
        float finalDamage = GetFinalDamage();

        Collider2D[] hits = Physics2D.OverlapCircleAll(context.targetWorldPos, hitRadius, targetLayers);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D col = hits[i];
            if (col == null) continue;
            if (attacker != null && (col.gameObject == attacker || col.transform.IsChildOf(attacker.transform)))
                continue;

            IDamageable target = col.GetComponentInParent<IDamageable>();
            if (target != null && !target.IsDead)
            {
                target.TakeDamage(finalDamage, attacker);
            }
        }

        return true;
    }
}