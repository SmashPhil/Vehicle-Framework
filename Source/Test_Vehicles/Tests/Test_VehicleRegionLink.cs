using DevTools.Testing;
using HarmonyLib;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.RegionGeneration)]
[TestDescription("Region link span geometry, endpoint registration, and pooled state.")]
internal sealed class Test_VehicleRegionLink
{
  private static readonly IntVec3 Origin = new(12, 0, 5);

  private static EdgeSpan Span => new(Origin, SpanDirection.North, 2);

  [Test]
  [TestDescription("A new link has no active endpoint.")]
  private void NewLinkIsInvalid()
  {
    Expect.IsFalse(new VehicleRegionLink().IsValid);
  }

  [Test]
  [TestDescription("A link with one registered endpoint remains active.")]
  private void HalfLinkIsValid()
  {
    VehicleRegionLink link = new();
    link.Register(new VehicleRegion(), Rot4.North);

    Expect.IsTrue(link.IsValid);
  }

  [Test]
  [TestDescription("The root is the first cell of the assigned span.")]
  private void RootComesFromSpan()
  {
    VehicleRegionLink link = new();
    link.SetNew(Span, RegionGridType.Normal);

    Expect.AreEqual(Origin, link.Root);
  }

  [Test]
  [TestDescription("The end is one cell past the span in its assigned direction.")]
  private void EndFollowsSpanDirection([Parameters(SpanDirection.North, SpanDirection.East)] SpanDirection direction)
  {
    VehicleRegionLink link = new();
    link.SetNew(new EdgeSpan(Origin, direction, 2), RegionGridType.Normal);
    IntVec3 offset = direction == SpanDirection.North ? IntVec3.North : IntVec3.East;

    Expect.AreEqual(Origin + offset * 2, link.End);
  }

  [Test]
  [TestDescription("Initializing a link records the grid it belongs to.")]
  private void SetNewAssignsGridType()
  {
    VehicleRegionLink link = new();
    link.SetNew(Span, RegionGridType.Breach);

    Expect.AreEqual(RegionGridType.Breach, link.gridType);
  }

  [Test]
  [TestDescription("Initializing a link sets its anchor to the center cell of the span.")]
  private void SetNewCentersAnchor()
  {
    VehicleRegionLink link = new();
    link.SetNew(new EdgeSpan(Origin, SpanDirection.North, 3), RegionGridType.Normal);

    Expect.AreEqual(Origin + IntVec3.North, link.anchor);
  }

  [Test]
  [TestDescription("Initializing a recycled link removes its previous endpoints.")]
  private void SetNewClearsEndpoints()
  {
    VehicleRegionLink link = new() { regionA = new VehicleRegion(), regionB = new VehicleRegion() };

    link.SetNew(Span, RegionGridType.Normal);

    Expect.IsFalse(link.IsValid);
  }

  [Test]
  [TestDescription("Reset drops both registered endpoints.")]
  private void ResetClearsEndpoints()
  {
    VehicleRegionLink link = new() { regionA = new VehicleRegion(), regionB = new VehicleRegion() };

    link.Reset();

    Expect.IsFalse(link.IsValid);
  }

  [Test]
  [TestDescription("A second region attaches to the open end of a half link.")]
  private void RegisterFillsOpenEndpoint()
  {
    VehicleRegion first = new();
    VehicleRegion second = new();
    VehicleRegionLink link = new() { regionA = first };

    link.Register(second, Rot4.South);

    Expect.ReferencesAreEqual(second, link.regionB);
  }

  [Test]
  [TestDescription("Registering the same region twice keeps the opposite endpoint available.")]
  private void RegisterIgnoresDuplicateRegion()
  {
    VehicleRegion region = new();
    VehicleRegionLink link = new() { regionA = region };

    link.Register(region, Rot4.North);

    Expect.IsNull(link.regionB);
  }

  [Test]
  [TestDescription("A new endpoint can replace a region that has become invalid.")]
  private void RegisterReplacesInvalidEndpoint()
  {
    VehicleRegion replacement = new();
    VehicleRegionLink link = new()
    {
      regionA = new VehicleRegion { valid = false },
      regionB = new VehicleRegion()
    };

    link.Register(replacement, Rot4.North);

    Expect.ReferencesAreEqual(replacement, link.regionA);
  }

  [Test]
  [TestDescription("Deregistering one endpoint preserves the region at the other endpoint.")]
  private void DeregisterKeepsOppositeEndpoint([Parameters(true, false)] bool removeFirst)
  {
    VehicleRegion first = new();
    VehicleRegion second = new();
    VehicleRegionLink link = new() { regionA = first, regionB = second };
    VehicleRegion removed = removeFirst ? first : second;
    VehicleRegion remaining = removeFirst ? second : first;

    link.Deregister(removed);

    Expect.IsTrue(link.LinksRegions(null, remaining));
  }

  [Test]
  [TestDescription("LinksRegions finds the pair regardless of argument order.")]
  private void LinksRegionsMatchesEitherOrder([Parameters(true, false)] bool reverse)
  {
    VehicleRegion first = new();
    VehicleRegion second = new();
    VehicleRegionLink link = new() { regionA = first, regionB = second };

    Expect.IsTrue(reverse ? link.LinksRegions(second, first) : link.LinksRegions(first, second));
  }

  [Test]
  [TestDescription("LinksRegions rejects a pair containing an unregistered region.")]
  private void LinksRegionsRejectsUnrelatedRegion()
  {
    VehicleRegion first = new();
    VehicleRegionLink link = new() { regionA = first, regionB = new VehicleRegion() };

    Expect.IsFalse(link.LinksRegions(first, new VehicleRegion()));
  }

  [Test]
  [TestDescription("GetOtherRegion returns the opposite endpoint from either side.")]
  private void GetOtherRegionReturnsOppositeEndpoint([Parameters(true, false)] bool fromFirst)
  {
    VehicleRegion first = new();
    VehicleRegion second = new();
    VehicleRegionLink link = new() { regionA = first, regionB = second };

    Expect.ReferencesAreEqual(fromFirst ? second : first, link.GetOtherRegion(fromFirst ? first : second));
  }

  [Test]
  [TestDescription("GetInFacingRegion returns the region shared with another link.")]
  private void GetInFacingRegionMatchesSharedEndpoint([Parameters(true, false)] bool sharedFirst)
  {
    VehicleRegion shared = new();
    VehicleRegionLink link = sharedFirst
      ? new VehicleRegionLink { regionA = shared, regionB = new VehicleRegion() }
      : new VehicleRegionLink { regionA = new VehicleRegion(), regionB = shared };
    VehicleRegionLink other = new() { regionA = new VehicleRegion(), regionB = shared };

    Expect.ReferencesAreEqual(shared, link.GetInFacingRegion(other));
  }

  [Test]
  [TestDescription("A link's unique key is the key of its assigned span.")]
  private void UniqueHashCodeComesFromSpan()
  {
    VehicleRegionLink link = new();
    link.SetNew(Span, RegionGridType.Normal);

    Expect.AreEqual(Span.UniqueHashCode(), link.UniqueHashCode());
  }

  [Test]
  [TestDescription("The diagnostic label for a complete link includes both region IDs.")]
  private void ToStringIncludesEndpointIds()
  {
    VehicleRegionLink link = new();
    link.SetNew(Span, RegionGridType.Normal);
    link.regionA = new VehicleRegion();
    link.regionB = new VehicleRegion();
    var setId = AccessTools.PropertySetter(typeof(VehicleRegion), nameof(VehicleRegion.Id));
    setId.Invoke(link.regionA, [17]);
    setId.Invoke(link.regionB, [23]);

    Expect.IsTrue(link.ToString().StartsWith("(17,23,"));
  }

  [Test]
  [TestDescription("A half link can be formatted before its opposite region registers.")]
  private void ToStringAcceptsHalfLink()
  {
    VehicleRegionLink link = new();
    link.SetNew(Span, RegionGridType.Normal);
    link.Register(new VehicleRegion(), Rot4.North);

    Expect.IsFalse(string.IsNullOrEmpty(link.ToString()));
  }

  [Test]
  [TestDescription("Weights beyond the palette range use the color at the nearest endpoint.")]
  private void WeightColorClampsToPalette()
  {
    Expect.AreEqual(VehicleRegionLink.WeightColor(50), VehicleRegionLink.WeightColor(500));
  }

  [Test]
  [TestDescription("Weight debugging leaves both endpoints of the drawn link unchanged.")]
  private void DrawWeightPreservesEndpoints()
  {
    VehicleRegion first = new();
    VehicleRegion second = new();
    VehicleRegionLink link = new() { regionA = first, regionB = second };

    link.DrawWeight(map: null, link, weight: 1);

    Expect.IsTrue(link.LinksRegions(first, second));
  }
}
