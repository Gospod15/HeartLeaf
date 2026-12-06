using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

[Serializable]
public class PlantedCropSaveData
{
    public int x;
    public int y;
    public string cropId;
    public float growthProgressSeconds;
    public bool isWatered;
}

public class PlantPlantsScript : MonoBehaviour
{
    public static PlantPlantsScript Instance { get; private set; }

    public Tilemap tilemap;
    public TileBase TargetDirt;
    public TileBase WetDirt;
    public Color wateredDirtTint = new Color(0.62f, 0.55f, 0.50f, 1f);
    public List<CropData> availableCrops = new List<CropData>();

    private class ActiveCropState
    {
        public CropData crop;
        public float elapsedSeconds;
        public int currentStageIndex;
        public bool isWatered;
    }

    private readonly Dictionary<Vector3Int, ActiveCropState> activeCrops = new Dictionary<Vector3Int, ActiveCropState>();
    private readonly HashSet<Vector3Int> wateredEmptyCells = new HashSet<Vector3Int>();
    private readonly Dictionary<string, CropData> cropLookup = new Dictionary<string, CropData>();
    private readonly List<Vector3Int> cellUpdateBuffer = new List<Vector3Int>();

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        BuildCropLookup();
    }

    private void BuildCropLookup()
    {
        cropLookup.Clear();
        CropData[] resourceCrops = Resources.LoadAll<CropData>("");
        if (resourceCrops != null)
        {
            for (int i = 0; i < resourceCrops.Length; i++)
            {
                if (resourceCrops[i] != null && !availableCrops.Contains(resourceCrops[i]))
                    availableCrops.Add(resourceCrops[i]);
            }
        }

        for (int i = 0; i < availableCrops.Count; i++)
        {
            CropData c = availableCrops[i];
            if (c == null) continue;
            if (!string.IsNullOrEmpty(c.cropId)) cropLookup[c.cropId] = c;
            if (!string.IsNullOrEmpty(c.name) && !cropLookup.ContainsKey(c.name)) cropLookup[c.name] = c;
        }
    }

    private void Update()
    {
        if (activeCrops.Count == 0) return;

        Tilemap activeMap = ResolveTilemap();
        if (activeMap == null) return;

        cellUpdateBuffer.Clear();
        cellUpdateBuffer.AddRange(activeCrops.Keys);

        float dt = Time.deltaTime;

        for (int i = 0; i < cellUpdateBuffer.Count; i++)
        {
            Vector3Int pos = cellUpdateBuffer[i];
            if (!activeCrops.TryGetValue(pos, out ActiveCropState state) || state.crop == null)
                continue;

            int stageCount = state.crop.growthStages != null ? state.crop.growthStages.Length : 0;
            if (stageCount == 0) continue;

            if (state.currentStageIndex >= stageCount - 1)
                continue;

            float speed = state.isWatered ? Mathf.Max(0.1f, state.crop.wateredSpeedMultiplier) : 1f;
            state.elapsedSeconds += dt * speed;

            float totalDuration = Mathf.Max(0.1f, state.crop.totalGrowthSeconds);
            int targetStage = Mathf.Clamp(Mathf.FloorToInt((state.elapsedSeconds / totalDuration) * stageCount), 0, stageCount - 1);

            if (targetStage != state.currentStageIndex)
            {
                state.currentStageIndex = targetStage;
                ApplyCropTileVisual(activeMap, pos, state);
            }
        }
    }

    private Tilemap ResolveTilemap(Tilemap fallbackMap = null)
    {
        if (tilemap != null) return tilemap;
        if (fallbackMap != null)
        {
            tilemap = fallbackMap;
            return tilemap;
        }
        if (WorldGenerator.instance != null && WorldGenerator.instance.groundTilemap != null)
        {
            tilemap = WorldGenerator.instance.groundTilemap;
            return tilemap;
        }
        return null;
    }

    private void ApplyCropTileVisual(Tilemap activeMap, Vector3Int pos, ActiveCropState state)
    {
        if (activeMap == null || state.crop == null || state.crop.growthStages == null || state.crop.growthStages.Length == 0)
            return;

        int idx = Mathf.Clamp(state.currentStageIndex, 0, state.crop.growthStages.Length - 1);
        TileBase stageTile = state.crop.growthStages[idx];
        if (stageTile == null) return;

        activeMap.SetTile(pos, stageTile);
        activeMap.SetTileFlags(pos, TileFlags.None);
        activeMap.SetColor(pos, Color.white);
    }

    public bool IsCellOccupied(Vector3Int cellPos)
    {
        return activeCrops.ContainsKey(cellPos);
    }

    public bool IsCellWatered(Vector3Int cellPos)
    {
        if (activeCrops.TryGetValue(cellPos, out ActiveCropState state))
            return state.isWatered;

        return wateredEmptyCells.Contains(cellPos);
    }

    public void WaterCell(Vector3Int cellPos)
    {
        if (activeCrops.TryGetValue(cellPos, out ActiveCropState state))
        {
            state.isWatered = true;
            return;
        }

        wateredEmptyCells.Add(cellPos);
    }

    public bool PlantCrop(CropData crop, Vector3Int cellPos, Tilemap fallbackMap = null)
    {
        Tilemap activeMap = ResolveTilemap(fallbackMap);
        if (activeMap == null || crop == null || crop.growthStages == null || crop.growthStages.Length == 0)
            return false;

        if (activeCrops.ContainsKey(cellPos))
            return false;

        TileBase currentTile = activeMap.GetTile(cellPos);
        bool isValidSoil = (TargetDirt != null && currentTile == TargetDirt) ||
                           (WetDirt != null && currentTile == WetDirt);

        if (!isValidSoil) return false;

        bool wasWatered = wateredEmptyCells.Remove(cellPos) || (WetDirt != null && currentTile == WetDirt);

        ActiveCropState newState = new ActiveCropState
        {
            crop = crop,
            elapsedSeconds = 0f,
            currentStageIndex = 0,
            isWatered = wasWatered
        };

        activeCrops[cellPos] = newState;
        ApplyCropTileVisual(activeMap, cellPos, newState);

        if (WorldSaveManager.instance != null)
        {
            WorldSaveManager.instance.RecordNaturalChange(new Vector2Int(cellPos.x, cellPos.y), wasWatered ? (byte)4 : (byte)3);
        }

        return true;
    }

    public bool PlantCrop(CropData crop, Vector3 plantPosition, Tilemap fallbackMap = null)
    {
        Tilemap activeMap = ResolveTilemap(fallbackMap);
        if (activeMap == null) return false;
        return PlantCrop(crop, activeMap.WorldToCell(plantPosition), activeMap);
    }

    public bool TryHarvestPlant(Vector3 playerPos)
    {
        Tilemap activeMap = ResolveTilemap();
        if (activeMap == null) return false;

        Vector3Int centerCell = activeMap.WorldToCell(playerPos);

        for (int x = -1; x <= 1; x++)
        {
            for (int y = -1; y <= 1; y++)
            {
                Vector3Int checkCell = new Vector3Int(centerCell.x + x, centerCell.y + y, 0);
                if (!activeCrops.TryGetValue(checkCell, out ActiveCropState state) || state.crop == null)
                    continue;

                int maxStage = state.crop.growthStages != null ? state.crop.growthStages.Length - 1 : -1;
                if (maxStage < 0 || state.currentStageIndex < maxStage)
                    continue;

                CropData harvestedCrop = state.crop;
                activeCrops.Remove(checkCell);
                wateredEmptyCells.Remove(checkCell);

                if (TargetDirt != null)
                {
                    activeMap.SetTile(checkCell, TargetDirt);
                    activeMap.SetTileFlags(checkCell, TileFlags.None);
                    activeMap.SetColor(checkCell, Color.white);
                }

                if (WorldSaveManager.instance != null)
                {
                    WorldSaveManager.instance.RecordNaturalChange(new Vector2Int(checkCell.x, checkCell.y), 3);
                }

                Vector3 dropOrigin = activeMap.GetCellCenterWorld(checkCell);

                if (harvestedCrop.harvestProduct != null)
                {
                    int productCount = UnityEngine.Random.Range(harvestedCrop.minProductDrop, harvestedCrop.maxProductDrop + 1);
                    for (int i = 0; i < productCount; i++)
                    {
                        Vector3 randomOffset = new Vector3(UnityEngine.Random.Range(-0.2f, 0.2f), UnityEngine.Random.Range(-0.2f, 0.2f), 0f);
                        ItemInWorldManager.SpawnDrop(harvestedCrop.harvestProduct, dropOrigin + randomOffset, 1);
                    }
                }

                if (harvestedCrop.seedItem != null)
                {
                    int seedCount = UnityEngine.Random.Range(harvestedCrop.minSeedDrop, harvestedCrop.maxSeedDrop + 1);
                    if (seedCount > 0)
                    {
                        int remainingSeeds = seedCount;
                        if (InventoryManager.instance != null)
                        {
                            for (int i = 0; i < seedCount; i++)
                            {
                                if (InventoryManager.instance.AddItem(harvestedCrop.seedItem, 1))
                                    remainingSeeds--;
                                else
                                    break;
                            }
                        }

                        if (seedCount - remainingSeeds > 0 && LootUIText.Instance != null)
                        {
                            LootUIText.Instance.ShowLoot(harvestedCrop.seedItem, seedCount - remainingSeeds);
                        }

                        for (int i = 0; i < remainingSeeds; i++)
                        {
                            Vector3 randomOffset = new Vector3(UnityEngine.Random.Range(-0.2f, 0.2f), UnityEngine.Random.Range(-0.2f, 0.2f), 0f);
                            ItemInWorldManager.SpawnDrop(harvestedCrop.seedItem, dropOrigin + randomOffset, 1);
                        }
                    }
                }

                return true;
            }
        }

        return false;
    }

    public void OnChunkLoaded(Vector2Int chunkCoord, int chunkSize)
    {
        Tilemap activeMap = ResolveTilemap();
        if (activeMap == null) return;

        int startX = chunkCoord.x * chunkSize;
        int startY = chunkCoord.y * chunkSize;
        int endX = startX + chunkSize;
        int endY = startY + chunkSize;

        foreach (var kvp in activeCrops)
        {
            Vector3Int pos = kvp.Key;
            if (pos.x >= startX && pos.x < endX && pos.y >= startY && pos.y < endY)
            {
                ApplyCropTileVisual(activeMap, pos, kvp.Value);
            }
        }
    }

    public List<PlantedCropSaveData> CaptureCropsState()
    {
        List<PlantedCropSaveData> list = new List<PlantedCropSaveData>();
        foreach (var kvp in activeCrops)
        {
            if (kvp.Value == null || kvp.Value.crop == null) continue;

            list.Add(new PlantedCropSaveData
            {
                x = kvp.Key.x,
                y = kvp.Key.y,
                cropId = kvp.Value.crop.CropKey,
                growthProgressSeconds = kvp.Value.elapsedSeconds,
                isWatered = kvp.Value.isWatered
            });
        }
        return list;
    }

    public void RestoreCropsState(List<PlantedCropSaveData> savedCrops)
    {
        activeCrops.Clear();
        wateredEmptyCells.Clear();
        BuildCropLookup();

        if (savedCrops == null) return;

        Tilemap activeMap = ResolveTilemap();

        for (int i = 0; i < savedCrops.Count; i++)
        {
            PlantedCropSaveData item = savedCrops[i];
            if (item == null || string.IsNullOrEmpty(item.cropId)) continue;

            if (!cropLookup.TryGetValue(item.cropId, out CropData crop) || crop == null)
                continue;

            int stageCount = crop.growthStages != null ? crop.growthStages.Length : 0;
            if (stageCount == 0) continue;

            float totalDuration = Mathf.Max(0.1f, crop.totalGrowthSeconds);
            int stageIndex = Mathf.Clamp(Mathf.FloorToInt((item.growthProgressSeconds / totalDuration) * stageCount), 0, stageCount - 1);

            Vector3Int pos = new Vector3Int(item.x, item.y, 0);
            ActiveCropState state = new ActiveCropState
            {
                crop = crop,
                elapsedSeconds = item.growthProgressSeconds,
                currentStageIndex = stageIndex,
                isWatered = item.isWatered
            };

            activeCrops[pos] = state;

            if (activeMap != null && activeMap.HasTile(pos))
            {
                ApplyCropTileVisual(activeMap, pos, state);
            }
        }
    }
}