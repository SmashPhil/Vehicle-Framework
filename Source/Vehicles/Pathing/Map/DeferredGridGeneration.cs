using System;
using System.Collections.Generic;
using System.Linq;
using CoreLib.Performance;
using JetBrains.Annotations;
using LudeonTK;
using RimWorld;
using SmashTools;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles;

public sealed class DeferredGridGeneration
{
  private const int DaysUnusedForRemoval = 3;

  private readonly VehiclePathingSystem pathing;

  private readonly GridCounter pathGridCounter = new();

  private bool PassDisabled { get; set; }

  public DeferredGridGeneration(VehiclePathingSystem pathing)
  {
    this.pathing = pathing;
  }

  private bool GridGenIsValid()
  {
    return !pathing.map.Disposed;
  }

  internal void GenerateAllPathGrids()
  {
    // We don't want this to change mid-execution, either queue all or none
    bool deferred = pathing.ThreadAvailable;
    AsyncLongOperationAction longOperation =
      deferred ? AsyncPool<AsyncLongOperationAction>.Get() : null;
    bool anyRequest = false;
    foreach (VehicleDef vehicleDef in DefDatabase<VehicleDef>.AllDefsListForReading)
    {
      if (deferred)
      {
        anyRequest |= TryAddPathGridRequest(vehicleDef, longOperation);
      }
      else
      {
        GeneratePathGridFor(vehicleDef);
      }
    }

    if (deferred)
    {
      if (anyRequest)
      {
        FinalizeAndSendLongOp(longOperation);
      }
      else
      {
        longOperation.ReturnToPool();
      }
    }
  }

  internal void GenerateAllRegionGrids()
  {
    // We don't want this to change mid-execution, either queue all or none
    bool deferred = pathing.ThreadAvailable;
    AsyncLongOperationAction longOperation =
      deferred ? AsyncPool<AsyncLongOperationAction>.Get() : null;
    bool anyRequest = false;
    foreach (VehicleDef ownerDef in pathing.GridOwners.AllOwners)
    {
      if (deferred)
      {
        anyRequest |= TryAddRegionGridRequest(ownerDef, longOperation);
      }
      else
      {
        GenerateRegionGridFor(ownerDef);
      }
    }

    if (deferred)
    {
      if (anyRequest)
      {
        FinalizeAndSendLongOp(longOperation);
      }
      else
      {
        longOperation.ReturnToPool();
      }
    }
  }

  public void RequestGridsFor(VehicleDef vehicleDef, Urgency urgency)
  {
    if (pathing.ThreadAvailable && urgency is Urgency.Deferred)
    {
      AsyncLongOperationAction longOperation = AsyncPool<AsyncLongOperationAction>.Get();
      bool anyRequest = TryAddPathGridRequest(vehicleDef, longOperation);
      anyRequest |= TryAddRegionGridRequest(vehicleDef, longOperation);

      if (anyRequest)
      {
        FinalizeAndSendLongOp(longOperation);
      }
      else
      {
        longOperation.ReturnToPool();
      }
      return;
    }
    // Urgent request needs to ensure there are no pending tear-downs enqueued to the dedicated
    // thread, otherwise this will race.
    bool drainWorkQueue = pathing.ThreadAvailable && urgency is Urgency.Urgent &&
                          pathing[vehicleDef].VehicleRegionAndRoomUpdater.State is VehicleRegionAndRoomUpdater.GridState
                            .Idle;
    using ThreadDisabler disabler = drainWorkQueue ? new ThreadDisabler(pathing.map) : null;
    GeneratePathGridFor(vehicleDef);
    GenerateRegionGridFor(vehicleDef);
  }

  private void FinalizeAndSendLongOp(AsyncLongOperationAction longOperation)
  {
    if (!longOperation.IsValid)
    {
      Trace.Fail("Trying to send long op to thread but it's already invalid.");
      longOperation.ReturnToPool();
      return;
    }

    longOperation.OnValidate += GridGenIsValid;
    pathing.dedicatedThread.Enqueue(longOperation);
  }

  /// <summary>
  /// Runs DoIncrementalPass multiple times to reach minimum days unused for removal on all unused
  /// vehicles.
  /// </summary>
  internal void DoPass()
  {
    for (int i = 0; i < DaysUnusedForRemoval; i++)
    {
      DoIncrementalPass();
    }
  }

  internal void DoPassExpectClear()
  {
    DoPass();
    Assert.IsTrue(
      DefDatabase<VehicleDef>.AllDefsListForReading.All(def =>
        !pathing[def].VehiclePathGrid.Enabled));
    Assert.IsTrue(
      DefDatabase<VehicleDef>.AllDefsListForReading.All(def => pathing[def].Suspended));
  }

  internal void DoIncrementalPass()
  {
    if (PassDisabled)
      return;

    Assert.IsTrue(pathGridCounter.Count == 0);
    foreach (Pawn pawn in pathing.map.mapPawns.AllPawns)
    {
      if (pawn is VehiclePawn vehicle)
      {
        pathGridCounter.SetUsed(vehicle.VehicleDef);
      }
    }

    foreach (Pawn pawn in Find.World.worldPawns.AllPawnsAlive)
    {
      if (pawn is VehiclePawn vehicle && vehicle.Faction.IsPlayerSafe())
      {
        pathGridCounter.SetUsed(vehicle.VehicleDef);
      }
    }

    // Release region set for vehicles not actively in use
    foreach (VehicleDef vehicleDef in DefDatabase<VehicleDef>.AllDefsListForReading)
    {
      if (!pathGridCounter.IsUsed(vehicleDef))
      {
        pathGridCounter.IncrementUnused(vehicleDef);
        if (pathGridCounter.ShouldRemoveGrid(vehicleDef))
        {
          ReleasePathGrid(vehicleDef);
        }
      }
    }

    foreach (VehicleDef vehicleDef in pathing.GridOwners.AllOwners)
    {
      TryReleaseRegionGrid(vehicleDef);
    }

    pathGridCounter.OnPassComplete();
  }

  private bool TryAddPathGridRequest(VehicleDef vehicleDef, AsyncLongOperationAction longOperation)
  {
    // Path grid has already been initialized
    if (pathing[vehicleDef].VehiclePathGrid.Enabled)
      return false;

    longOperation.OnInvoke += () => GeneratePathGridFor(vehicleDef);
    return true;
  }

  private bool TryAddRegionGridRequest(VehicleDef vehicleDef,
    AsyncLongOperationAction longOperation)
  {
    // Grid generation actions will enqueue after any pending teardowns in the case where region grids are idle.
    if (!pathing[vehicleDef].Suspended)
      return false;

    longOperation.OnInvoke += () => GenerateRegionGridFor(vehicleDef);
    return true;
  }

  private void GeneratePathGridFor(VehicleDef vehicleDef)
  {
    PathData pathData = pathing[vehicleDef];
    if (pathData.VehiclePathGrid.Enabled)
      return;

    pathData.VehiclePathGrid.RecalculateAllPerceivedPathCosts();
  }

  private void GenerateRegionGridFor(VehicleDef vehicleDef)
  {
    VehicleDef ownerDef = pathing.GridOwners.GetOwner(vehicleDef);

    // Region grid has already been initialized
    if (!pathing[vehicleDef].CanGenerate)
      return;

    PathData pathData = pathing[ownerDef];
    pathData.VehicleRegionAndRoomUpdater.Init();
    pathData.VehicleRegionAndRoomUpdater.RebuildAllVehicleRegions();
  }

  private void ReleasePathGrid(VehicleDef ownerDef)
  {
    PathData pathData = pathing[ownerDef];
    if (!pathData.VehiclePathGrid.Enabled)
      return;

    pathData.VehiclePathGrid.Release();
    TryReleaseRegionGrid(ownerDef);

#if DEBUG
    Ext_Messages.Message($"Released PathGrid for {ownerDef}", MessageTypeDefOf.SilentInput,
      time: 1f, historical: false);
#endif
  }

  private void TryReleaseRegionGrid(VehicleDef vehicleDef)
  {
    Assert.IsTrue(UnityThread.IsInMainThread);
    PathData pathData = pathing[vehicleDef];
    var regionUpdater = pathData.VehicleRegionAndRoomUpdater;

    using (pathData.VehicleRegionDirtyer.GraphLock.EnterScope())
    {
      if (pathData.VehiclePathGrid.Enabled || !pathData.IsOwner ||
          pathing.GridOwners.TryForfeitOwnership(vehicleDef) || pathData.Suspended)
      {
        return;
      }
      // If there are no vehicles left to claim ownership, we should release the region grid rather
      // than leave it in an invalid state. Disable first so no new work comes in, then release all
      // resources and clear caches once this enqueued work reaches the front of the queue.
      regionUpdater.SetIdle();
    }

    if (pathing.dedicatedThread is not { State: DedicatedThread.ThreadState.Running })
    {
      pathing.dedicatedThread?.WaitIfSuspending();
      pathing.dedicatedThread?.WaitIfTerminating();
      regionUpdater.Release();
    }
    else
    {
      AsyncLongOperationAction longOp = AsyncPool<AsyncLongOperationAction>.Get();
      longOp.OnInvoke += regionUpdater.Release;
      pathing.dedicatedThread.Enqueue(longOp);
    }
  }

  public static Urgency UrgencyFor([NotNull] Map map)
  {
    // Map just generated, the vehicle is spawning and will need the grids for validation.
    if (map.generationTick == GenTicks.TicksGame)
      return Urgency.Urgent;
    return map.ParentFaction != Faction.OfPlayer ? Urgency.Urgent : Urgency.Deferred;
  }

  public static Urgency UrgencyFor(VehiclePawn vehicle)
  {
    // Non-player factions need grid urgently for incidents
    return vehicle.Faction is not { IsPlayer: true } ? Urgency.Urgent : Urgency.Deferred;
  }

  public static Urgency UrgencyFor(Map map, VehiclePawn vehicle)
  {
    Urgency mapUrgency = UrgencyFor(map);
    if (mapUrgency == Urgency.Urgent)
      return mapUrgency;
    Urgency vehicleUrgency = UrgencyFor(vehicle);
    if (vehicleUrgency == Urgency.Urgent)
      return vehicleUrgency;
    return Ext_Enum.Max(mapUrgency, vehicleUrgency);
  }

  [DebugAction(VehicleHarmony.VehiclesLabel, "Force Remove Unused Regions")]
  private static void DoPassOnAllMaps()
  {
    foreach (Map map in Find.Maps)
    {
      VehiclePathingSystem mapping = map.GetCachedMapComponent<VehiclePathingSystem>();
      mapping.deferredGridGeneration.DoPass();
    }
  }

  private class GridCounter
  {
    private readonly Dictionary<VehicleDef, int> countdownToRemoval = [];
    private readonly HashSet<VehicleDef> activelyUsed = [];

    public int Count => activelyUsed.Count;

    public bool IsUsed(VehicleDef vehicleDef)
    {
      return activelyUsed.Contains(vehicleDef);
    }

    public void SetUsed(VehicleDef vehicleDef)
    {
      countdownToRemoval.Remove(vehicleDef);
      activelyUsed.Add(vehicleDef);
    }

    public void IncrementUnused(VehicleDef vehicleDef)
    {
      Assert.IsFalse(activelyUsed.Contains(vehicleDef));
      countdownToRemoval.TryAdd(vehicleDef, 0);
      countdownToRemoval[vehicleDef]++;
    }

    /// <returns>VehicleDef grid has been unused past threshold and can be removed.</returns>
    public bool ShouldRemoveGrid(VehicleDef vehicleDef)
    {
      // Remove when exceeds days unused
      return countdownToRemoval[vehicleDef] >= DaysUnusedForRemoval;
    }

    public void OnPassComplete()
    {
      activelyUsed.Clear();
    }
  }

  public readonly struct PassDisabler : IDisposable
  {
    private readonly DeferredGridGeneration gridGeneration;

    public PassDisabler(DeferredGridGeneration gridGeneration)
    {
      this.gridGeneration = gridGeneration;
      this.gridGeneration.PassDisabled = true;
    }

    void IDisposable.Dispose()
    {
      gridGeneration.PassDisabled = false;
    }
  }

  // Descending order of priority (Urgent > Deferred)
  public enum Urgency
  {
    Deferred, // Queue request to thread
    None, // TODO 1.8 - Remove, bumped above Deferred since None now gives Urgent behavior by default.
    Urgent, // Generate immediately
  }
}