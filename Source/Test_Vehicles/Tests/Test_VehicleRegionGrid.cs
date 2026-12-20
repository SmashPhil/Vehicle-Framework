using System.Collections.Generic;
using System.Linq;
using CoreLib.Performance;
using DevTools.Testing;
using HarmonyLib;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.RegionGeneration)]
[TestDescription("Region cell storage, valid-region queries, and grid lifecycle.")]
internal sealed class Test_VehicleRegionGrid : RegionTestFixture
{
  [Test]
  [TestDescription("The grid exposes the region source supplied to its constructor.")]
  private void ConstructorKeepsSource()
  {
    IRegionSource source = new RegionSourceNormal();
    VehicleRegionGrid grid = new(Context, Context.Def, source);

    Expect.ReferencesAreEqual(source, grid.Source);
  }

  [Test]
  [TestDescription("Initializing a grid allocates one slot per map cell.")]
  private void InitCreatesMapSizedGrid()
  {
    VehicleRegionGrid grid = new(Context, Context.Def, Context.Grid.Source);
    grid.Init(Context.Updater);

    Expect.AreEqual(Context.Map.cellIndices.NumGridCells, grid.DirectGrid.Length);
  }

  [Test]
  [TestDescription("Initializing an active grid preserves its existing allocation.")]
  private void InitPreservesActiveGrid()
  {
    VehicleRegion[] original = Context.Grid.DirectGrid;

    Context.Grid.Init(Context.Updater);

    Expect.ReferencesAreEqual(original, Context.Grid.DirectGrid);
  }

  [Test]
  [TestDescription("A released grid no longer exposes a cell array.")]
  private void ReleaseDropsCellArray()
  {
    Context.Grid.Release();

    Expect.IsNull(Context.Grid.DirectGrid);
  }

  [Test]
  [TestDescription("Releasing the grid removes its room registrations.")]
  private void ReleaseClearsRooms()
  {
    Context.Grid.allRooms.Add(new VehicleRoom(Context.Def));

    Context.Grid.Release();

    Expect.IsEmpty(Context.Grid.allRooms);
  }

  [Test]
  [TestDescription("A cell lookup reads the region assigned through the index overload.")]
  private void GetRegionAtCellReadsIndexedWrite()
  {
    int index = Context.Map.cellIndices.CellToIndex(Context.Cell);
    VehicleRegion region = new();
    Context.Grid.SetRegionAt(index, region);

    Expect.ReferencesAreEqual(region, Context.Grid.GetRegionAt(Context.Cell));
  }

  [Test]
  [TestDescription("An index lookup reads the region assigned through the cell overload.")]
  private void GetRegionAtIndexReadsCellWrite()
  {
    VehicleRegion region = Context.NewRegion(Context.Cell);
    int index = Context.Map.cellIndices.CellToIndex(Context.Cell);

    Expect.ReferencesAreEqual(region, Context.Grid.GetRegionAt(index));
  }

  [Test]
  [TestDescription("Assigning null removes the region from the addressed cell.")]
  private void SetRegionAtClearsCell()
  {
    Context.NewRegion(Context.Cell);

    Context.Grid.SetRegionAt(Context.Cell, null);

    Expect.IsNull(Context.Grid.GetRegionAt(Context.Cell));
  }

  [Test]
  [TestDescription("A valid lookup excludes invalid regions when rebuilding is disabled.")]
  private void GetValidRegionAtRejectsInvalidRegion()
  {
    Context.NewRegion(Context.Cell).valid = false;

    Expect.IsNull(Context.Grid.GetValidRegionAt(Context.Cell, rebuild: false));
  }

  [Test]
  [TestDescription("A valid-region lookup rejects cells outside the map.")]
  [ErrorsAllowed("Tried to get valid vehicle region.*out of bounds")]
  private void GetValidRegionAtRejectsOutOfBoundsCell()
  {
    Expect.IsNull(Context.Grid.GetValidRegionAt(new IntVec3(-1, 0, 0)));
  }

  [Test]
  [TestDescription("A valid lookup can rebuild a pending region on demand.")]
  private void GetValidRegionAtRebuildsOnDemand()
  {
    Context.SetPassable(Context.Cell);

    Expect.IsNotNull(Context.Grid.GetValidRegionAt(Context.Cell));
  }

  [Test]
  [TestDescription(
    "Blocking and reopening a chunk rebuilds on lookup, clears stale regions, and reuses pooled objects.")]
  private void GetValidRegionAtRebuildsBlockedAndReopenedChunk(
    [ParametersSource(typeof(Test_MapTest), nameof(Test_MapTest.VehicleSizes))] IntVec2 size)
  {
    using TransientDef<VehicleDef> def = VehicleGroup.CreateVehicleDef(new VehicleGroup.MockSettings { size = size });
    using RegionTestContext context = new(Context.Map, def.Def, initiallyPassable: true);
    CellRect area = VehicleRegion.ChunkAt(context.Cell).ContractedBy(def.Def.SizePadding);
    context.Updater.RebuildAllVehicleRegions();
    Assert.IsNotNull(context.Grid.GetValidRegionAt(area.CenterCell, rebuild: false));

#if DEBUG
    // Changing a span can rent a replacement link before returning the old one.
    const int PreWarmRegions = 9;
    int gridCount = VehicleRegionGridManager.AllGridTypes.Length;
    AccessTools.FieldRefAccess<VehicleRegionMaker, ObjectPool<VehicleRegion>>("regionPool")
     .Invoke(context.Maker).PreWarm(PreWarmRegions * gridCount);
    AccessTools.FieldRefAccess<VehicleRegionLinkDatabase, ObjectPool<VehicleRegionLink>>("linkPool")
     .Invoke(context.Maker.linkDatabase).PreWarm(PreWarmRegions * 4 * gridCount);
    using var regionCount = new ObjectCountWatcher<VehicleRegion>();
    using var linkCount = new ObjectCountWatcher<VehicleRegionLink>();
#endif

    SetPassable(false);
    Expect.IsNull(context.Grid.GetValidRegionAt(area.CenterCell));
    Expect.IsFalse(context.Dirtyer.AnyDirty);
    foreach (IntVec3 cell in area)
      Expect.IsNull(context.Grid.GetValidRegionAt(cell, rebuild: false));
    Expect.IsFalse(context.Grid.AnyInvalidRegions);

    SetPassable(true);
    VehicleRegion reopened = context.Grid.GetValidRegionAt(area.CenterCell);
    Assert.IsNotNull(reopened);
    Expect.IsFalse(context.Dirtyer.AnyDirty);
    foreach (IntVec3 cell in area)
      Expect.ReferencesAreEqual(reopened, context.Grid.GetValidRegionAt(cell, rebuild: false));
    Expect.IsFalse(context.Grid.AnyInvalidRegions);

#if DEBUG
    Expect.AreEqual(0, regionCount.Count, "Regions instantiated during rebuild.");
    Expect.AreEqual(0, linkCount.Count, "Links instantiated during rebuild.");
#endif
    return;

    void SetPassable(bool passable)
    {
      foreach (IntVec3 cell in area)
        context.SetPassable(cell, passable);
      Assert.IsTrue(context.Dirtyer.AnyDirty);
    }
  }

  [Test]
  [TestDescription("The non-rebuilding enumeration yields an invalid region only once across its cells.")]
  private void EnumerateRegionsDeduplicatesInvalidRegion()
  {
    VehicleRegion region = Context.NewRegion(Context.Cell);
    Context.Grid.SetRegionAt(Context.Cell + IntVec3.North, region);
    region.valid = false;

    Expect.AreEqual(region, Context.Grid.AllRegionsNoRebuildInvalidAllowed.Single());
  }

  [Test]
  [TestDescription("The non-rebuilding enumeration is empty while the updater is disabled.")]
  private void EnumerateRegionsSkipsDisabledGrid()
  {
    Context.NewRegion(Context.Cell);
    Context.Updater.SetIdle();

    Expect.IsEmpty(Context.Grid.AllRegionsNoRebuildInvalidAllowed);
  }

  [Test]
  [TestDescription("GetAllRegions collects valid regions and skips invalid regions.")]
  private void GetAllRegionsFiltersInvalidRegions()
  {
    VehicleRegion valid = Context.NewRegion(Context.Cell);
    Context.NewRegion(Context.Cell + IntVec3.North).valid = false;
    List<VehicleRegion> result = [];

    Context.Grid.GetAllRegions(result);

    Expect.AreEqual(valid, result.Single());
  }

  [Test]
  [TestDescription("AnyInvalidRegions detects an invalid region still held in the grid.")]
  private void DetectsInvalidRegion()
  {
    Context.NewRegion(Context.Cell).valid = false;

    Expect.IsTrue(Context.Grid.AnyInvalidRegions);
  }

  [Test]
  [TestDescription("Clearing a region removes every cell that refers to that region.")]
  private void ClearFromGridRemovesRegionCells()
  {
    IntVec3 first = Context.Cell;
    IntVec3 second = first + IntVec3.North;
    VehicleRegion region = Context.NewRegion(first);
    Context.Grid.SetRegionAt(second, region);
    region.extentsClose = new CellRect(first.x, first.z, 1, 2);

    Context.Grid.ClearFromGrid(region);

    Expect.IsEmpty(Context.Grid.AllRegionsNoRebuildInvalidAllowed);
  }

  [Test]
  [TestDescription("Incremental cleanup removes an invalid entry in the scanned cells.")]
  [ErrorsAllowed("Cleaning region which should have already been returned to pool")]
  private void UpdateCleanRemovesInvalidRegion()
  {
    Context.Grid.SetRegionAt(0, new VehicleRegion { valid = false });

    Context.Grid.UpdateClean();

    Expect.IsNull(Context.Grid.GetRegionAt(0));
  }

  [Test]
  [TestDescription("Incremental cleanup leaves a valid entry in the scanned cells.")]
  private void UpdateCleanPreservesValidRegion()
  {
    VehicleRegion valid = new();
    Context.Grid.SetRegionAt(0, valid);

    Context.Grid.UpdateClean();

    Expect.ReferencesAreEqual(valid, Context.Grid.GetRegionAt(0));
  }

  [Test]
  [TestDescription("Drawing debug rooms on an empty grid does not create any regions.")]
  private void DebugDrawDoesNotPopulateEmptyGrid()
  {
    Context.Grid.DebugDraw(DebugRegionType.Rooms);

    Expect.IsEmpty(Context.Grid.AllRegionsNoRebuildInvalidAllowed);
  }

  [Test]
  [TestDescription("Drawing GUI labels on an empty grid does not create any regions.")]
  private void DebugOnGUIHasNoRegionToLabel()
  {
    Context.Grid.DebugOnGUI(DebugRegionType.References);

    Expect.IsEmpty(Context.Grid.AllRegionsNoRebuildInvalidAllowed);
  }
}
