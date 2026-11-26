using CoreLib;
using CoreLib.Collections;
using RimWorld.Planet;
using Unity.Collections;
using Unity.Jobs;

namespace Vehicles.World;

internal struct ComputeReachabilityJob : IJobFor
{
  [ReadOnly] public required NativeArray<int> offsets;
  [ReadOnly] public required NativeArray<PlanetTile> neighbors;
  [WriteOnly] public required int[] regionIds;

  private readonly NativeArray<float> pathCosts;
  private readonly Ref<int> regionIdRef;

  public required NativeQueue<int> queue;
  public required NativeBitArraySlim visited;

  public ComputeReachabilityJob(in NativeArray<float> pathCosts)
  {
    this.pathCosts = pathCosts;
    regionIdRef = new Ref<int> { Value = 1 };
  }

  public void Execute(int index)
  {
    if (regionIds[index] != 0)
      return;

    if (Impassable(index))
    {
      regionIds[index] = -1;
      return;
    }
    FloodFill(index);
    regionIdRef.Value++;
  }

  private readonly bool Impassable(int index)
  {
    return pathCosts[index] >= WorldVehiclePathGrid.ImpassableMovementDifficulty;
  }

  private void FloodFill(int start)
  {
    queue.Enqueue(start);
    regionIds[start] = regionIdRef;
    visited.Set(start, true);
    while (queue.Count > 0)
    {
      int current = queue.Dequeue();
      int firstNeighbor = offsets[current];
      int endNeighbor = current + 1 < offsets.Length ? offsets[current + 1] : neighbors.Length;
      for (int neighbor = firstNeighbor; neighbor < endNeighbor; neighbor++)
      {
        int neighorId = neighbors[neighbor].tileId;
        if (visited.IsSet(neighorId))
          continue;

        if (!Impassable(neighorId))
        {
          visited.Set(neighorId, true);
          queue.Enqueue(neighorId);
          regionIds[neighorId] = regionIdRef;
        }
      }
    }
  }
}
