using System.Collections.Generic;
using System.Threading;
using CoreLib;
using SmashTools;
using SmashTools.Performance;
using UnityEngine;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles;

/// <summary>
/// Region and room update handler
/// </summary>
public class VehicleRegionAndRoomUpdater : VehicleGridManager
{
  private readonly Lock rebuildLock;
  private readonly List<VehicleRegion> newRegions = [];
  private readonly List<VehicleRegion> currentRegionGroup = [];

  private readonly HashSet<VehicleRoom> reusedOldRooms = [];

  private readonly VehicleRegionDirtyer regionDirtyer;

  private VehiclePathGrid pathGrid;
  private VehicleRegionGridManager regionGridManager;
  private volatile bool initialized;
  private volatile bool updatingRegion;
  private int state = (int)GridState.Disabled;

  public VehicleRegionAndRoomUpdater(IPathingManager pathing, VehicleDef createdFor,
    VehicleRegionDirtyer regionDirtyer) : base(pathing, createdFor)
  {
    this.regionDirtyer = regionDirtyer;
    rebuildLock = regionDirtyer.GraphLock;
  }

  /// <summary>
  /// Updater has been initialized
  /// </summary>
  public bool Initialized => initialized;

  /// <summary>
  /// Updater is currently updating dirty regions
  /// </summary>
  public bool UpdatingRegion => updatingRegion;

  /// <summary>
  /// Updater has finished initial build
  /// </summary>
  public bool Enabled => State is GridState.Enabled;

  public GridState State => (GridState)Volatile.Read(ref state);

  /// <summary>
  /// Anything in RegionGrid that needs to be rebuilt
  /// </summary>
  public bool AnythingToRebuild
  {
    get
    {
      if (UpdatingRegion || !Enabled)
        return false;

      return !Initialized || regionDirtyer.AnyDirty;
    }
  }

  public override void PostInit()
  {
    regionGridManager = pathing.GetRegionGridManager(createdFor);
    pathGrid = pathing.GetPathGrid(createdFor);
  }

  protected internal override void ChangeOwner(VehicleDef newOwner)
  {
    base.ChangeOwner(newOwner);
    pathGrid = pathing.GetPathGrid(createdFor);
  }

  // TODO 1.8 - Set internal
  public void Init()
  {
    lock (rebuildLock)
    {
      if (State is not GridState.Disabled)
      {
        Trace.Fail("Initializing region and room updater which has already been enabled.");
        return;
      }
      if (!pathGrid.Enabled && !pathing.GridOwners.TryForfeitOwnership(createdFor))
      {
        Trace.Fail("Trying to initialize region grids with no vehicle to claim ownership.");
        return;
      }

      regionGridManager.Init(this);
      Volatile.Write(ref state, (int)GridState.Enabled);
    }
  }

  internal void Release()
  {
    lock (rebuildLock)
    {
      initialized = false;
      regionGridManager.Release();
      Volatile.Write(ref state, (int)GridState.Disabled);
    }
  }

  internal void SetIdle()
  {
    Assert.IsTrue(LongEventUtils.InMainOrEventThread);
    // We should only 'downgrade' states, i.e. Enabled -> Idle -> Disabled, so a disabled state should not
    // be able to shift 'up' to an idle state, which would allow generating the region grid on-demand.
    Interlocked.CompareExchange(ref state, (int)GridState.Idle, (int)GridState.Enabled);
  }

  /// <summary>
  /// Rebuild all regions
  /// </summary>
  public void RebuildAllVehicleRegions()
  {
    lock (rebuildLock)
    {
      if (!Enabled)
      {
        Log.Warning(
          $"Called RebuildAllVehicleRegions but VehicleRegionAndRoomUpdater is disabled. " +
          $"VehicleRegions won't be rebuilt. StackTrace: {StackTraceUtility.ExtractStackTrace()}");
        return;
      }

      RebuildRegions(rebuildAll: true, clean: false);
    }
  }

  /// <summary>
  /// Rebuild all regions on the map and generate associated rooms
  /// </summary>
  public void TryRebuildVehicleRegions()
  {
    TryRebuildVehicleRegions(clean: false);
  }

  internal void TryRebuildVehicleRegions(bool clean)
  {
    if (!rebuildLock.TryEnter())
      return;

    try
    {
      RebuildRegions(rebuildAll: false, clean);
    }
    finally
    {
      rebuildLock.Exit();
    }
  }

  private void RebuildRegions(bool rebuildAll, bool clean)
  {
    if (UpdatingRegion || !Enabled || (!rebuildAll && Initialized && !regionDirtyer.AnyDirty))
      return;

    updatingRegion = true;
    try
    {
      if (clean)
      {
        foreach (RegionGridType gridType in VehicleRegionGridManager.AllGridTypes)
        {
          regionGridManager[gridType].UpdateClean();
        }
      }
      if (rebuildAll || !Initialized)
      {
        regionDirtyer.SetAllDirty();
      }

      RegenerateNewVehicleRegions();
      CreateOrUpdateVehicleRooms();
      foreach (VehicleRegion region in newRegions)
      {
        if (region.Room != null)
          region.Publish();
      }
      initialized = true;
    }
    finally
    {
      updatingRegion = false;
    }
  }

  /// <summary>
  /// Generate regions with dirty cells
  /// </summary>
  private void RegenerateNewVehicleRegions()
  {
    newRegions.Clear();
    regionGridManager.RegenerateDirtyRegions(newRegions);
  }

  /// <summary>
  /// Update procedure for Rooms associated with Vehicle based regions
  /// </summary>
  private void CreateOrUpdateVehicleRooms()
  {
    using ClearOnDispose<VehicleRoom> cod = new(reusedOldRooms);
    int numRegionGroups = CombineNewRegions();
    CreateOrAttachToExistingRooms(numRegionGroups);
    CombineNewAndReusedRooms();
  }

  /// <summary>
  /// Combine rooms together with room group criteria met
  /// </summary>
  private void CombineNewAndReusedRooms()
  {
    int count = 0;
    foreach (VehicleRegion region in newRegions)
    {
      if (region.newRegionGroupIndex >= 0)
        continue;

      VehicleRegionTraverser.FloodAndSetNewRegionIndex(region, count);
      count++;
    }
  }

  /// <summary>
  /// Create new room or attach to existing room with predetermined number of region groups
  /// </summary>
  /// <param name="numRegionGroups"></param>
  private void CreateOrAttachToExistingRooms(int numRegionGroups)
  {
    for (int i = 0; i < numRegionGroups; i++)
    {
      currentRegionGroup.Clear();
      foreach (VehicleRegion newRegion in newRegions)
      {
        if (newRegion.newRegionGroupIndex == i)
        {
          currentRegionGroup.Add(newRegion);
        }
      }

      VehicleRegion firstRegion = currentRegionGroup[0];
      if (!firstRegion.type.AllowsMultipleRegionsPerDistrict())
      {
        if (currentRegionGroup.Count != 1)
        {
          Log.Error(
            "Region type doesn't allow multiple regions per room but there are >1 regions in this group.");
        }

        VehicleRoom portalRoom = VehicleRoom.MakeNew(pathing, createdFor, firstRegion.GridType);
        firstRegion.Room = portalRoom;
        continue;
      }

      VehicleRoom room = FindCurrentRegionGroupNeighborWithMostRegions(out bool multipleOldNeighborRooms);
      if (room is null)
      {
        room = VehicleRoom.MakeNew(pathing, createdFor, firstRegion.GridType);
        VehicleRegionTraverser.FloodAndSetRooms(pathing, firstRegion, createdFor, room);
      }
      else if (!multipleOldNeighborRooms)
      {
        foreach (VehicleRegion region in currentRegionGroup)
        {
          region.Room = room;
        }

        reusedOldRooms.Add(room);
      }
      else
      {
        VehicleRegionTraverser.FloodAndSetRooms(pathing, currentRegionGroup[0], createdFor, room);
        reusedOldRooms.Add(room);
      }
    }
  }

  /// <summary>
  /// Combine regions that meet region group criteria
  /// </summary>
  private int CombineNewRegions()
  {
    int count = 0;
    foreach (VehicleRegion region in newRegions)
    {
      if (region.newRegionGroupIndex >= 0)
        continue;

      VehicleRegionTraverser.FloodAndSetNewRegionIndex(region, count);
      count++;
    }
    return count;
  }

  /// <summary>
  /// Find neighboring region group with most regions
  /// </summary>
  /// <param name="multipleOldNeighborRooms"></param>
  private VehicleRoom FindCurrentRegionGroupNeighborWithMostRegions(
    out bool multipleOldNeighborRooms)
  {
    multipleOldNeighborRooms = false;
    VehicleRoom room = null;
    foreach (VehicleRegion root in currentRegionGroup)
    {
      foreach (VehicleRegion region in root.NeighborsOfSameType)
      {
        if (region.Room == null || reusedOldRooms.Contains(region.Room))
          continue;

        if (room == null)
        {
          room = region.Room;
        }
        else if (region.Room != room)
        {
          multipleOldNeighborRooms = true;
          if (region.Room.RegionCount > room.RegionCount)
          {
            room = region.Room;
          }
        }
      }
    }
    return room;
  }

  public enum GridState
  {
    Disabled,
    Idle,
    Enabled,
  }
}