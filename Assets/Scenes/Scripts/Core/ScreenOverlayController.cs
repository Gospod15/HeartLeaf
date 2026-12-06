using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(SpriteRenderer))]
public class ScreenOverlayController : MonoBehaviour
{
    public static ScreenOverlayController Instance { get; private set; }

    [SerializeField] private int interiorSortingOrder = 1;
    [SerializeField] private int debuffSortingOrder = 25;

    [SerializeField] private Color interiorColor = Color.black;
    [SerializeField] private Color defaultDebuffColor = Color.black;

    [SerializeField] private float defaultFadeDuration = 0.25f;

    [SerializeField] private AudioSource[] exteriorAmbientSources;
    [Range(0f, 1f)][SerializeField] private float indoorExteriorVolumeMultiplier = 0f;

    [SerializeField] private LayerMask[] exteriorPropsLayers;
    [SerializeField] private LayerMask interactablePropsLayers;
    [SerializeField] private LayerMask interiorZoneLayer;
    [SerializeField] private string npcTag = "NPC";
    [SerializeField] private string enemyTag = "Enemy";
    [SerializeField] private Vector2 hideBoxSize = new Vector2(50f, 35f);
    [SerializeField] private float hideCheckInterval = 0.2f;

    private SpriteRenderer overlayRenderer;
    private Coroutine activeFadeCoroutine;
    private Coroutine debuffTimerCoroutine;
    private Coroutine exteriorAudioCoroutine;

    private int activeHousesCount = 0;
    public bool IsIndoors => activeHousesCount > 0;
    private float debuffTargetAlpha = 0f;
    private Color currentDebuffColor;
    private float hideCheckTimer = 0f;
    private int combinedExteriorMask = 0;

    private float[] initialExteriorVolumes;
    private readonly List<SpriteRenderer> hiddenRenderers = new List<SpriteRenderer>();

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        overlayRenderer = GetComponent<SpriteRenderer>();
        currentDebuffColor = defaultDebuffColor;
        CacheExteriorAudioVolumes();
        RebuildExteriorLayerMask();
        ApplyImmediate(interiorColor, 0f, interiorSortingOrder);
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        RebuildExteriorLayerMask();
    }
#endif

    private void CacheExteriorAudioVolumes()
    {
        if (exteriorAmbientSources == null) return;

        initialExteriorVolumes = new float[exteriorAmbientSources.Length];
        for (int i = 0; i < exteriorAmbientSources.Length; i++)
        {
            if (exteriorAmbientSources[i] != null)
                initialExteriorVolumes[i] = exteriorAmbientSources[i].volume;
        }
    }

    private void RebuildExteriorLayerMask()
    {
        combinedExteriorMask = 0;
        if (exteriorPropsLayers == null) return;

        for (int i = 0; i < exteriorPropsLayers.Length; i++)
        {
            combinedExteriorMask |= exteriorPropsLayers[i].value;
        }
    }

    private void Update()
    {
        if (activeHousesCount <= 0) return;

        hideCheckTimer -= Time.deltaTime;
        if (hideCheckTimer <= 0f)
        {
            hideCheckTimer = hideCheckInterval;
            HidePropsInCameraView();
        }
    }

    public void EnterInterior(float fadeDuration = -1f)
    {
        float duration = fadeDuration < 0f ? defaultFadeDuration : fadeDuration;
        activeHousesCount++;
        if (activeHousesCount == 1)
        {
            SetExteriorPropsVisible(false);
            RefreshOverlayState(duration);
            FadeExteriorAmbient(indoorExteriorVolumeMultiplier, duration);
        }
    }

    public void ExitInterior(float fadeDuration = -1f)
    {
        float duration = fadeDuration < 0f ? defaultFadeDuration : fadeDuration;
        activeHousesCount = Mathf.Max(0, activeHousesCount - 1);
        if (activeHousesCount == 0)
        {
            SetExteriorPropsVisible(true);
            RefreshOverlayState(duration);
            FadeExteriorAmbient(1f, duration);
        }
    }

    private void FadeExteriorAmbient(float targetMultiplier, float duration)
    {
        if (exteriorAmbientSources == null || exteriorAmbientSources.Length == 0) return;

        if (initialExteriorVolumes == null || initialExteriorVolumes.Length != exteriorAmbientSources.Length)
            CacheExteriorAudioVolumes();

        if (exteriorAudioCoroutine != null)
            StopCoroutine(exteriorAudioCoroutine);

        exteriorAudioCoroutine = StartCoroutine(FadeExteriorAmbientRoutine(targetMultiplier, duration));
    }

    private IEnumerator FadeExteriorAmbientRoutine(float targetMultiplier, float duration)
    {
        float[] startVolumes = new float[exteriorAmbientSources.Length];
        for (int i = 0; i < exteriorAmbientSources.Length; i++)
        {
            AudioSource src = exteriorAmbientSources[i];
            if (src == null) continue;

            startVolumes[i] = src.volume;
            if (targetMultiplier > 0.001f && !src.isPlaying && src.clip != null)
                src.Play();
        }

        if (duration <= 0.001f)
        {
            ApplyExteriorAmbientImmediate(targetMultiplier);
            exteriorAudioCoroutine = null;
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            for (int i = 0; i < exteriorAmbientSources.Length; i++)
            {
                AudioSource src = exteriorAmbientSources[i];
                if (src == null) continue;

                float targetVol = initialExteriorVolumes[i] * targetMultiplier;
                src.volume = Mathf.Lerp(startVolumes[i], targetVol, t);
            }

            yield return null;
        }

        ApplyExteriorAmbientImmediate(targetMultiplier);
        exteriorAudioCoroutine = null;
    }

    private void ApplyExteriorAmbientImmediate(float targetMultiplier)
    {
        for (int i = 0; i < exteriorAmbientSources.Length; i++)
        {
            AudioSource src = exteriorAmbientSources[i];
            if (src == null) continue;

            float targetVol = initialExteriorVolumes[i] * targetMultiplier;
            src.volume = targetVol;

            if (targetVol <= 0.001f && src.isPlaying)
                src.Pause();
        }
    }

    public void ApplyTimedDebuff(float intensityAlpha, float duration, float fadeSpeed = 0.2f, Color? tint = null)
    {
        if (debuffTimerCoroutine != null)
            StopCoroutine(debuffTimerCoroutine);

        debuffTimerCoroutine = StartCoroutine(
            DebuffTimerRoutine(intensityAlpha, duration, fadeSpeed, tint ?? defaultDebuffColor)
        );
    }

    public void SetDebuff(float intensityAlpha, float fadeDuration = -1f, Color? tint = null)
    {
        if (debuffTimerCoroutine != null)
            StopCoroutine(debuffTimerCoroutine);
        debuffTimerCoroutine = null;

        debuffTargetAlpha = Mathf.Clamp01(intensityAlpha);
        currentDebuffColor = tint ?? defaultDebuffColor;
        RefreshOverlayState(fadeDuration < 0f ? defaultFadeDuration : fadeDuration);
    }

    public void ClearDebuff(float fadeDuration = -1f)
    {
        SetDebuff(0f, fadeDuration);
    }

    private IEnumerator DebuffTimerRoutine(float intensityAlpha, float duration, float fadeSpeed, Color tint)
    {
        debuffTargetAlpha = Mathf.Clamp01(intensityAlpha);
        currentDebuffColor = tint;
        RefreshOverlayState(fadeSpeed);

        yield return new WaitForSeconds(duration);

        debuffTargetAlpha = 0f;
        RefreshOverlayState(fadeSpeed);
        debuffTimerCoroutine = null;
    }

    private void RefreshOverlayState(float duration)
    {
        bool hasDebuff = debuffTargetAlpha > 0.001f;
        bool isInHouse = activeHousesCount > 0;

        Color targetColor;
        float targetAlpha;
        int targetOrder;

        if (hasDebuff)
        {
            targetColor = currentDebuffColor;
            targetAlpha = isInHouse ? Mathf.Max(debuffTargetAlpha, 0.85f) : debuffTargetAlpha;
            targetOrder = debuffSortingOrder;
        }
        else if (isInHouse)
        {
            targetColor = interiorColor;
            targetAlpha = interiorColor.a;
            targetOrder = interiorSortingOrder;
        }
        else
        {
            targetColor = interiorColor;
            targetAlpha = 0f;
            targetOrder = interiorSortingOrder;
        }

        if (activeFadeCoroutine != null)
            StopCoroutine(activeFadeCoroutine);

        activeFadeCoroutine = StartCoroutine(FadeToState(targetColor, targetAlpha, targetOrder, duration));
    }

    private IEnumerator FadeToState(Color targetColor, float targetAlpha, int targetOrder, float duration)
    {
        overlayRenderer.enabled = true;
        overlayRenderer.sortingOrder = targetOrder;

        Color startColor = overlayRenderer.color;
        float startAlpha = startColor.a;
        float elapsed = 0f;

        if (duration <= 0.001f)
        {
            ApplyImmediate(targetColor, targetAlpha, targetOrder);
            activeFadeCoroutine = null;
            yield break;
        }

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            Color c = Color.Lerp(startColor, targetColor, t);
            c.a = Mathf.Lerp(startAlpha, targetAlpha, t);
            overlayRenderer.color = c;

            yield return null;
        }

        ApplyImmediate(targetColor, targetAlpha, targetOrder);
        activeFadeCoroutine = null;
    }

    private void ApplyImmediate(Color color, float alpha, int order)
    {
        overlayRenderer.sortingOrder = order;
        color.a = alpha;
        overlayRenderer.color = color;
        overlayRenderer.enabled = alpha > 0.001f;
    }

    private void SetExteriorPropsVisible(bool visible)
    {
        if (!visible)
        {
            hiddenRenderers.Clear();
            HidePropsInCameraView();
        }
        else
        {
            foreach (var sr in hiddenRenderers)
            {
                if (sr != null)
                    sr.enabled = true;
            }
            hiddenRenderers.Clear();
        }
    }

    private void HideRenderersOnObject(Transform root)
    {
        if (root == null) return;

        SpriteRenderer[] renderers = root.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            SpriteRenderer sr = renderers[i];
            if (sr != null && sr.enabled)
            {
                sr.enabled = false;
                if (!hiddenRenderers.Contains(sr))
                    hiddenRenderers.Add(sr);
            }
        }
    }

    private void HidePropsInCameraView()
    {
        Vector2 center = transform.parent != null ? (Vector2)transform.parent.position : (Vector2)transform.position;

        if (combinedExteriorMask != 0)
        {
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, hideBoxSize, 0f, combinedExteriorMask);
            foreach (var hit in hits)
            {
                if (hit == null) continue;
                if (IsCharacterTagged(hit.transform)) continue;

                Transform targetRoot = hit.transform.parent != null && hit.transform.parent.GetComponent<WorldObject>() != null
                    ? hit.transform.parent
                    : hit.transform;

                HideRenderersOnObject(targetRoot);
            }
        }

        if (interactablePropsLayers.value != 0)
        {
            Collider2D[] interactHits = Physics2D.OverlapBoxAll(center, hideBoxSize, 0f, interactablePropsLayers);
            foreach (var hit in interactHits)
            {
                if (hit == null) continue;
                if (IsCharacterTagged(hit.transform)) continue;

                WorldObject worldObj = hit.GetComponentInParent<WorldObject>();
                Transform targetRoot = worldObj != null ? worldObj.transform : hit.transform;

                if (IsPointInsideAnyInterior(targetRoot.position))
                    continue;

                HideRenderersOnObject(targetRoot);
            }
        }

        UpdateTaggedEntitiesVisibility(npcTag, center);
        UpdateTaggedEntitiesVisibility(enemyTag, center);
    }

    private void UpdateTaggedEntitiesVisibility(string tagName, Vector2 center)
    {
        if (string.IsNullOrEmpty(tagName)) return;

        GameObject[] entities;
        try
        {
            entities = GameObject.FindGameObjectsWithTag(tagName);
        }
        catch
        {
            return;
        }

        Vector2 halfBox = hideBoxSize * 0.5f;

        for (int i = 0; i < entities.Length; i++)
        {
            GameObject entity = entities[i];
            if (entity == null) continue;

            Transform entityRoot = FindTaggedRoot(entity.transform, tagName);
            Collider2D col = entityRoot.GetComponent<Collider2D>();
            Vector2 pos = col != null ? (Vector2)col.bounds.center : (Vector2)entityRoot.position;

            if (Mathf.Abs(pos.x - center.x) > halfBox.x || Mathf.Abs(pos.y - center.y) > halfBox.y)
                continue;

            bool isIndoors = IsPointInsideAnyInterior(pos);

            SpriteRenderer[] renderers = entityRoot.GetComponentsInChildren<SpriteRenderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                SpriteRenderer sr = renderers[r];
                if (sr == null) continue;

                if (isIndoors)
                {
                    if (!sr.enabled && hiddenRenderers.Contains(sr))
                    {
                        sr.enabled = true;
                        hiddenRenderers.Remove(sr);
                    }
                }
                else if (sr.enabled)
                {
                    sr.enabled = false;
                    if (!hiddenRenderers.Contains(sr))
                        hiddenRenderers.Add(sr);
                }
            }
        }
    }

    private bool IsPointInsideAnyInterior(Vector2 point)
    {
        bool prevHitTriggers = Physics2D.queriesHitTriggers;
        Physics2D.queriesHitTriggers = true;

        try
        {
            if (interiorZoneLayer.value != 0 && Physics2D.OverlapPoint(point, interiorZoneLayer) != null)
                return true;

            Collider2D[] overlaps = Physics2D.OverlapPointAll(point);
            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider2D col = overlaps[i];
                if (col == null || !col.isTrigger) continue;

                string objName = col.gameObject.name.ToLowerInvariant();
                if (objName.Contains("interior") || objName.Contains("indoor") || objName.Contains("floor") || objName.Contains("house") || objName.Contains("room"))
                    return true;
            }

            return false;
        }
        finally
        {
            Physics2D.queriesHitTriggers = prevHitTriggers;
        }
    }

    private Transform FindTaggedRoot(Transform t, string tagName)
    {
        Transform current = t;
        Transform highestMatching = t;
        while (current != null)
        {
            if (HasTagIgnoreCase(current.gameObject, tagName))
                highestMatching = current;
            current = current.parent;
        }
        return highestMatching;
    }

    private bool IsCharacterTagged(Transform t)
    {
        Transform current = t;
        while (current != null)
        {
            if (HasTagIgnoreCase(current.gameObject, npcTag) || HasTagIgnoreCase(current.gameObject, enemyTag))
                return true;
            current = current.parent;
        }
        return false;
    }

    private bool HasTagIgnoreCase(GameObject obj, string targetTag)
    {
        if (obj == null || string.IsNullOrEmpty(targetTag)) return false;
        return string.Equals(obj.tag, targetTag, System.StringComparison.OrdinalIgnoreCase);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.black;
        Vector3 center = transform.parent != null ? transform.parent.position : transform.position;
        Gizmos.DrawWireCube(new Vector3(center.x, center.y, 0f), hideBoxSize);
    }
}