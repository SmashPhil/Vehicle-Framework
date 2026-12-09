using System;
using System.Collections.Generic;
using CoreLib;
using CoreLib.Collections;
using CoreLib.PathFinding;
using JetBrains.Annotations;
using SmashTools;
using SmashTools.Collections;

namespace Vehicles;

[PublicAPI]
public sealed class PathDataContainer : IDisposable
{
  private readonly IPathingManager manager;
  private readonly IPathGridCalculator calculator;
  private readonly IPathFinder<PathSettings> pathFinder;

  private readonly DefList<PathData, VehicleDef> pathDatas;

  private VehicleDef buildingFor;

  public PathDataContainer(IPathingManager manager, IPathGridCalculator calculator,
    [CanBeNull] IPathFinder<PathSettings> pathFinder = null)
  {
    this.manager = manager;
    this.calculator = calculator;
    this.pathFinder = pathFinder;
    pathDatas = new DefList<PathData, VehicleDef>(CreatePathData, DestroyPathData);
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
      return pathDatas[def];
    }
  }

  public ReadOnlyArray<PathData> AllPathData => pathDatas.ReadOnly;

  public void Dispose()
  {
    foreach (PathData pathData in pathDatas)
    {
      pathData.Dispose();
    }
  }

  public void GenerateAllPathData(List<VehicleDef> vehicleDefs)
  {
    // All vehicles need path data (even aerial vehicles for landing)
    foreach (VehicleDef vehicleDef in vehicleDefs)
    {
      pathDatas[vehicleDef] = CreatePathData(vehicleDef);
    }
  }

  private void DestroyPathData(PathData pathData)
  {
    // Try to hand off region data to avoid disposal of shared grid.
    if (manager.GridOwners.IsOwner(pathData.VehicleDef))
    {
      manager.GridOwners.ForfeitOwnershipForTeardown(pathData.VehicleDef);
    }
    pathData.Dispose();
  }

  private PathData CreatePathData(VehicleDef vehicleDef)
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

      pathDatas[vehicleDef] = pathData;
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
  private bool disposed;

  internal PathData(IPathingManager manager, VehicleDef vehicleDef)
  {
    this.manager = manager;
    VehicleDef = vehicleDef;
  }

  public VehicleDef VehicleDef { get; }

  public bool IsOwner => manager.GridOwners.IsOwner(VehicleDef);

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
    if (disposed)
      return;

    disposed = true;
    VehiclePathGrid?.Dispose();
    VehiclePathGrid = null;
    if (IsOwner)
    {
      RegionData?.Dispose();
    }
    RegionData = null;
  }
}
