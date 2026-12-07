using UnityEngine;
using UnityEngine.UI;

public class PlayerPreviewUI : MonoBehaviour
{
    [SerializeField] private Image previewImage;
    [SerializeField] private SpriteRenderer targetPlayerRenderer;
    [SerializeField] private bool syncFlipX = true;

    private RectTransform previewRect;
    private Vector3 initialScale = Vector3.one;

    private void Awake()
    {
        if (previewImage == null)
            previewImage = GetComponent<Image>();

        if (previewImage != null)
        {
            previewImage.preserveAspect = true;
            previewImage.raycastTarget = false;
            previewRect = previewImage.rectTransform;
            initialScale = previewRect.localScale;
        }
    }

    private void OnEnable()
    {
        ResolvePlayerRenderer();
        SyncPreview();
    }

    private void LateUpdate()
    {
        SyncPreview();
    }

    private void ResolvePlayerRenderer()
    {
        if (targetPlayerRenderer != null) return;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            targetPlayerRenderer = player.GetComponent<SpriteRenderer>();
            if (targetPlayerRenderer == null)
                targetPlayerRenderer = player.GetComponentInChildren<SpriteRenderer>();
        }
    }

    private void SyncPreview()
    {
        if (previewImage == null) return;

        if (targetPlayerRenderer == null)
        {
            ResolvePlayerRenderer();
            if (targetPlayerRenderer == null)
            {
                previewImage.enabled = false;
                return;
            }
        }

        Sprite currentSprite = targetPlayerRenderer.sprite;
        if (currentSprite == null)
        {
            previewImage.enabled = false;
            return;
        }

        previewImage.enabled = true;
        previewImage.sprite = currentSprite;
        previewImage.color = targetPlayerRenderer.color;

        if (syncFlipX && previewRect != null)
        {
            float signX = targetPlayerRenderer.flipX ? -1f : 1f;
            previewRect.localScale = new Vector3(Mathf.Abs(initialScale.x) * signX, initialScale.y, initialScale.z);
        }
    }
}