using System.Collections;
using UnityEngine;

[RequireComponent(typeof(BoxCollider2D))]
public class DoorController : MonoBehaviour, IInteractable
{
    [Header("Visuals")]
    [SerializeField] private SpriteRenderer doorRenderer;
    [SerializeField] private Sprite closedSprite;
    [SerializeField] private Sprite openSprite;

    [Header("Physics & Interaction Colliders")]
    [SerializeField] private BoxCollider2D interactionTrigger;
    [SerializeField] private BoxCollider2D blockingCollider;

    [Header("Safety Check")]
    [SerializeField] private LayerMask blockerCheckMask = ~0;

    [Header("NPC Navigation Points")]
    [Tooltip("Точка перед дверима з боку вулиці")]
    public Transform outsidePoint;
    [Tooltip("Точка всередині будинку одразу за дверима")]
    public Transform insidePoint;

    [Header("Door Durability & Breaching")]
    [SerializeField] private bool canBeBreached = true;
    [SerializeField] private float maxDoorHealth = 30f;
    [SerializeField] private float hitShakeDuration = 0.14f;
    [SerializeField] private float hitShakeStrength = 0.06f;

    [Header("State & Prompts")]
    [SerializeField] private bool startsOpen = false;
    [SerializeField] private string openPrompt = "Відчинити двері";
    [SerializeField] private string closePrompt = "Зачинити двері";
    [SerializeField] private string blockedPrompt = "Прохід зайнято";

    [Header("2D Distance Audio")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip openSound;
    [SerializeField] private AudioClip closeSound;
    [SerializeField] private AudioClip hitSound;
    [SerializeField] private AudioClip breakOpenSound;
    [SerializeField] private float minHearingDistance = 2f;
    [SerializeField] private float maxHearingDistance = 10f;
    [Range(0f, 1f)][SerializeField] private float doorSoundVolume = 1f;

    private bool isOpen;
    private float currentDoorHealth;
    private Vector3 initialLocalPos;
    private Coroutine delayedCloseCoroutine;
    private Coroutine shakeCoroutine;
    private Transform cachedPlayer;
    private readonly Collider2D[] overlapBuffer = new Collider2D[16];

    public bool IsOpen => isOpen;
    public Collider2D BlockingCollider => blockingCollider;

    public string InteractionPrompt
    {
        get
        {
            if (!isOpen) return openPrompt;
            return IsDoorwayBlocked() ? blockedPrompt : closePrompt;
        }
    }

    private void Awake()
    {
        if (doorRenderer == null)
            doorRenderer = GetComponent<SpriteRenderer>();

        initialLocalPos = doorRenderer != null ? doorRenderer.transform.localPosition : transform.localPosition;
        currentDoorHealth = maxDoorHealth;

        ConfigureAudioSource();
        ResolveColliders();
        SetState(startsOpen, playSound: false);
    }

    private void ConfigureAudioSource()
    {
        if (audioSource == null)
            audioSource = GetComponent<AudioSource>();

        if (audioSource == null)
            audioSource = gameObject.AddComponent<AudioSource>();

        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;
    }

    private void PlayDoorSound(AudioClip clip)
    {
        if (clip == null) return;

        if (audioSource == null)
            ConfigureAudioSource();

        if (cachedPlayer == null)
        {
            GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
            if (playerObj != null) cachedPlayer = playerObj.transform;
        }

        Vector2 listenerPos = cachedPlayer != null
            ? (Vector2)cachedPlayer.position
            : (Camera.main != null ? (Vector2)Camera.main.transform.position : (Vector2)transform.position);

        float dist = Vector2.Distance((Vector2)transform.position, listenerPos);
        if (dist > maxHearingDistance) return;

        float fadeRange = Mathf.Max(0.01f, maxHearingDistance - minHearingDistance);
        float volumeFactor = 1f - Mathf.Clamp01((dist - minHearingDistance) / fadeRange);
        float finalVolume = doorSoundVolume * volumeFactor;

        if (finalVolume > 0.01f)
            audioSource.PlayOneShot(clip, finalVolume);
    }

    private void ResolveColliders()
    {
        if (interactionTrigger != null && blockingCollider != null) return;

        BoxCollider2D[] colliders = GetComponents<BoxCollider2D>();
        foreach (var col in colliders)
        {
            if (col.isTrigger && interactionTrigger == null)
                interactionTrigger = col;
            else if (!col.isTrigger && blockingCollider == null)
                blockingCollider = col;
        }
    }

#if UNITY_EDITOR
    private void Reset()
    {
        doorRenderer = GetComponent<SpriteRenderer>();

        BoxCollider2D[] colliders = GetComponents<BoxCollider2D>();
        if (colliders.Length == 0)
            interactionTrigger = gameObject.AddComponent<BoxCollider2D>();
        else
            interactionTrigger = colliders[0];

        interactionTrigger.isTrigger = true;

        if (colliders.Length < 2)
            blockingCollider = gameObject.AddComponent<BoxCollider2D>();
        else
            blockingCollider = colliders[1];

        blockingCollider.isTrigger = false;
    }
#endif

    public bool CanInteract(GameObject interactor)
    {
        if (isOpen && IsDoorwayBlocked())
            return false;

        return true;
    }

    public void Interact(GameObject interactor)
    {
        Toggle();
    }

    public void Toggle()
    {
        if (isOpen && IsDoorwayBlocked())
            return;

        SetState(!isOpen, playSound: true);
    }

    public void SetState(bool open, bool playSound = false)
    {
        if (delayedCloseCoroutine != null)
        {
            StopCoroutine(delayedCloseCoroutine);
            delayedCloseCoroutine = null;
        }

        if (!open && isActiveAndEnabled && IsDoorwayBlocked())
        {
            delayedCloseCoroutine = StartCoroutine(WaitAndCloseRoutine(playSound));
            return;
        }

        ApplyDoorState(open, playSound);
    }

    public void TakeDoorDamage(float damage, GameObject attacker = null)
    {
        if (isOpen || !canBeBreached || damage <= 0f) return;

        currentDoorHealth -= damage;

        if (shakeCoroutine != null)
            StopCoroutine(shakeCoroutine);
        shakeCoroutine = StartCoroutine(HitShakeRoutine());

        if (currentDoorHealth <= 0f)
        {
            currentDoorHealth = maxDoorHealth;
            PlayDoorSound(breakOpenSound);
            SetState(true, playSound: breakOpenSound == null);
            return;
        }

        PlayDoorSound(hitSound);
    }

    private IEnumerator HitShakeRoutine()
    {
        Transform target = doorRenderer != null ? doorRenderer.transform : transform;
        float elapsed = 0f;

        while (elapsed < hitShakeDuration)
        {
            elapsed += Time.deltaTime;
            Vector2 offset = Random.insideUnitCircle * hitShakeStrength;
            target.localPosition = initialLocalPos + (Vector3)offset;
            yield return null;
        }

        target.localPosition = initialLocalPos;
        shakeCoroutine = null;
    }

    private IEnumerator WaitAndCloseRoutine(bool playSound)
    {
        while (IsDoorwayBlocked())
        {
            yield return new WaitForSeconds(0.1f);
        }

        delayedCloseCoroutine = null;
        ApplyDoorState(false, playSound);
    }

    private void ApplyDoorState(bool open, bool playSound)
    {
        isOpen = open;

        // Коли гравець зачиняє двері, відновлюємо їх запас міцності
        if (!isOpen)
            currentDoorHealth = maxDoorHealth;

        if (doorRenderer != null)
            doorRenderer.sprite = isOpen ? openSprite : closedSprite;

        if (interactionTrigger != null)
        {
            interactionTrigger.isTrigger = true;
            interactionTrigger.enabled = true;
        }

        if (blockingCollider != null)
        {
            blockingCollider.isTrigger = false;
            blockingCollider.enabled = !isOpen;
        }

        if (playSound)
        {
            AudioClip clip = isOpen ? openSound : closeSound;
            PlayDoorSound(clip);
        }
    }

    public bool IsDoorwayBlocked()
    {
        if (blockingCollider == null) return false;

        Vector2 worldCenter = blockingCollider.transform.TransformPoint(blockingCollider.offset);
        Vector2 lossyScale = blockingCollider.transform.lossyScale;
        Vector2 worldSize = new Vector2(
            Mathf.Abs(blockingCollider.size.x * lossyScale.x) + 0.08f,
            Mathf.Abs(blockingCollider.size.y * lossyScale.y) + 0.08f
        );
        float angle = blockingCollider.transform.eulerAngles.z;

        ContactFilter2D filter = new ContactFilter2D();
        filter.useTriggers = false;
        filter.SetLayerMask(blockerCheckMask);

        int count = Physics2D.OverlapBox(worldCenter, worldSize, angle, filter, overlapBuffer);
        for (int i = 0; i < count; i++)
        {
            Collider2D col = overlapBuffer[i];
            if (col == null) continue;
            if (col.transform == transform || col.transform.IsChildOf(transform)) continue;

            if (col.CompareTag("Player") ||
                col.GetComponentInParent<NpcMovement>() != null ||
                col.GetComponentInParent<MonsterAI>() != null)
            {
                return true;
            }
        }

        return false;
    }
}