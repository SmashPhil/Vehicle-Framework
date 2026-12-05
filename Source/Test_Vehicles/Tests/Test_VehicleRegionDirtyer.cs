using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DevTools.Testing;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing)]
[TestDescription("Walkability and thing notifications, dirty-cell consumption, and ownership changes.")]
internal sealed class Test_VehicleRegionDirtyer : RegionTestFixture
{
  [Test]
  [TestDescription("A new dirtyer has no queued cells.")]
  private void StartsClean()
  {
    Expect.IsFalse(Context.Dirtyer.AnyDirty);
  }

  [Test]
  [TestDescription("A walkability change queues the affected cell even when it has no region.")]
  private void NotifyWalkabilityChangedQueuesEmptyCell()
  {
    Context.Dirtyer.NotifyWalkabilityChanged(Context.Cell);

    Expect.AreEqual(Context.Cell, Context.Dirtyer.ConsumeDirtyCells().Single());
  }

  [Test]
  [TestDescription("A walkability change invalidates the region at the affected cell.")]
  private void NotifyWalkabilityChangedInvalidatesRegion()
  {
    VehicleRegion region = Context.NewRegion(Context.Cell);

    Context.Dirtyer.NotifyWalkabilityChanged(Context.Cell);

    Expect.IsFalse(region.valid);
  }

  [Test]
  [TestDescription("Finishing the dirty-cell enumeration consumes its queued work.")]
  private void ConsumeDirtyCellsDrainsQueue()
  {
    Context.Dirtyer.NotifyWalkabilityChanged(Context.Cell);

    _ = Context.Dirtyer.ConsumeDirtyCells().ToArray();

    Expect.IsFalse(Context.Dirtyer.AnyDirty);
  }

  [Test, TestCategory(TestCategoryNames.Multithreading)]
  [TestDescription("A new notification for a cell already yielded by an active drain is available to the next drain.")]
  private void RedirtiedCellSurvivesActiveDrain()
  {
    IntVec3 cell = Context.Cell;
    Context.Dirtyer.NotifyWalkabilityChanged(cell);
    Task refresh;
    using (IEnumerator<IntVec3> drain = Context.Dirtyer.ConsumeDirtyCells().GetEnumerator())
    {
      Assert.IsTrue(drain.MoveNext());
      Assert.AreEqual(cell, drain.Current);

      // The consumer has processed the cell once. Refresh it before the consumer closes its batch.
      refresh = Task.Run(() => Context.Dirtyer.NotifyWalkabilityChanged(cell));
      // A drain that serializes notifications may hold the producer until this batch closes.
      _ = refresh.Wait(TimeSpan.FromSeconds(2));
      while (drain.MoveNext())
      {
      }
    }
    refresh.GetAwaiter().GetResult();

    Expect.Any(Context.Dirtyer.ConsumeDirtyCells(), next => next == cell);
  }

  [Test]
  [TestDescription("Post-initialization subscribes the dirtyer to its owner's path grid.")]
  private void PostInitReceivesPathGridWalkabilityChanges()
  {
    Context.SetPassable(Context.Cell);

    Expect.IsTrue(Context.Dirtyer.AnyDirty);
  }

  [Test]
  [TestDescription("Flushing a captured path-cost change applies it and invalidates the affected region.")]
  private void FlushingCapturedPathCostsInvalidatesRegion()
  {
    IntVec3 cell = Context.Cell;
    Context.SetPassable(cell);
    Context.Updater.TryRebuildVehicleRegions();
    VehicleRegion region = Context.Grid.GetValidRegionAt(cell, rebuild: false);
    Assert.IsNotNull(region);
    Assert.IsFalse(Context.Dirtyer.AnyDirty);

    using GridDebouncer debouncer = new(Context.Map, [Context.PathGrid]);
    Context.SetPassable(cell, passable: false);

    Assert.IsTrue(Context.PathGrid.WalkableFast(cell), "Capture should defer the path-cost update.");
    Assert.IsTrue(region.valid, "Capture should defer region invalidation.");

    debouncer.ExecuteAll();

    Expect.IsFalse(Context.PathGrid.WalkableFast(cell), "Flushing should apply the captured path cost.");
    Expect.IsFalse(region.valid, "Flushing should notify the region dirtyer.");
  }

  [Test, TestCategory(TestCategoryNames.Multithreading)]
  [TestDescription("A newly initialized path grid is enabled only after its full cost grid is populated.")]
  private void PathGridStaysDisabledUntilInitialFillCompletes()
  {
    using VehiclePathGrid pathGrid = new(Context, Context.Def, Context);
    Assert.IsFalse(pathGrid.Enabled);

    TimeSpan timeout = TimeSpan.FromSeconds(10);
    using ManualResetEventSlim firstWrite = new();
    using ManualResetEventSlim resumeFill = new();
    int writes = 0;
    pathGrid.OnWritingToGrid += () =>
    {
      if (++writes != 1)
        return;

      firstWrite.Set();
      if (!resumeFill.Wait(timeout))
        throw new TimeoutException("The initial path-grid fill was not released.");
    };

    Task fill = Task.Run(pathGrid.RecalculateAllPerceivedPathCosts);
    try
    {
      Assert.IsTrue(firstWrite.Wait(timeout), "The path grid did not begin writing costs.");
      Expect.IsFalse(pathGrid.Enabled, "The path grid reported readiness before its first cost write.");
    }
    finally
    {
      resumeFill.Set();
      fill.GetAwaiter().GetResult();
    }

    Expect.IsTrue(pathGrid.Enabled, "The populated path grid should be enabled.");
    Expect.AreEqual(Context.Map.cellIndices.NumGridCells, writes);
    Expect.IsFalse(pathGrid.WalkableFast(Context.Map.cellIndices.NumGridCells - 1));
  }

  [Test]
  [TestDescription("A complete invalidation queues each map cell.")]
  private void SetAllDirtyQueuesWholeMap()
  {
    Context.Dirtyer.SetAllDirty();

    Expect.AreEqual(Context.Map.cellIndices.NumGridCells, Context.Dirtyer.ConsumeDirtyCells().Count());
  }

  [Test]
  [TestDescription("A complete invalidation invalidates existing regions.")]
  private void SetAllDirtyInvalidatesExistingRegions()
  {
    VehicleRegion region = Context.NewRegion(Context.Cell);

    Context.Dirtyer.SetAllDirty();

    Expect.IsFalse(region.valid);
  }

  [Test]
  [TestDescription("Spawning a region-affecting thing invalidates a region beside its footprint.")]
  private void NotifySpawnInvalidatesAdjacentRegion()
  {
    VehicleRegion region = Context.NewRegion(Context.Cell + IntVec3.North);

    Context.Dirtyer.NotifyThingAffectingRegionsSpawned(CellRect.SingleCell(Context.Cell));

    Expect.IsFalse(region.valid);
  }

  [Test]
  [TestDescription("Despawning a region-affecting thing invalidates a region beside its footprint.")]
  private void NotifyDespawnInvalidatesAdjacentRegion()
  {
    VehicleRegion region = Context.NewRegion(Context.Cell + IntVec3.North);

    Context.Dirtyer.NotifyThingAffectingRegionsDespawned(CellRect.SingleCell(Context.Cell));

    Expect.IsFalse(region.valid);
  }

  [Test]
  [TestDescription("Thing notifications leave regions alone while their updater is disabled.")]
  private void ThingNotificationSkipsSuspendedGrid([Parameters(true, false)] bool spawned)
  {
    VehicleRegion region = Context.NewRegion(Context.Cell);
    Context.Updater.SetIdle();
    CellRect footprint = CellRect.SingleCell(Context.Cell);

    if (spawned)
      Context.Dirtyer.NotifyThingAffectingRegionsSpawned(footprint);
    else
      Context.Dirtyer.NotifyThingAffectingRegionsDespawned(footprint);

    Expect.IsTrue(region.valid);
  }

  [Test]
  [TestDescription("A walkability change on the new owner grid still invalidates the shared region.")]
  private void OwnershipTransferKeepsWalkabilitySubscription()
  {
    Context.SetPassable(Context.Cell);
    Context.Updater.TryRebuildVehicleRegions();
    VehicleRegion region = Context.Grid.GetValidRegionAt(Context.Cell, rebuild: false);
    Assert.IsNotNull(region);
    Context.PathGrid.Release();
    Context.Data.ChangeOwner(Context.OtherDef);

    Context.SetPassable(Context.Cell, false);

    Expect.IsFalse(region.valid);
  }

  [Test]
  [TestDescription("Changing a corridor end updates the region at the center of a long vehicle footprint.")]
  private void WalkabilityChangeUpdatesFootprintCenter([Parameters(false, true)] bool endPassable)
  {
    Context.Def.size = new IntVec2(1, 3);
    IntVec3 center = Context.Cell;
    IntVec3 end = center + IntVec3.North;
    Context.SetPassable(center + IntVec3.South);
    Context.SetPassable(center);
    Context.SetPassable(end, passable: !endPassable);
    Context.Updater.TryRebuildVehicleRegions();

    Assert.IsNull(Context.Grid.GetValidRegionAt(end, rebuild: false), "The end tile cannot fit the vehicle by itself.");
    Assert.AreEqual(!endPassable, Context.Grid.GetValidRegionAt(center, rebuild: false) != null);

    Context.SetPassable(end, passable: endPassable);
    Context.Updater.TryRebuildVehicleRegions();

    Expect.AreEqual(endPassable, Context.Grid.GetValidRegionAt(center, rebuild: false) != null,
      "The center region should match whether the vehicle still fits in the corridor.");
  }

  [Test]
  [TestDescription("Changing a footprint tile shortens a north-south region link while preserving the remaining crossing.")]
  private void WalkabilityChangeShortensNorthSouthLink(
    [ParametersSource(typeof(Test_MapTest), nameof(Test_MapTest.VehicleSizes))] IntVec2 size)
  {
    VehicleDef vehicleDef = Context.Def;
    vehicleDef.size = size;
    CellRect chunk = VehicleRegion.ChunkAt(Context.Cell);
    IntVec3 north = new(Context.Cell.x, 0, chunk.minZ);
    IntVec3 south = north + IntVec3.South;
    int padding = vehicleDef.MaxLength;
    CellRect opening = new()
    {
      minX = chunk.minX - padding,
      maxX = chunk.maxX + padding,
      minZ = south.z - padding,
      maxZ = north.z + padding
    };
    foreach (IntVec3 cell in opening)
    {
      Context.SetPassable(cell);
    }
    Context.Updater.TryRebuildVehicleRegions();

    // Pick an outer tile shared by both distinct rotations so just one side loses its placement.
    CellRect vertical = vehicleDef.VehicleRect(IntVec3.Zero, Rot4.North);
    CellRect horizontal = vehicleDef.VehicleRect(IntVec3.Zero, Rot4.East);
    int northOffset = Math.Min(vertical.maxZ, horizontal.maxZ);
    int southOffset = Math.Max(vertical.minZ, horizontal.minZ);
    bool blockNorth = northOffset >= -southOffset;
    IntVec3 blockedAnchor = blockNorth ? north : south;
    IntVec3 oppositeAnchor = blockNorth ? south : north;
    IntVec3 changedCell = new(north.x, 0, blockedAnchor.z + (blockNorth ? northOffset : southOffset));

    int crossingX = chunk.minX;
    int originalLength = SharedSpanLength();
    Assert.AreEqual(VehicleRegion.ChunkSize, originalLength, "The initial opening should span the chunk.");
    Assert.IsNotNull(Context.Grid.GetValidRegionAt(blockedAnchor, rebuild: false));

    Context.SetPassable(changedCell, passable: false);
    Context.Updater.TryRebuildVehicleRegions();

    Expect.IsNull(Context.Grid.GetValidRegionAt(blockedAnchor, rebuild: false));
    Assert.IsNotNull(Context.Grid.GetValidRegionAt(oppositeAnchor, rebuild: false));
    int remainingLength = SharedSpanLength();
    Expect.IsTrue(remainingLength > 0 && remainingLength < originalLength,
      "The surviving crossing should use a shorter link shared by both current regions.");

    int SharedSpanLength()
    {
      IntVec3 crossing = new(crossingX, 0, north.z);
      VehicleRegion northRegion = Context.Grid.GetValidRegionAt(crossing, rebuild: false);
      VehicleRegion southRegion = Context.Grid.GetValidRegionAt(crossing + IntVec3.South, rebuild: false);
      Assert.IsNotNull(northRegion);
      Assert.IsNotNull(southRegion);
      using var links = northRegion.Links;
      foreach (VehicleRegionLink link in links)
      {
        if (link.LinksRegions(northRegion, southRegion) && link.span.root.z == crossing.z &&
          crossing.x >= link.span.root.x && crossing.x < link.span.root.x + link.span.length)
        {
          return link.span.length;
        }
      }
      return 0;
    }
  }

  [Test]
  [TestDescription("Changing terrain at a chunk boundary keeps the remaining opening linked on both sides.")]
  private void BoundaryWalkabilityChangePreservesRemainingLink()
  {
    CellRect chunk = VehicleRegion.ChunkAt(Context.Cell);
    IntVec3 left = new(chunk.maxX, 0, Context.Cell.z);
    IntVec3 right = left + IntVec3.East;
    Context.SetPassable(left);
    Context.SetPassable(right);
    Context.SetPassable(left + IntVec3.North);
    Context.SetPassable(right + IntVec3.North);
    Context.Updater.TryRebuildVehicleRegions();
    Assert.IsTrue(ConnectedAcrossBoundary());

    Context.SetPassable(right + IntVec3.North, false);
    Context.Updater.TryRebuildVehicleRegions();

    Expect.IsTrue(ConnectedAcrossBoundary());

    bool ConnectedAcrossBoundary()
    {
      VehicleRegion west = Context.Grid.GetValidRegionAt(left, rebuild: false);
      VehicleRegion east = Context.Grid.GetValidRegionAt(right, rebuild: false);
      Assert.IsNotNull(west);
      Assert.IsNotNull(east);
      using var links = west.Links;
      return links.items.Any(link => link.LinksRegions(west, east));
    }
  }
}
