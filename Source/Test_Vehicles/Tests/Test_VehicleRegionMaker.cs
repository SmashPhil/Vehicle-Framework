using System;
using System.Linq;
using DevTools.Testing;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.RegionGeneration)]
[TestDescription("Region generation from a root, chunk boundaries, link creation, and pool returns.")]
internal sealed class Test_VehicleRegionMaker : RegionTestFixture
{
  [Test]
  [TestDescription("A blocked root reports that no region can be created.")]
  private void TryGenerateRegionFromRejectsBlockedRoot()
  {
    VehicleRegion region = null;

    Expect.AreEqual(RegionResult.NoRegion,
      Context.Maker.TryGenerateRegionFrom(Context.Cell, RegionGridType.Normal, ref region));
  }

  [Test]
  [TestDescription("The initialized maker generates a normal region from a passable root.")]
  private void TryGenerateRegionFromAcceptsPassableRoot()
  {
    Context.SetPassable(Context.Cell);
    VehicleRegion region = null;

    Expect.AreEqual(RegionResult.Success,
      Context.Maker.TryGenerateRegionFrom(Context.Cell, RegionGridType.Normal, ref region));
  }

  [Test]
  [TestDescription("The flood includes a cardinally connected neighbor within the root chunk.")]
  private void FloodFillIncludesConnectedCell()
  {
    IntVec3 neighbor = Context.Cell + IntVec3.North;
    Context.SetPassable(Context.Cell);
    Context.SetPassable(neighbor);
    VehicleRegion region = Generate(Context.Cell);

    Expect.ReferencesAreEqual(region, Context.Grid.GetRegionAt(neighbor));
  }

  [Test]
  [TestDescription("A diagonally adjacent passable cell does not join a disconnected region.")]
  private void FloodFillExcludesDiagonalCell()
  {
    IntVec3 diagonal = Context.Cell + IntVec3.North + IntVec3.East;
    Context.SetPassable(Context.Cell);
    Context.SetPassable(diagonal);
    _ = Generate(Context.Cell);

    Expect.IsNull(Context.Grid.GetRegionAt(diagonal));
  }

  [Test]
  [TestDescription("The flood stops at its chunk boundary even when the adjacent chunk is passable.")]
  private void FloodFillStopsAtChunkBoundary()
  {
    IntVec3 west = RootAtEastBoundary();
    IntVec3 east = west + IntVec3.East;
    Context.SetPassable(west);
    Context.SetPassable(east);
    _ = Generate(west);

    Expect.IsNull(Context.Grid.GetRegionAt(east));
  }

  [Test]
  [TestDescription("A generated region shares one valid link with each of its four cardinal neighbors.")]
  private void GeneratedNeighborsShareLink(
    [ParametersSource(typeof(Test_MapTest), nameof(Test_MapTest.VehicleSizes))] IntVec2 size)
  {
    VehicleDef def = new() { defName = "RegionTestVehicle", size = size };
    using RegionTestContext context = new(Context.Map, def, initiallyPassable: true);
    context.Updater.RebuildAllVehicleRegions();

    IntVec3 center = context.Cell;
    CellRect chunk = VehicleRegion.ChunkAt(center);
    VehicleRegion region = context.Grid.GetValidRegionAt(center, rebuild: false);
    Assert.IsNotNull(region);
    IntVec3[] neighbors =
    [
      new(center.x, 0, chunk.maxZ + 1),
      new(center.x, 0, chunk.minZ - 1),
      new(chunk.maxX + 1, 0, center.z),
      new(chunk.minX - 1, 0, center.z)
    ];
    using var links = region.Links;
    Expect.AreEqual(4, links.items.Count);
    foreach (IntVec3 cell in neighbors)
    {
      VehicleRegion neighbor = context.Grid.GetValidRegionAt(cell, rebuild: false);
      Assert.IsNotNull(neighbor);
      Expect.ReferencesAreNotEqual(region, neighbor);
      VehicleRegionLink sharedLink = links.items.SingleOrDefault(link => link.LinksRegions(region, neighbor));
      Assert.IsNotNull(sharedLink);
      Expect.IsTrue(sharedLink.IsValid);
      using var neighborLinks = neighbor.Links;
      Expect.Any(neighborLinks.items, link => ReferenceEquals(link, sharedLink));
    }
  }

  [Test]
  [TestDescription("A generated region is marked as touching the map edge according to the vehicle size.")]
  private void GeneratedRegionTouchesPaddedMapEdge(
    [ParametersSource(typeof(Test_MapTest), nameof(Test_MapTest.VehicleSizes))] IntVec2 size)
  {
    VehicleDef def = new() { defName = "RegionTestVehicle", size = size };
    using RegionTestContext context = new(Context.Map, def, initiallyPassable: true);
    context.Updater.RebuildAllVehicleRegions();

    int padding = Math.Max(size.x, size.z) / 2;
    int right = context.Map.Size.x - 1 - padding;
    int top = context.Map.Size.z - 1 - padding;
    bool foundEdge = false;
    bool foundInterior = false;
    foreach (VehicleRegion region in context.Grid.AllRegionsNoRebuildInvalidAllowed)
    {
      Assert.IsTrue(region.valid);
      bool touchesEdge = region.Cells.Any(cell =>
        cell.x == padding || cell.x == right || cell.z == padding || cell.z == top);
      Expect.AreEqual(touchesEdge, region.touchesMapEdge);
      foundEdge |= touchesEdge;
      foundInterior |= !touchesEdge;
    }
    Expect.IsTrue(foundEdge);
    Expect.IsTrue(foundInterior);
  }

  [Test]
  [TestDescription("Regenerating a dirty root reuses the existing region object at that root.")]
  private void RegenerateReusesDirtyRegion()
  {
    Context.SetPassable(Context.Cell);
    VehicleRegion previous = Generate(Context.Cell);
    Context.Dirtyer.NotifyWalkabilityChanged(Context.Cell);

    Expect.ReferencesAreEqual(previous, Generate(Context.Cell));
  }

  [Test]
  [TestDescription("Returning a detached region makes it available to the next generation.")]
  private void ReturnRegionMakesItAvailableForReuse()
  {
    VehicleRegion detached = new();
    Context.Maker.Return(detached);
    Context.SetPassable(Context.Cell);

    Expect.ReferencesAreEqual(detached, Generate(Context.Cell));
  }

  [Test]
  [TestDescription("Returning a region link removes its entry from the maker's active link database.")]
  private void ReturnLinkRemovesActiveEntry()
  {
    EdgeSpan span = new(Context.Cell, SpanDirection.East, 1);
    VehicleRegionLink link = Context.Maker.linkDatabase.LinkFrom(span, RegionGridType.Normal);

    Context.Maker.Return(link);

    Expect.IsEmpty(Context.Maker.linkDatabase.GetActiveLinks(RegionGridType.Normal));
  }

  private IntVec3 RootAtEastBoundary()
  {
    CellRect chunk = VehicleRegion.ChunkAt(Context.Cell);
    return new IntVec3(chunk.maxX, 0, Context.Cell.z);
  }

  private VehicleRegion Generate(IntVec3 root)
  {
    VehicleRegion region = null;
    Assert.AreEqual(RegionResult.Success,
      Context.Maker.TryGenerateRegionFrom(root, RegionGridType.Normal, ref region));
    return region;
  }
}
