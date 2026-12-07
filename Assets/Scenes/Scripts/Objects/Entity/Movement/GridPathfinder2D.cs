using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

public class GridPathfinder2D : MonoBehaviour
{
    [Header("Obstacles & Grid")]
    [SerializeField] private LayerMask obstacleLayer;
    [SerializeField] private float cellCheckSize = 0.45f;
    [SerializeField] private float wallClearanceOffset = 0.25f;
    [SerializeField] private int maxSearchNodes = 500;

    private Tilemap groundTilemap;

    private void Start()
    {
        if (WorldGenerator.instance != null)
            groundTilemap = WorldGenerator.instance.groundTilemap;
    }

    public Vector3Int WorldToCell(Vector3 worldPos)
    {
        if (groundTilemap != null)
            return groundTilemap.WorldToCell(worldPos);

        return new Vector3Int(Mathf.FloorToInt(worldPos.x), Mathf.FloorToInt(worldPos.y), 0);
    }

    public Vector3 CellToWorldCenter(Vector3Int cell)
    {
        if (groundTilemap != null)
            return groundTilemap.GetCellCenterWorld(cell);

        return new Vector3(cell.x + 0.5f, cell.y + 0.5f, 0f);
    }

    public bool IsCellWalkable(Vector3Int cell, GameObject self, Collider2D ignoredRoot = null, bool allowHouseInterior = true)
    {
        Vector2Int cell2D = new Vector2Int(cell.x, cell.y);
        Vector3 worldCenter = CellToWorldCenter(cell);

        if (WorldGenerator.instance != null && !allowHouseInterior)
        {
            if (WorldGenerator.instance.IsCellOccupied(cell2D))
                return false;

            if (WorldGenerator.instance.riverTilemap != null &&
                WorldGenerator.instance.riverTilemap.HasTile(cell))
                return false;

            if (WorldGenerator.instance.holeCollisionTilemap != null &&
                WorldGenerator.instance.holeCollisionTilemap.HasTile(cell))
                return false;

            if (groundTilemap != null)
            {
                TileBase tile = groundTilemap.GetTile(cell);
                if (tile == null || tile == WorldGenerator.instance.waterTile)
                    return false;
            }
        }

        Collider2D[] hits = Physics2D.OverlapBoxAll(worldCenter, Vector2.one * cellCheckSize, 0f, obstacleLayer);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D hit = hits[i];
            if (hit == null || hit.gameObject == self || hit.isTrigger)
                continue;

            if (ignoredRoot != null && (hit == ignoredRoot || hit.transform.IsChildOf(ignoredRoot.transform)))
                continue;

            return false;
        }

        return true;
    }

    public List<Vector3> FindPath(
        Vector3 startWorld,
        Vector3 goalWorld,
        Vector2 colliderOffset,
        Collider2D ignoredRoot = null,
        Vector3? exactFinalTarget = null,
        bool allowHouseInterior = true)
    {
        Vector3Int start = WorldToCell(startWorld);
        Vector3Int goal = WorldToCell(goalWorld);

        List<PathNode> openList = new List<PathNode>();
        HashSet<Vector3Int> closedSet = new HashSet<Vector3Int>();
        Dictionary<Vector3Int, PathNode> allNodes = new Dictionary<Vector3Int, PathNode>();

        PathNode startNode = new PathNode(start, null, 0, GetHeuristic(start, goal));
        openList.Add(startNode);
        allNodes[start] = startNode;

        int iterations = 0;

        while (openList.Count > 0 && iterations < maxSearchNodes)
        {
            iterations++;

            int bestIndex = 0;
            for (int i = 1; i < openList.Count; i++)
            {
                if (openList[i].F < openList[bestIndex].F)
                    bestIndex = i;
            }

            PathNode current = openList[bestIndex];
            openList.RemoveAt(bestIndex);

            if (current.pos == goal)
                return ReconstructPath(current, colliderOffset, ignoredRoot, exactFinalTarget, allowHouseInterior);

            closedSet.Add(current.pos);

            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;

                    Vector3Int neighborPos = new Vector3Int(current.pos.x + dx, current.pos.y + dy, 0);
                    if (closedSet.Contains(neighborPos)) continue;

                    bool isGoalCell = neighborPos == goal && exactFinalTarget.HasValue;
                    if (!isGoalCell && !IsCellWalkable(neighborPos, gameObject, ignoredRoot, allowHouseInterior))
                        continue;

                    if (dx != 0 && dy != 0)
                    {
                        Vector3Int side1 = new Vector3Int(current.pos.x + dx, current.pos.y, 0);
                        Vector3Int side2 = new Vector3Int(current.pos.x, current.pos.y + dy, 0);
                        if (!IsCellWalkable(side1, gameObject, ignoredRoot, allowHouseInterior) ||
                            !IsCellWalkable(side2, gameObject, ignoredRoot, allowHouseInterior))
                            continue;
                    }

                    int stepCost = (dx != 0 && dy != 0) ? 14 : 10;
                    int newG = current.g + stepCost;

                    if (!allNodes.TryGetValue(neighborPos, out PathNode neighborNode))
                    {
                        neighborNode = new PathNode(neighborPos, current, newG, GetHeuristic(neighborPos, goal));
                        allNodes[neighborPos] = neighborNode;
                        openList.Add(neighborNode);
                    }
                    else if (newG < neighborNode.g)
                    {
                        neighborNode.g = newG;
                        neighborNode.parent = current;
                        if (!openList.Contains(neighborNode))
                            openList.Add(neighborNode);
                    }
                }
            }
        }

        return null;
    }

    private List<Vector3> ReconstructPath(
        PathNode endNode,
        Vector2 colliderOffset,
        Collider2D ignoredRoot,
        Vector3? exactFinalTarget,
        bool allowHouseInterior)
    {
        List<Vector3> path = new List<Vector3>();
        PathNode current = endNode;
        Vector3 offset3 = colliderOffset;
        bool isFirst = true;

        while (current != null && current.parent != null)
        {
            Vector3 waypoint;
            if (isFirst && exactFinalTarget.HasValue)
            {
                waypoint = exactFinalTarget.Value - offset3;
            }
            else
            {
                waypoint = CellToWorldCenter(current.pos) - offset3;
                waypoint = ApplyWallClearance(current.pos, waypoint, ignoredRoot, allowHouseInterior);
            }

            path.Add(waypoint);
            current = current.parent;
            isFirst = false;
        }

        path.Reverse();
        return path;
    }

    private Vector3 ApplyWallClearance(Vector3Int cell, Vector3 worldPos, Collider2D ignoredRoot, bool allowHouseInterior)
    {
        if (wallClearanceOffset <= 0.001f) return worldPos;

        bool wallAbove = !IsCellWalkable(new Vector3Int(cell.x, cell.y + 1, 0), gameObject, ignoredRoot, allowHouseInterior);
        bool wallBelow = !IsCellWalkable(new Vector3Int(cell.x, cell.y - 1, 0), gameObject, ignoredRoot, allowHouseInterior);
        bool wallLeft = !IsCellWalkable(new Vector3Int(cell.x - 1, cell.y, 0), gameObject, ignoredRoot, allowHouseInterior);
        bool wallRight = !IsCellWalkable(new Vector3Int(cell.x + 1, cell.y, 0), gameObject, ignoredRoot, allowHouseInterior);

        if (wallAbove && !wallBelow) worldPos.y -= wallClearanceOffset;
        else if (wallBelow && !wallAbove) worldPos.y += wallClearanceOffset;

        if (wallLeft && !wallRight) worldPos.x += wallClearanceOffset;
        else if (wallRight && !wallLeft) worldPos.x -= wallClearanceOffset;

        return worldPos;
    }

    private int GetHeuristic(Vector3Int a, Vector3Int b)
    {
        int dx = Mathf.Abs(a.x - b.x);
        int dy = Mathf.Abs(a.y - b.y);
        return 10 * (dx + dy) + (14 - 2 * 10) * Mathf.Min(dx, dy);
    }

    private class PathNode
    {
        public Vector3Int pos;
        public PathNode parent;
        public int g;
        public int h;
        public int F => g + h;

        public PathNode(Vector3Int pos, PathNode parent, int g, int h)
        {
            this.pos = pos;
            this.parent = parent;
            this.g = g;
            this.h = h;
        }
    }
}