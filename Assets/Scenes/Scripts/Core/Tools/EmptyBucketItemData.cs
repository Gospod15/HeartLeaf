using System.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;

[CreateAssetMenu(fileName = "Empty Bucket", menuName = "Inventory/Tools/Empty Bucket")]
public class EmptyBucketItemData : TerrainToolItemData
{
    public WaterBucketItemData filledBucketItem;
    public TileBase[] waterTiles;
    [Range(0, 2)] public int searchRadius = 1;
    public AudioClip scoopWaterClip;

    public override bool Use(ToolUseContext context)
    {
        if (filledBucketItem == null || context.inventory == null) return false;

        Tilemap targetMap = context.waterTilemap != null ? context.waterTilemap : GetTargetTilemap(context);
        if (targetMap == null) return false;

        Vector3Int centerCell = targetMap.WorldToCell(context.targetWorldPos);
        bool foundWater = false;

        for (int x = -searchRadius; x <= searchRadius && !foundWater; x++)
        {
            for (int y = -searchRadius; y <= searchRadius; y++)
            {
                Vector3Int checkCell = new Vector3Int(centerCell.x + x, centerCell.y + y, 0);
                TileBase tile = targetMap.GetTile(checkCell);
                if (tile == null) continue;

                if (waterTiles == null || waterTiles.Length == 0 || waterTiles.Contains(tile))
                {
                    foundWater = true;
                    break;
                }
            }
        }

        if (!foundWater) return false;

        if (context.inventory.ReplaceEquippedItem(this, filledBucketItem, context.playerWorldPos))
        {
            if (scoopWaterClip != null)
                AudioSource.PlayClipAtPoint(scoopWaterClip, context.targetWorldPos);

            return true;
        }

        return false;
    }
}