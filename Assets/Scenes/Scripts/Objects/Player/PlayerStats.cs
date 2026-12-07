using System;
using UnityEngine;

public class PlayerStats : CharacterEntity
{
    [Header("Hunger & Saturation")]
    [SerializeField] private float maxFeed = 100f;
    [SerializeField] private float maxSaturation = 50f;
    [SerializeField] private float feedDrainPerSecond = 0.35f;
    [SerializeField] private float saturationDrainPerSecond = 0.25f;
    [SerializeField] private float starvationDamagePerSecond = 1f;

    [Header("Health Regeneration")]
    [SerializeField] private float baseHealthRegenPerSecond = 0.5f;
    [SerializeField] private float saturationRegenMultiplier = 2.5f;
    [SerializeField] private float minFeedForHealing = 20f;
    [SerializeField] private float hungerCostPerHpHealed = 0.35f;

    public float CurrentFeed { get; private set; }
    public float MaxFeed => maxFeed;
    public float CurrentSaturation { get; private set; }
    public float MaxSaturation => maxSaturation;

    public bool IsStarving => CurrentFeed <= 0f;
    public bool CanEat => !IsDead && CurrentFeed < maxFeed;

    public float RegenCoefficient => CurrentSaturation > 0f
        ? Mathf.Lerp(1f, saturationRegenMultiplier, Mathf.Clamp01(CurrentSaturation / maxSaturation))
        : 1f;

    public event Action<float, float> OnFeedChanged;
    public event Action<float, float> OnSaturationChanged;

    private bool isRestoredFromSave = false;

    protected override void Awake()
    {
        if (!isRestoredFromSave)
        {
            base.Awake();
            CurrentFeed = maxFeed;
            CurrentSaturation = 0f;
        }
    }

    private void Start()
    {
        NotifyAll();
    }

    protected override void Update()
    {
        if (IsDead) return;

        if (useMana)
            RegenerateMana(Time.deltaTime);

        HandleHungerAndSaturation();
        HandleHealthRegeneration();
    }

    private void HandleHungerAndSaturation()
    {
        if (CurrentSaturation > 0f)
        {
            CurrentSaturation = Mathf.Max(0f, CurrentSaturation - saturationDrainPerSecond * Time.deltaTime);
            OnSaturationChanged?.Invoke(CurrentSaturation, maxSaturation);
            return;
        }

        if (CurrentFeed > 0f)
        {
            CurrentFeed = Mathf.Max(0f, CurrentFeed - feedDrainPerSecond * Time.deltaTime);
            OnFeedChanged?.Invoke(CurrentFeed, maxFeed);
        }
        else
        {
            TakeDirectDamage(starvationDamagePerSecond * Time.deltaTime);
        }
    }

    private void HandleHealthRegeneration()
    {
        if (CurrentHealth >= maxHealth) return;

        // 1. Якщо є насичення — швидка регенерація за рахунок насичення
        if (CurrentSaturation > 0f)
        {
            float healAmount = baseHealthRegenPerSecond * RegenCoefficient * Time.deltaTime;
            CurrentHealth = Mathf.Min(maxHealth, CurrentHealth + healAmount);
            NotifyHealthChanged(CurrentHealth, maxHealth);
            return;
        }

        // 2. Якщо насичення 0, але є запас голоду — повільно лікуємось за рахунок голоду
        if (CurrentFeed > minFeedForHealing)
        {
            float maxPossibleHeal = maxHealth - CurrentHealth;
            float healAmount = Mathf.Min(maxPossibleHeal, baseHealthRegenPerSecond * Time.deltaTime);

            float feedNeeded = healAmount * hungerCostPerHpHealed;
            float availableFeed = CurrentFeed - minFeedForHealing;

            if (feedNeeded > availableFeed)
            {
                feedNeeded = availableFeed;
                healAmount = feedNeeded / hungerCostPerHpHealed;
            }

            if (healAmount > 0f)
            {
                CurrentHealth = Mathf.Min(maxHealth, CurrentHealth + healAmount);
                CurrentFeed = Mathf.Max(minFeedForHealing, CurrentFeed - feedNeeded);

                NotifyHealthChanged(CurrentHealth, maxHealth);
                OnFeedChanged?.Invoke(CurrentFeed, maxFeed);
            }
        }
    }

    public void RegenerateStamina(float multiplier = 1f)
    {
        base.RegenerateStamina(Time.deltaTime * multiplier * RegenCoefficient);
    }

    public bool Eat(float amount)
    {
        if (IsDead || amount <= 0f) return false;
        if (CurrentFeed >= maxFeed) return false;

        float totalAfterEat = CurrentFeed + amount;
        if (totalAfterEat > maxFeed)
        {
            float overflow = totalAfterEat - maxFeed;
            CurrentFeed = maxFeed;
            CurrentSaturation = Mathf.Min(maxSaturation, CurrentSaturation + overflow);
        }
        else
        {
            CurrentFeed = totalAfterEat;
        }

        OnFeedChanged?.Invoke(CurrentFeed, maxFeed);
        OnSaturationChanged?.Invoke(CurrentSaturation, maxSaturation);
        return true;
    }

    public void TakeDamage(float damage)
    {
        TakeDamage(damage, null);
    }

    public void TakeDirectDamage(float damage)
    {
        if (IsDead || damage <= 0f) return;

        CurrentHealth = Mathf.Max(0f, CurrentHealth - damage);
        NotifyHealthChanged(CurrentHealth, maxHealth);

        if (CurrentHealth <= 0f)
        {
            HandleDeath();
        }
    }

    public void RestoreStats(float health, float feed, float stamina)
    {
        isRestoredFromSave = true;

        float safeHealth = health <= 0f ? maxHealth : health;
        CurrentHealth = Mathf.Clamp(safeHealth, 1f, maxHealth);
        CurrentFeed = Mathf.Clamp(feed, 0f, maxFeed);
        CurrentSaturation = 0f;
        CurrentStamina = Mathf.Clamp(stamina, 0f, maxStamina);

        if (TryGetComponent(out PlayerMovement movement))
        {
            movement.ReviveMovement();
        }

        NotifyAll();
    }

    private void NotifyAll()
    {
        NotifyHealthChanged(CurrentHealth, maxHealth);
        OnFeedChanged?.Invoke(CurrentFeed, maxFeed);
        OnSaturationChanged?.Invoke(CurrentSaturation, maxSaturation);
        NotifyStaminaChanged(CurrentStamina, maxStamina);
    }
}