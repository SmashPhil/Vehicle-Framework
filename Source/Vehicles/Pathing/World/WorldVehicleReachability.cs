using System;
using System.Collections.Generic;
using System.Linq;
using CoreLib.Collections;
using CoreLib.Collections.Concurrent;
using JetBrains.Annotations;
using RimWorld;
using RimWorld.Planet;
using SmashTools;
using SmashTools.Collections;
using SmashTools.Performance;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.World;

/// <summary>
/// Reachability grid
/// </summary>
[PublicAPI]
public sealed class WorldVehicleReachability : IDisposable
{
  private readonly WorldVehiclePathGrid pathGrid;

  private DefList<WorldRegionGrid, VehicleDef> regionGrids;

  public WorldVehicleReachability(WorldVehiclePathGrid pathGrid)
  {
    this.pathGrid = pathGrid;
    regionGrids = new DefList<WorldRegionGrid, VehicleDef>(CreateRegionGrid, DestroyWorldRegionGrid);
    regionGrids.Populate(GridOwners.World.AllOwners);
    pathGrid.AddEvent(WorldVehiclePathGrid.Event.RecalculateFinished, Complete);
  }

  public WorldRegionGrid GetRegionGrid(VehicleDef vehicleDef)
  {
    // TODO VF-48: Implement lazy generation for region grids
    VehicleDef ownerDef = GridOwners.World.GetOwner(vehicleDef);
    return regionGrids[ownerDef];
  }

  public int GetRegionId(VehicleDef vehicleDef, int tile)
  {
    VehicleDef ownerDef = GridOwners.World.GetOwner(vehicleDef);
    return regionGrids[ownerDef].GetRegionId(tile);
  }

  private static void DestroyWorldRegionGrid(WorldRegionGrid regionGrid)
  {
    regionGrid?.Dispose();
  }

  private static WorldRegionGrid CreateRegionGrid(VehicleDef vehicleDef)
  {
    return GridOwners.World.IsOwner(vehicleDef) ? new WorldRegionGrid(vehicleDef) : null;
  }

  internal JobHandle ScheduleRegeneration(VehicleDef vehicleDef, in NativeArray<float> pathCosts,
    JobHandle dependency = default)
  {
    WorldRegionGrid regionGrid = regionGrids[vehicleDef];
    Assert.IsNotNull(regionGrid);
    return regionGrid.ScheduleRegeneration(pathCosts, dependency);
  }

  private void Complete()
  {
    foreach (VehicleDef vehicleDef in GridOwners.World.AllOwners)
    {
      regionGrids[vehicleDef].WriteComplete();
    }
  }

  /// <summary>
  /// <paramref name="caravan"/> can reach <paramref name="destTile"/>
  /// </summary>
  public bool CanReach(VehicleCaravan caravan, PlanetTile destTile)
  {
    int startTile = caravan.Tile;
    List<VehicleDef> vehicleDefs = caravan.UniqueVehicleDefsInCaravan().ToList();
    return vehicleDefs.All(v => CanReach(v, startTile, destTile));
  }

  /// <summary>
  /// All <paramref name="vehicles"/> can reach <paramref name="destTile"/> from <paramref name="startTile"/>
  /// </summary>
  public bool CanReach(List<VehiclePawn> vehicles, PlanetTile startTile, PlanetTile destTile)
  {
    List<VehicleDef> vehicleDefs = vehicles.UniqueVehicleDefs().ToList();
    return vehicleDefs.All(v => CanReach(v, startTile, destTile));
  }

  /// <summary>
  /// <paramref name="vehicleDef"/> can reach <paramref name="destTile"/> from <paramref name="startTile"/>
  /// </summary>
  public bool CanReach(VehicleDef vehicleDef, PlanetTile startTile, PlanetTile destTile)
  {
    if (startTile < 0 || startTile >= Find.WorldGrid.TilesCount || destTile < 0 ||
      destTile >= Find.WorldGrid.TilesCount)
    {
      Log.Error("Trying to reach tile that is out of bounds of the world grid.");
      return false;
    }
    VehicleDef ownerDef = GridOwners.World.GetOwner(vehicleDef);
    return regionGrids[ownerDef].CanReach(startTile, destTile);
  }

  public void Dispose()
  {
    foreach (WorldRegionGrid regionGrid in regionGrids)
    {
      regionGrid?.Dispose();
    }
    regionGrids = null;
  }

  // TODO VF-341: Account for planet layers (map surface layer -> int[], then PlanetTile::tileId)
  [PublicAPI]
  public sealed class WorldRegionGrid : IDisposable
  {
    private readonly VehicleDef owner;

    // -1 : Impassable tile
    //  0 : Unregistered tile
    // >0 : Tile with region
    private DoubleBuffer<int[]> regionIds;

    private NativeQueue<int> queue;
    private NativeBitArraySlim visited;

    public WorldRegionGrid(VehicleDef vehicleDef)
    {
      owner = vehicleDef;
      int tileCount = Find.WorldGrid.TilesCount;
      regionIds = new DoubleBuffer<int[]>(
        a: new int[tileCount],
        b: new int[tileCount]);

      queue = new NativeQueue<int>(Allocator.Persistent);
      visited = new NativeBitArraySlim(tileCount, Allocator.Persistent);
    }

    public int GetRegionId(int tile)
    {
      return regionIds.Read[tile];
    }

    public bool CanReach(int fromTile, int toTile)
    {
      var regions = regionIds.Read;
      int fromId = regions[fromTile];
      int toId = regions[toTile];
      return (fromId > 0 && toId > 0) && fromId == toId;
    }

    internal void WriteComplete()
    {
      Assert.IsTrue(LongEventUtils.InMainOrEventThread);
      regionIds.Swap();
      Reset();
    }

    private void Reset()
    {
      queue.Clear();
      visited.Clear();
      Array.Clear(regionIds.Write, 0, regionIds.Write.Length);
    }

    internal JobHandle ScheduleRegeneration(in NativeArray<float> pathCosts, JobHandle dependency)
    {
      SurfaceLayer surface = Find.WorldGrid.Surface;
      ComputeReachabilityJob job = new(pathCosts)
      {
        regionIds = regionIds.Write,
        queue = queue,
        visited = visited,
        offsets = surface.UnsafeTileIDToNeighbors_offsets,
        neighbors = surface.UnsafeTileIDToNeighbors_values,
      };
      return job.Schedule(Find.WorldGrid.TilesCount, dependency);
    }

    public void Dispose()
    {
      queue.Dispose();
      visited.Dispose();
      regionIds.Dispose();
    }
  }
}
