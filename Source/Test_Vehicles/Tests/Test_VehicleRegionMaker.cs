using DevTools.Testing;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing)]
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
  [TestDescription("Generating both sides of a passable chunk boundary attaches them to the same link.")]
  private void GeneratedNeighborsShareLink()
  {
    IntVec3 west = RootAtEastBoundary();
    IntVec3 east = west + IntVec3.East;
    Context.SetPassable(west);
    Context.SetPassable(east);
    VehicleRegion first = Generate(west);
    VehicleRegion second = Generate(east);

    using var links = first.Links;
    Expect.Any(links.items, link => link.LinksRegions(first, second));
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
