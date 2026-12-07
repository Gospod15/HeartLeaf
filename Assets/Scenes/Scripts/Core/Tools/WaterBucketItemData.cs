using System.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;

[CreateAssetMenu(fileName = "Water Bucket", menuName = "Inventory/Farming/Water Bucket")]
public class WaterBucketItemData : TerrainToolItemData
{
    public EmptyBucketItemData emptyBucketItem;
    public TileBase wetDirtTile;
    public TileBase[] dryDirtTiles;
    public Color wateredTintColor = new Color(0.62f, 0.55f, 0.50f, 1f);
    public AudioClip pourWaterClip;


    public override bool Use(ToolUseContext context)
    {
        if (context.inventory == null) return false;

        Tilemap targetMap = GetTargetTilemap(context);
        if (targetMap == null) return false;

        TileBase defaultDryDirt = context.plantSystem != null ? context.plantSystem.TargetDirt : null;
        Vector3Int centerCell = targetMap.WorldToCell(context.targetWorldPos);

        int wateredCount = 0;

        for (int x = -1; x <= 1; x++)
        {
            for (int y = -1; y <= 1; y++)
            {
                Vector3Int cell = new Vector3Int(centerCell.x + x, centerCell.y + y, 0);
                TileBase currentTile = targetMap.GetTile(cell);
                if (currentTile == null) continue;

                bool isDryDirt = (dryDirtTiles != null && dryDirtTiles.Length > 0 && dryDirtTiles.Contains(currentTile))
                                 || (defaultDryDirt != null && currentTile == defaultDryDirt);

                bool hasPlantedCrop = context.plantSystem != null && context.plantSystem.IsCellOccupied(cell);

                if (!isDryDirt && !hasPlantedCrop)
                    continue;

                if (context.plantSystem != null && context.plantSystem.IsCellWatered(cell))
                    continue;

                if (wetDirtTile != null && !hasPlantedCrop)
                {
                    targetMap.SetTile(cell, wetDirtTile);
                    targetMap.SetTileFlags(cell, TileFlags.None);
                    targetMap.SetColor(cell, Color.white);
                }
                else if (!hasPlantedCrop)
                {
                    targetMap.SetTileFlags(cell, TileFlags.None);
                    targetMap.SetColor(cell, wateredTintColor);
                }

                if (context.plantSystem != null)
                {
                    context.plantSystem.WaterCell(cell);
                }

                SaveTerrainChange(cell, 4);
                wateredCount++;
            }
        }

        if (wateredCount == 0) return false;

        if (emptyBucketItem != null)
        {
            context.inventory.ReplaceEquippedItem(this, emptyBucketItem, context.playerWorldPos);
        }

        if (pourWaterClip != null)
            AudioSource.PlayClipAtPoint(pourWaterClip, context.targetWorldPos);

        return true;
    }
}