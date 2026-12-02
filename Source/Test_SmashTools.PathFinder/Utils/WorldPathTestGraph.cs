using System;
using System.Linq;
using RimWorld.Planet;
using SmashTools.PathFinder.World;
using Unity.Collections;
using Verse;

namespace SmashTools.PathFinder.Tests;

internal sealed class WorldPathTestGraph : IDisposable
{
  private NativeArray<int> offsets;
  private NativeArray<PlanetTile> neighbors;

  public WorldPathTestGraph(params int[][] neighborsByTile)
  {
    Layer = Find.WorldGrid.Surface;
    offsets = new NativeArray<int>(neighborsByTile.Length, Allocator.TempJob);
    neighbors = new NativeArray<PlanetTile>(neighborsByTile.Sum(tiles => tiles.Length), Allocator.TempJob);

    int index = 0;
    for (int tile = 0; tile < neighborsByTile.Length; tile++)
    {
      offsets[tile] = index;
      foreach (int neighbor in neighborsByTile[tile])
      {
        neighbors[index++] = new PlanetTile(neighbor, Layer);
      }
    }
  }

  public PlanetLayer Layer { get; }

  public WorldPathRequest CreateRequest(int from, int to, params NativeArray<float>.ReadOnly[] grids)
  {
    return new WorldPathRequest(new PlanetTile(from, Layer), new PlanetTile(to, Layer))
    {
      offsets = offsets,
      neighbors = neighbors,
      pathGrids = grids,
      roadCostProvider = new RoadCostProvider(),
      heuristicStrength = 0
    };
  }

  public void Dispose()
  {
    neighbors.Dispose();
    offsets.Dispose();
  }

  private sealed class RoadCostProvider : IRoadCostProvider
  {
    public float GetRoadMultiplier(PlanetTile from, PlanetTile to) => 1f;
  }
}
