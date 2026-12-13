using System;
using System.Collections.Generic;
using System.Threading;
using CoreLib;
using CoreLib.Collections.Concurrent;
using CoreLib.Performance;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles;

/// <summary>
/// Region dirtyer handler for recaching
/// </summary>
public class VehicleRegionDirtyer : VehicleGridManager
{
  private readonly VehicleRegionMaker regionMaker;
  private VehicleRegionGridManager regionGridManager;

  private readonly DoubleBuffer<HashSet<IntVec3>> dirtyCells;
  private readonly object dirtyCellsLock = new();

  public VehicleRegionDirtyer(IPathingManager pathing, VehicleDef createdFor, VehicleRegionMaker regionMaker) :
    base(pathing, createdFor)
  {
    this.regionMaker = regionMaker;
    dirtyCells = new DoubleBuffer<HashSet<IntVec3>>([], []);
  }

  internal Lock GraphLock { get; } = new();

  /// <summary>
  /// Any dirty cells registered
  /// </summary>
  public bool AnyDirty
  {
    get
    {
      lock (dirtyCellsLock)
      {
        return dirtyCells.Write.Count > 0;
      }
    }
  }

  internal IEnumerable<IntVec3> ConsumeDirtyCells()
  {
    HashSet<IntVec3> batch;
    lock (dirtyCellsLock)
    {
      dirtyCells.Swap();
      batch = dirtyCells.Read;
    }
    using ClearOnDispose<IntVec3> clear = new(batch);
    foreach (IntVec3 cell in batch)
    {
      yield return cell;
    }
  }

  public override void PostInit()
  {
    CacheOwnerGrids();
  }

  protected internal override void ChangeOwner(VehicleDef vehicleDef)
  {
    RemoveOwnerGrids();
    base.ChangeOwner(vehicleDef);
    CacheOwnerGrids();
  }

  private void CacheOwnerGrids()
  {
    pathing.GetPathGrid(createdFor).OnWalkabilityChanged += NotifyWalkabilityChanged;
    regionGridManager = pathing.GetRegionGridManager(createdFor);
  }

  private void RemoveOwnerGrids()
  {
    pathing.GetPathGrid(createdFor).OnWalkabilityChanged -= NotifyWalkabilityChanged;
  }

  /// <summary>
  /// Set all cells and regions to dirty status
  /// </summary>
  internal void SetAllDirty()
  {
    lock (dirtyCellsLock)
    {
      dirtyCells.Write.Clear();
      foreach (IntVec3 cell in map)
      {
        dirtyCells.Write.Add(cell);
      }
    }

    foreach (RegionGridType gridType in VehicleRegionGridManager.AllGridTypes)
    {
      foreach (VehicleRegion region in regionGridManager[gridType].AllRegionsNoRebuildInvalidAllowed)
      {
        SetRegionDirty(region, addCellsToDirtyCells: false);
      }
    }
  }

  /// <summary>
  /// Notify that the walkable status at <paramref name="cell"/> has changed.
  /// </summary>
  public void NotifyWalkabilityChanged(IntVec3 cell)
  {
    using var scope = GraphLock.EnterScope();

    int padding = Math.Max(createdFor.SizePadding, createdFor.MaxLength);
    CellRect paddingRect = CellRect.CenteredOn(cell, padding);
    foreach (IntVec3 adjCell in paddingRect)
    {
      if (!adjCell.InBounds(map))
        continue;

      CellRect chunk = VehicleRegion.ChunkAt(adjCell);
      foreach (RegionGridType gridType in VehicleRegionGridManager.AllGridTypes)
      {
        VehicleRegionGrid regionGrid = regionGridManager[gridType];
        VehicleRegion region = regionGrid.GetRegionAt(adjCell);
        if (region is { valid: true })
        {
          SetRegionDirty(region);
        }
        else
        {
          lock (dirtyCellsLock)
          {
            dirtyCells.Write.Add(adjCell);
          }
        }

        // Links check the facing cell across the chunk edge.
        foreach (IntVec3 offset in GenAdj.CardinalDirectionsAround)
        {
          IntVec3 facingCell = adjCell + offset;
          if (chunk.Contains(facingCell) || !facingCell.InBounds(map))
            continue;

          VehicleRegion facingRegion = regionGrid.GetRegionAt(facingCell);
          if (facingRegion is { valid: true })
          {
            SetRegionDirty(facingRegion);
          }
        }
      }
    }
  }

  public void NotifyThingAffectingRegionsSpawned(CellRect occupiedRect)
  {
    using var scope = GraphLock.EnterScope();

    if (pathing.IsPathDataSuspended(createdFor)) 
      return;

    foreach (IntVec3 cell in occupiedRect.ExpandedBy(createdFor.SizePadding + 1).ClipInsideMap(map))
    {
      foreach (RegionGridType gridType in VehicleRegionGridManager.AllGridTypes)
      {
        VehicleRegion region = regionGridManager[gridType].GetRegionAt(cell);
        if (region is { valid: true })
        {
          SetRegionDirty(region);
        }
      }
    }
  }

  public void NotifyThingAffectingRegionsDespawned(CellRect occupiedRect)
  {
    using var scope = GraphLock.EnterScope();

    if (pathing.IsPathDataSuspended(createdFor)) 
      return;

    foreach (IntVec3 cell in occupiedRect.ExpandedBy(createdFor.SizePadding + 1)
     .ClipInsideMap(map))
    {
      foreach (RegionGridType gridType in VehicleRegionGridManager.AllGridTypes)
      {
        VehicleRegion region = regionGridManager[gridType].GetRegionAt(cell);
        if (region is { valid: true })
        {
          SetRegionDirty(region);
        }
      }
    }
  }

  /// <summary>
  /// Set <paramref name="region"/> to dirty status, marking it for update
  /// </summary>
  private void SetRegionDirty(VehicleRegion region, bool addCellsToDirtyCells = true,
    bool dirtyLinkedRegions = false)
  {
    try
    {
      if (!region.valid) 
        return;

      region.valid = false;
      region.Room = null;

      using ListSnapshot<VehicleRegionLink> links = region.Links;
      foreach (VehicleRegionLink regionLink in links)
      {
        regionLink.Deregister(region);
        if (!regionLink.IsValid)
        {
          regionMaker.Return(regionLink);
        }

        VehicleRegion otherRegion = regionLink.GetOtherRegion(region);
        if (otherRegion != null && dirtyLinkedRegions)
        {
          SetRegionDirty(otherRegion, addCellsToDirtyCells: addCellsToDirtyCells,
            dirtyLinkedRegions: false);
        }
      }

      if (addCellsToDirtyCells)
      {
        lock (dirtyCellsLock)
        {
          foreach (IntVec3 intVec in region.Cells)
          {
            dirtyCells.Write.Add(intVec);
          }
        }
      }
    }
    catch (Exception ex)
    {
      Log.Error($"Exception thrown in SetRegionDirty. Exception={ex}");
    }
  }
}