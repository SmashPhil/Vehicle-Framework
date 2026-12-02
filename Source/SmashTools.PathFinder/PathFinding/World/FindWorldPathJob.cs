using System.Runtime.CompilerServices;
using CoreLib.Collections;
using RimWorld.Planet;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Assertions;
using Verse;
using static SmashTools.PathFinder.World.WorldPathData;

namespace SmashTools.PathFinder.World;

internal struct FindWorldPathJob : IJob
{
  private readonly WorldPathRequest request;

  private WorldPathData pathData;

  [ReadOnly] private NativeArrayList<float> pathGrids;
  [ReadOnly] private NativeArray<int> offsets;
  [ReadOnly] private NativeArray<PlanetTile> neighbors;

  private readonly int start;
  private readonly int end;
  private readonly PlanetLayer layer;
  private readonly Vector3 normalized;

  private int iteration;

  public FindWorldPathJob(in WorldPathRequest request, in WorldPathData pathData,
    in NativeArrayList<float> pathGrids)
  {
    start = request.from;
    end = request.to;
    this.pathData = pathData;
    this.request = request;
    this.pathGrids = pathGrids;

    offsets = request.offsets;
    neighbors = request.neighbors;
    layer = request.from.Layer;
    normalized = layer.GetTileCenter(request.to).normalized;
  }

  public void Execute()
  {
    pathData.gCosts[start] = 0;
    pathData.parents[start] = start;
    pathData.frontier.Push(start, 0);
    pathData.SetNodeStatus(start, Status.Open);
    while (pathData.frontier.Length > 0)
    {
      int current = pathData.frontier.Pop();

      if (pathData.NodeStatus(current) == Status.Closed)
        continue;

      if (current == end)
      {
        FinalizePath(current);
        return;
      }

      if (iteration++ == request.maxIterations)
        break;

      ProcessTile(current);
      pathData.SetNodeStatus(current, Status.Closed);
    }
  }

  private void ProcessTile(int current)
  {
    float gCost = pathData.gCosts[current];
    int firstNeighbor = offsets[current];
    int endNeighbor = current + 1 < offsets.Length ? offsets[current + 1] : neighbors.Length;
    for (int neighborIndex = firstNeighbor; neighborIndex < endNeighbor; neighborIndex++)
    {
      int neighbor = neighbors[neighborIndex].tileId;
      Status status = pathData.NodeStatus(neighbor);
      if (status == Status.Closed)
        continue;

      float pathCost = MaxCostAt(neighbor);
      if (pathCost >= request.impassablePathCost)
        continue;

      float roadMultiplier = request.roadCostProvider.GetRoadMultiplier(current, neighbor);
      float newG = gCost + pathCost * roadMultiplier;
      Assert.IsTrue(newG >= 0);

      if (status == Status.Stale || newG < pathData.gCosts[neighbor])
      {
        Vector3 tileCenter = layer.GetTileCenter(neighbor);
        float tileDistance = layer.ApproxDistanceInTiles(GenMath.SphericalDistance(tileCenter.normalized, normalized));
        float heuristic = tileDistance * request.heuristicStrength;
        Assert.IsTrue(heuristic >= 0);
        pathData.gCosts[neighbor] = newG;
        pathData.parents[neighbor] = current;
        pathData.frontier.Push(neighbor, ConvertToInt32(newG + heuristic));
        pathData.SetNodeStatus(neighbor, Status.Open);
      }
    }
  }

  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  private static unsafe int ConvertToInt32(float value)
  {
    return *(int*)&value;
  }

  private unsafe float MaxCostAt(int index)
  {
    float highest = -1;
    for (int i = 0; i < pathGrids.Size; i++)
    {
      float* buffer = pathGrids[i];
      float cost = buffer[index];
      if (cost > highest)
      {
        highest = cost;
      }
    }
    return highest;
  }

  private void FinalizePath(int lastTile)
  {
    for (int i = 0; i < request.maxIterations; i++)
    {
      pathData.path.Add(lastTile);

      int parent = pathData.parents[lastTile];
      if (lastTile == parent)
        return;

      lastTile = parent;
    }
  }
}
