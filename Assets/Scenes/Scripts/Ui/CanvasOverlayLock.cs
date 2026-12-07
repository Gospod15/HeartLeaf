using UnityEngine;
using UnityEngine.UI;

[DefaultExecutionOrder(1000)]
[RequireComponent(typeof(Canvas))]
public class CanvasOverlayLock : MonoBehaviour
{
    [SerializeField] private Vector2 referenceResolution = new Vector2(960f, 540f);
    [SerializeField] private int sortingOrder = 10;

    private Canvas targetCanvas;
    private CanvasScaler targetScaler;

    private void Awake()
    {
        targetCanvas = GetComponent<Canvas>();
        targetScaler = GetComponent<CanvasScaler>();
        EnforceOverlay();
    }

    private void Start()
    {
        EnforceOverlay();
    }

    private void LateUpdate()
    {
        if (targetCanvas != null && targetCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            EnforceOverlay();
        }
    }

    private void EnforceOverlay()
    {
        if (targetCanvas != null)
        {
            targetCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            targetCanvas.sortingOrder = sortingOrder;
        }

        if (targetScaler != null)
        {
            targetScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            targetScaler.referenceResolution = referenceResolution;
            targetScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            targetScaler.matchWidthOrHeight = 0f;
        }
    }
}