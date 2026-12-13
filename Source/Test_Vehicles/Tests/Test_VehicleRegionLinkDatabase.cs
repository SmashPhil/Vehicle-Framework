using System;
using DevTools.Testing;
using Vehicles.Config;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.RegionGeneration)]
[TestDescription("Lookup, grid isolation, and pooling of links keyed by region boundary span.")]
internal sealed class Test_VehicleRegionLinkDatabase
{
  private static EdgeSpan Span => new(new IntVec3(12, 0, 5), SpanDirection.North, 2);

  [Test]
  [TestDescription("A new database has no active normal links.")]
  private void StartsEmpty()
  {
    VehicleRegionLinkDatabase database = new(1);
    Expect.IsEmpty(database.GetActiveLinks(RegionGridType.Normal));
  }

  [Test]
  [TestDescription("An invalid grid type cannot be used to retrieve active links.")]
  private void RejectsInvalidGridType()
  {
    VehicleRegionLinkDatabase database = new(1);
    Expect.Throws<InvalidOperationException>(() => database.GetActiveLinks(RegionGridType.Invalid));
  }

  [Test]
  [TestDescription("Repeated requests for the same span and grid return its active link.")]
  private void ReusesActiveLink()
  {
    VehicleRegionLinkDatabase database = new(1);
    VehicleRegionLink first = database.LinkFrom(Span, RegionGridType.Normal);

    Expect.IsTrue(ReferenceEquals(first, database.LinkFrom(Span, RegionGridType.Normal)));
  }

  [Test]
  [TestDescription("Spans with the same root and different lengths have separate links.")]
  private void SpanLengthDistinguishesLinks()
  {
    VehicleRegionLinkDatabase database = new(1);
    VehicleRegionLink first = database.LinkFrom(Span, RegionGridType.Normal);
    EdgeSpan longer = new(Span.root, Span.dir, Span.length + 1);

    Expect.IsFalse(ReferenceEquals(first, database.LinkFrom(longer, RegionGridType.Normal)));
  }

  [Test, LoadIfFeatureEnabled(FeatureFlags.Raiders)]
  [TestDescription("Normal and breach grids have separate links for the same span.")]
  private void LinkIsScopedToGridType()
  {
    if (!VehicleMod.settings.debug.debugAllowRaiders)
    {
      Test.Skip("Raiders are disabled in mod settings.");
      return;
    }
    VehicleRegionLinkDatabase database = new(1);
    VehicleRegionLink normal = database.LinkFrom(Span, RegionGridType.Normal);

    Expect.IsFalse(ReferenceEquals(normal, database.LinkFrom(Span, RegionGridType.Breach)));
  }

  [Test]
  [TestDescription("Returning a link removes its span from the active lookup.")]
  private void ReturnRemovesActiveLink()
  {
    VehicleRegionLinkDatabase database = new(1);
    VehicleRegionLink link = database.LinkFrom(Span, RegionGridType.Normal);

    database.Return(link);

    Expect.IsFalse(database.GetActiveLinks(RegionGridType.Normal).ContainsKey(Span.UniqueHashCode()));
  }

  [Test]
  [TestDescription("A returned link can be rented for a different span.")]
  private void ReturnMakesLinkAvailableForReuse()
  {
    VehicleRegionLinkDatabase database = new(1);
    VehicleRegionLink link = database.LinkFrom(Span, RegionGridType.Normal);
    database.Return(link);
    EdgeSpan next = new(Span.root + IntVec3.North, Span.dir, Span.length);

    Expect.IsTrue(ReferenceEquals(link, database.LinkFrom(next, RegionGridType.Normal)));
  }

  [Test]
  [TestDescription("Returning a link marks it in-pool.")]
  private void ReturnSetsPooledState()
  {
    VehicleRegionLinkDatabase database = new(1);
    VehicleRegionLink link = database.LinkFrom(Span, RegionGridType.Normal);

    database.Return(link);

    Expect.IsTrue(link.InPool);
  }

  [Test]
  [TestDescription("Renting a returned link clears its pooled state.")]
  private void LinkFromClearsPooledState()
  {
    VehicleRegionLinkDatabase database = new(1);
    VehicleRegionLink link = database.LinkFrom(Span, RegionGridType.Normal);
    database.Return(link);

    Expect.IsFalse(database.LinkFrom(Span, RegionGridType.Normal).InPool);
  }
}
