using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

[RequireComponent(typeof(CanvasGroup))]
public class PlayerDeathUI : MonoBehaviour
{
    [Header("Player & Respawn Settings")]
    [SerializeField] private PlayerStats playerStats;
    [Tooltip("Точка респавну гравця")]
    [SerializeField] private Transform respawnPoint;
    [SerializeField] private float respawnDelay = 5f;
    [SerializeField] private float screenFadeSpeed = 4f;

    [Header("UI Elements")]
    [SerializeField] private Image grayOverlayImage;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI timerText;

    private CanvasGroup canvasGroup;
    private Vector3 initialSpawnPosition;
    private Coroutine deathRoutine;
    private float targetAlpha = 0f;

    private void Awake()
    {
        canvasGroup = GetComponent<CanvasGroup>();
        canvasGroup.alpha = 0f;
        canvasGroup.blocksRaycasts = false;
        canvasGroup.interactable = false;

        if (playerStats == null)
            playerStats = FindFirstObjectByType<PlayerStats>();

        if (playerStats != null)
            initialSpawnPosition = playerStats.transform.position;
    }

    private void OnEnable()
    {
        if (playerStats == null)
            playerStats = FindFirstObjectByType<PlayerStats>();

        if (playerStats != null)
            playerStats.OnDied += HandlePlayerDied;
    }

    private void OnDisable()
    {
        if (playerStats != null)
            playerStats.OnDied -= HandlePlayerDied;
    }

    private void Update()
    {
        canvasGroup.alpha = Mathf.MoveTowards(canvasGroup.alpha, targetAlpha, screenFadeSpeed * Time.unscaledDeltaTime);
    }

    private void HandlePlayerDied()
    {
        if (deathRoutine != null)
            StopCoroutine(deathRoutine);

        deathRoutine = StartCoroutine(DeathAndRespawnRoutine());
    }

    private IEnumerator DeathAndRespawnRoutine()
    {
        targetAlpha = 1f;
        canvasGroup.blocksRaycasts = true;

        if (titleText != null)
            titleText.text = "You dead";

        float remaining = Mathf.Max(0.5f, respawnDelay);
        while (remaining > 0f)
        {
            if (timerText != null)
                timerText.text = $"Respawn in :{Mathf.CeilToInt(remaining)}";

            remaining -= Time.unscaledDeltaTime;
            yield return null;
        }

        RespawnPlayer();

        targetAlpha = 0f;
        canvasGroup.blocksRaycasts = false;
        deathRoutine = null;
    }

    private void RespawnPlayer()
    {
        if (playerStats == null) return;

        Vector3 targetPos = respawnPoint != null ? respawnPoint.position : initialSpawnPosition;

        if (playerStats.TryGetComponent(out Rigidbody2D rb))
        {
            rb.linearVelocity = Vector2.zero;
            rb.position = targetPos;
        }
        playerStats.transform.position = new Vector3(targetPos.x, targetPos.y, playerStats.transform.position.z);

        Camera cam = Camera.main;
        if (cam != null && cam.transform.parent != playerStats.transform)
        {
            cam.transform.position = new Vector3(targetPos.x, targetPos.y, cam.transform.position.z);
        }

        playerStats.RestoreStats(playerStats.MaxHealth, playerStats.MaxFeed, playerStats.MaxStamina);
    }
}