using UnityEngine;

public class ActionProgressBarUI : MonoBehaviour
{
    public static ActionProgressBarUI Instance { get; private set; }

    [Header("Scene SpriteRenderers")]
    [SerializeField] private SpriteRenderer backgroundRenderer;
    [SerializeField] private SpriteRenderer fillRenderer;

    [Header("Player Head Positioning")]
    [SerializeField] private bool followPlayer = true;
    [SerializeField] private Vector3 playerHeadOffset = new Vector3(0f, 1.1f, 0f);
    [SerializeField] private bool addTargetCustomOffset = false;

    [Header("Sorting")]
    [SerializeField] private string sortingLayerName = "Default";
    [SerializeField] private int sortingOrder = 100;

    private Transform followTarget;
    private Transform cachedPlayerTransform;
    private Vector3 currentOffset;
    private float initialFillScaleX;
    private float initialFillLocalX;
    private bool isVisible;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        InitializeBar();
        Hide();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public static ActionProgressBarUI GetOrCreate()
    {
        if (Instance != null) return Instance;

        GameObject go = new GameObject("ActionProgressBarUI");
        return go.AddComponent<ActionProgressBarUI>();
    }

    private void InitializeBar()
    {
        if (backgroundRenderer != null)
        {
            backgroundRenderer.sortingLayerName = sortingLayerName;
            backgroundRenderer.sortingOrder = sortingOrder;
        }

        if (fillRenderer != null)
        {
            fillRenderer.sortingLayerName = sortingLayerName;
            fillRenderer.sortingOrder = sortingOrder + 1;

            initialFillScaleX = fillRenderer.transform.localScale.x;
            initialFillLocalX = fillRenderer.transform.localPosition.x;
        }

        ResolvePlayerTransform();
    }

    private Transform ResolvePlayerTransform()
    {
        if (cachedPlayerTransform != null) return cachedPlayerTransform;

        PlayerMovement player = FindFirstObjectByType<PlayerMovement>();
        if (player != null)
            cachedPlayerTransform = player.transform;

        return cachedPlayerTransform;
    }

    private void LateUpdate()
    {
        if (!isVisible) return;

        if (followTarget != null)
        {
            Vector3 pos = followTarget.position + currentOffset;
            pos.z = 0f;
            transform.position = pos;
        }
    }

    public void ShowProgress(Transform target, float progress01, Vector3? customOffset = null)
    {
        if (followPlayer)
        {
            Transform playerTf = ResolvePlayerTransform();
            followTarget = playerTf != null ? playerTf : target;
            currentOffset = playerHeadOffset + (addTargetCustomOffset && customOffset.HasValue ? customOffset.Value : Vector3.zero);
        }
        else
        {
            followTarget = target;
            currentOffset = customOffset ?? playerHeadOffset;
        }

        if (followTarget != null)
        {
            Vector3 pos = followTarget.position + currentOffset;
            pos.z = 0f;
            transform.position = pos;
        }

        float clamped = Mathf.Clamp01(progress01);
        ApplyFill(clamped);
        SetVisible(true);
    }

    private void ApplyFill(float progress01)
    {
        if (fillRenderer == null) return;

        Transform fillTf = fillRenderer.transform;
        Vector3 scale = fillTf.localScale;
        scale.x = initialFillScaleX * progress01;
        fillTf.localScale = scale;

        float spriteWidth = fillRenderer.sprite != null ? fillRenderer.sprite.bounds.size.x : 1f;
        float offsetLeft = (initialFillScaleX - scale.x) * spriteWidth * 0.5f;

        Vector3 localPos = fillTf.localPosition;
        localPos.x = initialFillLocalX - offsetLeft;
        fillTf.localPosition = localPos;
    }

    public void Hide()
    {
        followTarget = null;
        ApplyFill(0f);
        SetVisible(false);
    }

    private void SetVisible(bool visible)
    {
        isVisible = visible;
        if (backgroundRenderer != null) backgroundRenderer.enabled = visible;
        if (fillRenderer != null) fillRenderer.enabled = visible;
    }
}