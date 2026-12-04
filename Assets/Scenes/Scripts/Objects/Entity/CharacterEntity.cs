using System;
using UnityEngine;

public interface IDamageable
{
    string EntityName { get; }
    float CurrentHealth { get; }
    float MaxHealth { get; }
    bool IsDead { get; }
    Transform TargetTransform { get; }

    void TakeDamage(float rawDamage, GameObject attacker = null);
}

[Serializable]
public class CharacterLoadout
{
    [Header("Equipped Gear")]
    public WeaponItemData weapon;
    public ArmorItemData helmet;
    public ArmorItemData chestplate;
    public ArmorItemData leggings;

    [Header("Base Stats (without items)")]
    [SerializeField] private float baseFlatDefense = 0f;
    [SerializeField] private float baseUnarmedDamage = 4f;

    // Підрахунок сумарного плоского захисту
    public float GetTotalFlatDefense()
    {
        float total = baseFlatDefense;

        if (helmet != null && helmet.armorSlotType == ArmorSlotType.Head)
            total += helmet.defenseCoefficient;

        if (chestplate != null && chestplate.armorSlotType == ArmorSlotType.Chest)
            total += chestplate.defenseCoefficient;

        if (leggings != null && leggings.armorSlotType == ArmorSlotType.Legs)
            total += leggings.defenseCoefficient;

        return Mathf.Max(0f, total);
    }

    // Підрахунок сумарного відсоткового поглинання шкоди (до 85%)
    public float GetTotalDamageReductionPercent()
    {
        float percent = 0f;

        if (helmet != null && helmet.armorSlotType == ArmorSlotType.Head)
            percent += helmet.damageReductionPercent;

        if (chestplate != null && chestplate.armorSlotType == ArmorSlotType.Chest)
            percent += chestplate.damageReductionPercent;

        if (leggings != null && leggings.armorSlotType == ArmorSlotType.Legs)
            percent += leggings.damageReductionPercent;

        return Mathf.Clamp(percent, 0f, 0.85f);
    }

    // Шкода зброї в руках
    public float GetAttackDamage()
    {
        return weapon != null ? weapon.GetFinalDamage() : baseUnarmedDamage;
    }
}

public abstract class CharacterEntity : MonoBehaviour, IDamageable
{
    [Header("Identity")]
    [SerializeField] protected string entityName = "Character";

    [Header("Health")]
    [SerializeField] protected float maxHealth = 100f;
    public float CurrentHealth { get; protected set; }
    public float MaxHealth => maxHealth;
    public bool IsDead => CurrentHealth <= 0f;

    [Header("Stamina")]
    [SerializeField] protected float maxStamina = 100f;
    [SerializeField] protected float staminaRegenPerSecond = 8f;
    public float CurrentStamina { get; protected set; }
    public float MaxStamina => maxStamina;

    [Header("Mana (Optional)")]
    [SerializeField] protected bool useMana = false;
    [SerializeField] protected float maxMana = 50f;
    [SerializeField] protected float manaRegenPerSecond = 4f;
    public bool HasMana => useMana;
    public float CurrentMana { get; protected set; }
    public float MaxMana => maxMana;

    [Header("Loadout")]
    [SerializeField] protected CharacterLoadout loadout = new CharacterLoadout();

    [Header("Damage & Death Audio")]
    [SerializeField] protected AudioSource entityAudioSource;
    [SerializeField] protected AudioClip[] hurtSounds;
    [SerializeField] protected AudioClip[] deathSounds;
    [Range(0f, 1f)][SerializeField] protected float hurtVolume = 1f;
    [SerializeField] protected Vector2 hurtPitchRange = new Vector2(0.92f, 1.08f);
    [SerializeField] protected float soundMaxDistance = 12f;

    public string EntityName => entityName;
    public Transform TargetTransform => transform;
    public CharacterLoadout Loadout => loadout;

    public event Action<float, float> OnHealthChanged;
    public event Action<float, float> OnStaminaChanged;
    public event Action<float, float> OnManaChanged;
    public event Action<float, GameObject> OnDamaged;
    public event Action OnDied;

    protected virtual void Awake()
    {
        CurrentHealth = maxHealth;
        CurrentStamina = maxStamina;
        CurrentMana = useMana ? maxMana : 0f;
        SetupEntityAudioSource();
    }

    private void SetupEntityAudioSource()
    {
        if (entityAudioSource == null)
            entityAudioSource = GetComponent<AudioSource>();

        if (entityAudioSource == null && ((hurtSounds != null && hurtSounds.Length > 0) || (deathSounds != null && deathSounds.Length > 0)))
            entityAudioSource = gameObject.AddComponent<AudioSource>();

        if (entityAudioSource != null)
        {
            entityAudioSource.playOnAwake = false;
            entityAudioSource.spatialBlend = 1f;
            entityAudioSource.rolloffMode = AudioRolloffMode.Linear;
            entityAudioSource.minDistance = 1.5f;
            entityAudioSource.maxDistance = soundMaxDistance;
        }
    }

    protected virtual void Update()
    {
        if (IsDead) return;

        RegenerateStamina(Time.deltaTime);
        if (useMana)
        {
            RegenerateMana(Time.deltaTime);
        }
    }

    public bool TrySpendStamina(float amount)
    {
        if (CurrentStamina < amount) return false;

        CurrentStamina = Mathf.Max(0f, CurrentStamina - amount);
        OnStaminaChanged?.Invoke(CurrentStamina, maxStamina);
        return true;
    }

    public void RegenerateStamina(float deltaTime)
    {
        if (CurrentStamina >= maxStamina) return;

        CurrentStamina = Mathf.Min(maxStamina, CurrentStamina + staminaRegenPerSecond * deltaTime);
        OnStaminaChanged?.Invoke(CurrentStamina, maxStamina);
    }

    public bool TrySpendMana(float amount)
    {
        if (!useMana || CurrentMana < amount) return false;

        CurrentMana = Mathf.Max(0f, CurrentMana - amount);
        OnManaChanged?.Invoke(CurrentMana, maxMana);
        return true;
    }

    public void RegenerateMana(float deltaTime)
    {
        if (!useMana || CurrentMana >= maxMana) return;

        CurrentMana = Mathf.Min(maxMana, CurrentMana + manaRegenPerSecond * deltaTime);
        OnManaChanged?.Invoke(CurrentMana, maxMana);
    }

    // Розрахунок шкоди з урахуванням defenseCoefficient і damageReductionPercent
    public virtual void TakeDamage(float rawDamage, GameObject attacker = null)
    {
        if (IsDead || rawDamage <= 0f) return;

        float flatDefense = loadout != null ? loadout.GetTotalFlatDefense() : 0f;
        float reductionPercent = loadout != null ? loadout.GetTotalDamageReductionPercent() : 0f;

        float afterReduction = rawDamage * (1f - reductionPercent);
        float finalDamage = Mathf.Max(1f, afterReduction - flatDefense);

        CurrentHealth = Mathf.Max(0f, CurrentHealth - finalDamage);
        OnHealthChanged?.Invoke(CurrentHealth, maxHealth);
        OnDamaged?.Invoke(finalDamage, attacker);

        if (CurrentHealth <= 0f)
        {
            PlayRandomClip(deathSounds != null && deathSounds.Length > 0 ? deathSounds : hurtSounds);
            HandleDeath();
        }
        else
        {
            PlayRandomClip(hurtSounds);
        }
    }

    protected void PlayRandomClip(AudioClip[] clips)
    {
        if (clips == null || clips.Length == 0) return;

        if (entityAudioSource == null)
            SetupEntityAudioSource();

        if (entityAudioSource == null) return;

        AudioClip chosenClip = clips[UnityEngine.Random.Range(0, clips.Length)];
        if (chosenClip == null) return;

        entityAudioSource.pitch = UnityEngine.Random.Range(hurtPitchRange.x, hurtPitchRange.y);
        entityAudioSource.PlayOneShot(chosenClip, hurtVolume);
    }

    protected virtual void HandleDeath()
    {
        OnDied?.Invoke();
    }

    protected void NotifyHealthChanged(float current, float max) => OnHealthChanged?.Invoke(current, max);
    protected void NotifyStaminaChanged(float current, float max) => OnStaminaChanged?.Invoke(current, max);
}