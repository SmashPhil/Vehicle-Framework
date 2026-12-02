using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Unity.Collections;
using Unity.Jobs;
using Vehicles.World;
using Verse;
using GameWorld = RimWorld.Planet.World;

namespace Vehicles.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Pathing)]
[TestDescription("Winter fractions written to the world grid at a fixed time.")]
internal sealed class Test_ComputeWinterCosts
{
  [Test]
  private void MildPermanentWinterWritesHalfCost()
  {
    Expect.AreApproximatelyEqual(expected: 0.5f,
      actual: ComputeCost(OverallTemperature.VeryCold, seasonalTemperature: 2.5f));
  }

  [Test]
  private void ColdPermanentSummerWritesZeroCost()
  {
    Expect.AreEqual(expected: 0f, actual: ComputeCost(OverallTemperature.VeryHot, seasonalTemperature: -10f));
  }

  private static float ComputeCost(OverallTemperature climate, float seasonalTemperature)
  {
    const int TicksAbs = 3 * GenDate.TicksPerQuadrum;
    using WorldGrid grid = new();
    SurfaceLayer layer = (SurfaceLayer)grid.RegisterPlanetLayer(
      new PlanetLayerDef { layerType = typeof(SurfaceLayer) }, subdivisions: 0);
    AccessTools.FieldRefAccess<WorldGrid, SurfaceLayer>(grid, "surface") = layer;
    SurfaceTile tile = new(0);
    layer.Tiles.Add(tile);

    GameWorld world = new() { grid = grid };
    world.info.overallTemperature = climate;
    GameWorld previousWorld = Current.CreatingWorld;
    Current.CreatingWorld = world;
    try
    {
      tile.temperature = seasonalTemperature - GenTemperature.OffsetFromSeasonCycle(TicksAbs, tile.tile);
      using NativeArray<float> winter = new([-1f], Allocator.TempJob);

      new ComputeWinterCostsJob { ticksAbs = TicksAbs, winter = winter }.Run(arrayLength: 1);

      return winter[0];
    }
    finally
    {
      Current.CreatingWorld = previousWorld;
    }
  }
}