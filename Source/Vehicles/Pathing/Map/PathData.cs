using System;
using System.Collections.Generic;
using CoreLib;
using CoreLib.Collections;
using CoreLib.PathFinding;
using JetBrains.Annotations;
using SmashTools;

namespace Vehicles;

[PublicAPI]
public sealed class PathDataContainer : IDisposable
{
  private readonly IPathingManager manager;
  private readonly List<VehicleDef> vehicleDefs;

  private readonly PathData[] pathDatas;

  private VehicleDef buildingFor;

  public PathDataContainer(IPathingManager manager, List<VehicleDef> vehicleDefs)
  {
    this.manager = manager;
    this.vehicleDefs = vehicleDefs;
    pathDatas = new PathData[vehicleDefs.Count];
  }

  public PathData this[int index] => pathDatas[index];

  public PathData this[VehicleDef def]
  {
    get
    {
#if DEBUG
      if (buildingFor == def)
      {
        Trace.Fail(
          "Trying to pull PathData by indexing when it's currently in the middle of generation.");
        return null;
      }
#endif
      return pathDatas[def.DefIndex];
    }
  }

  public ReadOnlyArray<PathData> AllPathData => new(pathDatas);

  public void Dispose()
  {
    foreach (PathData pathData in pathDatas)
    {
      pathData.Dispose();
    }
  }

  public void GenerateAllPathData(IPathGridCalculator calculator, [CanBeNull] IPathFinder<PathSettings> pathFinder = null)
  {
    // All vehicles need path data (even aerial vehicles for landing)
    foreach (VehicleDef vehicleDef in vehicleDefs)
    {
      pathDatas[vehicleDef.DefIndex] = CreatePathData(calculator, vehicleDef, pathFinder);
    }
  }

  private PathData CreatePathData(IPathGridCalculator calculator, VehicleDef vehicleDef,
    [CanBeNull] IPathFinder<PathSettings> pathFinder)
  {
    PathData pathData;
    using (new ScopedRollback<VehicleDef>(ref buildingFor, vehicleDef))
    {
      pathData = new PathData(manager, vehicleDef)
      {
#pragma warning disable CS0618
        VehiclePathFinder = pathFinder as VehiclePathFinder,
        // TODO - may need refactor later, pathfinder isn't necessarily the only grid that needs synchronizing
        VehiclePathGrid = new VehiclePathGrid(manager, vehicleDef, calculator)
#pragma warning restore CS0618
      };

      if (pathData.IsOwner)
      {
        pathData.RegionData = new RegionData(manager, vehicleDef, pathFinder);
      }
      else
      {
        // Will return itself if it's an owner
        VehicleDef ownerDef = manager.GridOwners.GetOwner(vehicleDef);
        pathData.RegionData = pathDatas[ownerDef.DefIndex].RegionData;
      }

      pathDatas[vehicleDef.DefIndex] = pathData;
    }
    pathData.PostInit();
    return pathData;
  }
}

/// <summary>
/// Container for all path related subcomponents specific to a <see cref="VehicleDef"/>.
/// </summary>
/// <remarks>Stores data strictly for deviations from vanilla regarding impassable values</remarks>
[PublicAPI]
public sealed class PathData : IDisposable
{
  private readonly IPathingManager manager;
  private readonly VehicleDef vehicleDef;

  internal PathData(IPathingManager manager, VehicleDef vehicleDef)
  {
    this.manager = manager;
    this.vehicleDef = vehicleDef;
  }

  public bool IsOwner => manager.GridOwners.IsOwner(vehicleDef);

  /// <summary>
  /// Region grid is currently disabled.
  /// </summary>
  public bool Suspended => !VehicleRegionAndRoomUpdater.Enabled;

  /// <summary>
  /// Region grid is currently disabled and all pending work has finished.
  /// </summary>
  public bool CanGenerate => VehicleRegionAndRoomUpdater.State is VehicleRegionAndRoomUpdater.GridState.Disabled;

  internal RegionData RegionData { get; set; }

  public VehiclePathGrid VehiclePathGrid { get; internal set; }

  // Internal setter added for legacy support (for now). Only mods referencing these old systems
  // will need them. These will be removed in the near future.
  [Obsolete("Use VehiclePathingSystem.PathFinder instead.")]
  public VehiclePathFinder VehiclePathFinder { get; internal set; }

  public VehicleReachability VehicleReachability => RegionData.reachability;

  public VehicleRegionGridManager VehicleRegionGridManager => RegionData.regionGridManager;

  public VehicleRegionMaker VehicleRegionMaker => RegionData.regionMaker;

  public VehicleRegionAndRoomUpdater VehicleRegionAndRoomUpdater => RegionData.regionAndRoomUpdater;

  public VehicleRegionDirtyer VehicleRegionDirtyer => RegionData.regionDirtyer;

  public void PostInit()
  {
    VehiclePathGrid.PostInit();
    if (IsOwner)
    {
      RegionData.PostInit();
    }
  }

  public void Dispose()
  {
    VehiclePathGrid?.Dispose();
    RegionData?.Dispose();
  }
}