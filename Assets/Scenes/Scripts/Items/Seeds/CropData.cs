using UnityEngine;
using UnityEngine.Tilemaps;

[CreateAssetMenu(fileName = "New Crop", menuName = "Inventory/Farming/Crop Data")]
public class CropData : ScriptableObject
{
    public string cropId;
    public TileBase[] growthStages;
    public float totalGrowthSeconds = 10f;
    public float wateredSpeedMultiplier = 1.5f;

    public ItemData harvestProduct;
    public int minProductDrop = 1;
    public int maxProductDrop = 3;

    public ItemData seedItem;
    public int minSeedDrop = 1;
    public int maxSeedDrop = 2;

    public string CropKey => !string.IsNullOrEmpty(cropId) ? cropId : name;
    public TileBase MatureTile => (growthStages != null && growthStages.Length > 0) ? growthStages[growthStages.Length - 1] : null;
}