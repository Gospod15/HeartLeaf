using UnityEngine;

public struct TimedInteractionContext
{
    public GameObject interactor;
    public PlayerStats playerStats;
    public InventoryManager inventory;
    public ItemData equippedItem;
}

public interface ITimedInteractable
{
    float InteractionRange { get; }
    bool BlocksPlayerMovement { get; }
    bool CanInteract(TimedInteractionContext context);
    void StartOrContinueInteraction(TimedInteractionContext context, float deltaTime);
    void CancelInteraction();
}

public abstract class TimedInteractableBase : MonoBehaviour, ITimedInteractable
{
    [Header("Base Timed Interaction")]
    [SerializeField] protected float interactionRange = 1.85f;
    [SerializeField] protected Vector3 progressBarOffset = new Vector3(0f, 0.85f, 0f);
    [SerializeField] protected bool blockPlayerMovement = true;
    [SerializeField] protected bool resetProgressOnCancel = false;

    [Header("Audio")]
    [Tooltip("Звук, який грає під час обробки (шелест куща, стукіт станка тощо)")]
    [SerializeField] protected AudioClip workingLoopClip;
    [Range(0f, 1f)][SerializeField] protected float workingLoopVolume = 0.7f;
    [Tooltip("Звук при успішному завершенні дії")]
    [SerializeField] protected AudioClip completedClip;
    [Range(0f, 1f)][SerializeField] protected float completedVolume = 0.9f;

    protected float currentProgressTime = 0f;
    protected bool isInteracting = false;
    private AudioSource loopAudioSource;

    public float InteractionRange => interactionRange;
    public bool BlocksPlayerMovement => blockPlayerMovement;

    protected abstract float GetRequiredDuration(TimedInteractionContext context);
    public abstract bool CanInteract(TimedInteractionContext context);
    protected abstract void OnInteractionCompleted(TimedInteractionContext context);

    public virtual void StartOrContinueInteraction(TimedInteractionContext context, float deltaTime)
    {
        if (!CanInteract(context))
        {
            CancelInteraction();
            return;
        }

        if (context.interactor != null)
        {
            float dist = Vector2.Distance(context.interactor.transform.position, transform.position);
            if (dist > interactionRange)
            {
                CancelInteraction();
                return;
            }
        }

        if (!isInteracting)
        {
            isInteracting = true;
            StartWorkingSound();
        }

        float duration = Mathf.Max(0.05f, GetRequiredDuration(context));
        currentProgressTime += deltaTime;

        float normalized = Mathf.Clamp01(currentProgressTime / duration);
        Transform anchorTarget = context.interactor != null ? context.interactor.transform : transform;
        ActionProgressBarUI.GetOrCreate().ShowProgress(anchorTarget, normalized, progressBarOffset);

        if (currentProgressTime >= duration)
        {
            currentProgressTime = 0f;
            isInteracting = false;
            StopWorkingSound();
            PlayCompletedSound();
            ActionProgressBarUI.GetOrCreate().Hide();
            OnInteractionCompleted(context);
        }
    }

    public virtual void CancelInteraction()
    {
        if (!isInteracting && currentProgressTime <= 0f) return;

        isInteracting = false;
        StopWorkingSound();

        if (resetProgressOnCancel)
            currentProgressTime = 0f;

        if (ActionProgressBarUI.Instance != null)
            ActionProgressBarUI.Instance.Hide();
    }

    private void StartWorkingSound()
    {
        if (workingLoopClip == null) return;

        if (loopAudioSource == null)
        {
            loopAudioSource = gameObject.AddComponent<AudioSource>();
            loopAudioSource.playOnAwake = false;
            loopAudioSource.loop = true;
            loopAudioSource.spatialBlend = 0f;
        }

        loopAudioSource.clip = workingLoopClip;
        loopAudioSource.volume = workingLoopVolume;
        if (!loopAudioSource.isPlaying)
            loopAudioSource.Play();
    }

    private void StopWorkingSound()
    {
        if (loopAudioSource != null && loopAudioSource.isPlaying)
            loopAudioSource.Stop();
    }

    protected void PlayCompletedSound()
    {
        if (completedClip == null) return;
        AudioSource.PlayClipAtPoint(completedClip, transform.position, completedVolume);
    }

    protected virtual void OnDisable()
    {
        CancelInteraction();
    }

    protected virtual void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.2f, 0.9f, 0.3f, 0.45f);
        Gizmos.DrawWireSphere(transform.position, interactionRange);
    }
}