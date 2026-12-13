using System;
using System.Collections.Generic;
using DevTools.Testing;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

internal abstract class RegionTestFixture
{
  protected RegionTestContext Context { get; private set; }

  [SetUp]
  protected void CreateRegionContext()
  {
    Assert.IsNotNull(Find.CurrentMap);
    Context = new RegionTestContext(Find.CurrentMap);
  }

  [TearDown]
  protected void DisposeRegionContext()
  {
    Context?.Dispose();
  }
}

// Detached grids let each case choose its geometry without editing the test map or using its worker.
internal sealed class RegionTestContext : IPathingManager, IPathGridCalculator, IDisposable
{
  private readonly HashSet<IntVec3> changedCells = [];
  private readonly bool initiallyPassable;

  public RegionTestContext(Map map, VehicleDef def = null, bool initiallyPassable = false)
  {
    Map = map;
    Def = def ?? new VehicleDef { defName = "RegionTestVehicle", size = IntVec2.One };
    this.initiallyPassable = initiallyPassable;
    PathGrid = new VehiclePathGrid(this, Def, this);
    OtherPathGrid = new VehiclePathGrid(this, OtherDef, this);
    PathGrid.RecalculateAllPerceivedPathCosts();
    OtherPathGrid.RecalculateAllPerceivedPathCosts();
    Data = new RegionData(this, Def, pathFinder: null);
    Data.PostInit();
    Updater.Init();
  }

  public Map Map { get; }

  public VehicleDef Def { get; }

  public VehicleDef OtherDef { get; } = new() { defName = "RegionTestOtherVehicle", size = IntVec2.One };

  public IntVec3 Cell => VehicleRegion.ChunkAt(Map.Center).CenterCell;

  public RegionData Data { get; }

  public VehicleRegionGrid Grid => Data.regionGridManager[RegionGridType.Normal];

  public VehicleRegionAndRoomUpdater Updater => Data.regionAndRoomUpdater;

  public VehicleRegionMaker Maker => Data.regionMaker;

  public VehicleRegionDirtyer Dirtyer => Data.regionDirtyer;

  public VehiclePathGrid PathGrid { get; }

  public VehiclePathGrid OtherPathGrid { get; }

  public Action BeforeGetPathGrid { get; set; }

  MapGridOwners IPathingManager.GridOwners => throw new NotSupportedException();

  VehiclePathGrid IPathingManager.GetPathGrid(VehicleDef def)
  {
    BeforeGetPathGrid?.Invoke();
    return def == OtherDef ? OtherPathGrid : PathGrid;
  }

  VehicleRegionGridManager IPathingManager.GetRegionGridManager(VehicleDef def)
  {
    return Data.regionGridManager;
  }

  bool IPathingManager.IsPathDataSuspended(VehicleDef def) => !Updater.Enabled;

  ushort IPathGridCalculator.PathCostAt(Map map, IntVec3 cell, VehicleDef vehicleDef)
  {
    bool passable = initiallyPassable != changedCells.Contains(cell);
    return (ushort)(passable ? 1 : VehiclePathGrid.ImpassableCost);
  }

  public void SetPassable(IntVec3 cell, bool passable = true)
  {
    if (passable == initiallyPassable)
    {
      changedCells.Remove(cell);
    }
    else
    {
      changedCells.Add(cell);
    }
    PathGrid.RecalculatePerceivedPathCostAt(cell);
    OtherPathGrid.RecalculatePerceivedPathCostAt(cell);
  }

  public VehicleRegion NewRegion(IntVec3 cell, int id = 1)
  {
    VehicleRegion region = new();
    region.Init(this, Def, id, RegionGridType.Normal);
    region.extentsClose = CellRect.SingleCell(cell);
    Grid.SetRegionAt(cell, region);
    region.CountCells();
    return region;
  }

  public void Dispose()
  {
    Data.Dispose();
    OtherPathGrid.Dispose();
    PathGrid.Dispose();
  }
}
