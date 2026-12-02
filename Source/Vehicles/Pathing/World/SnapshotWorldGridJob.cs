using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Unity.Jobs;
using static RimWorld.Planet.SurfaceTile;

namespace Vehicles.World;

internal struct TileData()
{
  public PlanetTile tile;
  public BiomeDef primaryBiome;
  public Hilliness hilliness;
  public RiverLink? river;
  // Tiles have at most 6 neighbors, which means 6 potential links.
  public List<RoadLink> roads = new(capacity: 6);
}

internal struct SnapshotWorldGridJob : IJobFor
{
  public required SurfaceLayer layer;
  public required TileData[] tiles;

  public void Execute(int index)
  {
    SurfaceTile tile = layer[index];
    int tileId = tile.tile.tileId;
    List<RiverLink> rivers = tile.Rivers;
    RiverLink? riverLink = rivers is { Count: > 0 } ? WorldHelper.BiggestRiverOnTile(rivers) : null;
    ref TileData data = ref tiles[tileId];
    data.tile = tile.tile;
    data.primaryBiome = tile.PrimaryBiome;
    data.hilliness = tile.hilliness;
    data.river = riverLink;
    data.roads.Clear();
    if (tile.Roads is { Count: > 0 })
    {
      data.roads.AddRange(tile.Roads);
    }
  }
}
