using UnityEngine;
using UnityEngine.UI;
using TMPro;

[RequireComponent(typeof(CanvasGroup))]
public class EntityHealthBarUI : MonoBehaviour
{
    public static EntityHealthBarUI Instance { get; private set; }

    [Header("UI Elements")]
    [SerializeField] private RectTransform barRootRect;
    [Tooltip("RectTransform красной полоски, которая будет сжиматься к центру по ширине")]
    [SerializeField] private RectTransform healthFillRect;
    [Tooltip("Текст поверх полоски хелфбара (остаток HP)")]
    [SerializeField] private TextMeshProUGUI healthText;

    [Header("Text Format")]
    [SerializeField] private bool showPercentage = false; // false = "75 / 100", true = "75%"

    [Header("Anchoring & Animation")]
    [Tooltip("Смещение выше головы (сделай чуть выше, чем у NPCNameplateUI, чтобы не перекрывали друг друга)")]
    [SerializeField] private Vector3 worldOffset = new Vector3(0f, 0.65f, 0f);
    [SerializeField] private float fadeSpeed = 10f;
    [SerializeField] private float fillSmoothSpeed = 12f;
    [SerializeField] private float visibleDurationAfterHit = 4f;

    private CanvasGroup canvasGroup;
    private Camera mainCamera;
    private IDamageable currentTarget;

    private float targetHeadOffsetY = 1f;
    private float hideTimer = 0f;
    private float targetAlpha = 0f;

    private float fullFillWidth;
    private float currentFillRatio = 1f;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        canvasGroup = GetComponent<CanvasGroup>();
        if (barRootRect == null)
            barRootRect = GetComponent<RectTransform>();

        if (healthFillRect != null)
        {
            // Фиксируем Pivot в центр (0.5, 0.5), чтобы ширина сжималась симметрично к центру
            healthFillRect.pivot = new Vector2(0.5f, 0.5f);
            fullFillWidth = healthFillRect.rect.width > 0f ? healthFillRect.rect.width : healthFillRect.sizeDelta.x;
        }

        mainCamera = Camera.main;
        canvasGroup.alpha = 0f;
        canvasGroup.blocksRaycasts = false;
    }

    private void Update()
    {
        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive)
        {
            targetAlpha = 0f;
            return;
        }

        if (hideTimer > 0f)
        {
            hideTimer -= Time.unscaledDeltaTime;
            if (hideTimer <= 0f)
            {
                targetAlpha = 0f;
            }
        }
    }

    private void LateUpdate()
    {
        canvasGroup.alpha = Mathf.MoveTowards(canvasGroup.alpha, targetAlpha, fadeSpeed * Time.unscaledDeltaTime);

        if (currentTarget != null && !currentTarget.IsDead && currentTarget.TargetTransform != null && canvasGroup.alpha > 0.001f)
        {
            if (mainCamera == null) mainCamera = Camera.main;

            Vector3 headPos = currentTarget.TargetTransform.position + new Vector3(worldOffset.x, targetHeadOffsetY + worldOffset.y, worldOffset.z);
            barRootRect.position = mainCamera.WorldToScreenPoint(headPos);

            AnimateFillToCenter();
        }
    }

    public void ShowForTarget(IDamageable target, float duration = -1f)
    {
        if (target == null || target.IsDead || target.TargetTransform == null)
        {
            Hide();
            return;
        }

        bool isNewTarget = currentTarget != target;
        currentTarget = target;
        hideTimer = duration > 0f ? duration : visibleDurationAfterHit;
        targetAlpha = 1f;

        SpriteRenderer sr = target.TargetTransform.GetComponentInChildren<SpriteRenderer>();
        targetHeadOffsetY = sr != null ? (sr.bounds.max.y - target.TargetTransform.position.y) : 1.0f;

        float targetRatio = GetHealthRatio();
        if (isNewTarget)
        {
            currentFillRatio = targetRatio;
            ApplyWidthToCenter(currentFillRatio);
        }

        UpdateHealthText();
    }

    public void HideIfTarget(IDamageable target)
    {
        if (currentTarget == target)
            Hide();
    }

    public void Hide()
    {
        targetAlpha = 0f;
        hideTimer = 0f;
        currentTarget = null;
    }

    private void AnimateFillToCenter()
    {
        float targetRatio = GetHealthRatio();
        currentFillRatio = Mathf.MoveTowards(currentFillRatio, targetRatio, fillSmoothSpeed * Time.unscaledDeltaTime);
        ApplyWidthToCenter(currentFillRatio);
        UpdateHealthText();
    }

    private void ApplyWidthToCenter(float ratio)
    {
        if (healthFillRect == null) return;

        // Уменьшаем ширину, а при Pivot = (0.5, 0.5) края плавно сползаются к центру
        Vector2 size = healthFillRect.sizeDelta;
        size.x = fullFillWidth * Mathf.Clamp01(ratio);
        healthFillRect.sizeDelta = size;
    }

    private void UpdateHealthText()
    {
        if (healthText == null || currentTarget == null) return;

        if (showPercentage)
        {
            int percent = Mathf.CeilToInt(GetHealthRatio() * 100f);
            healthText.text = $"{percent}%";
        }
        else
        {
            int cur = Mathf.CeilToInt(currentTarget.CurrentHealth);
            int max = Mathf.CeilToInt(currentTarget.MaxHealth);
            healthText.text = $"{cur} / {max}";
        }
    }

    private float GetHealthRatio()
    {
        if (currentTarget == null || currentTarget.MaxHealth <= 0f) return 0f;
        return Mathf.Clamp01(currentTarget.CurrentHealth / currentTarget.MaxHealth);
    }
}