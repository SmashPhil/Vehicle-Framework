using CoreLib.Collections;
using DevTools.Testing;
using RimWorld;
using RimWorld.Planet;
using Unity.Collections;
using Unity.Jobs;
using Vehicles.Compatibility;
using Vehicles.World;
using static Vehicles.World.WorldVehiclePathGrid;

namespace Vehicles.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Pathing)]
[TestDescription("Final movement difficulty written to the world vehicle path grid.")]
internal sealed class Test_ComputePathGridJob
{
  private ComputePathGridJob.Data data;

  [SetUp]
  private void CreateGrid()
  {
    data = new ComputePathGridJob.Data
    {
      pathGrid = new PathGrid(owner: null, size: 1),
      tileData =
      [
        new TileData
        {
          tile = 0,
          primaryBiome = new BiomeDef { movementDifficulty = 2f },
          hilliness = Hilliness.Flat
        }
      ],
      isCoastal = new NativeBitArraySlim(1, Allocator.TempJob),
      winter = new NativeArray<float>(1, Allocator.TempJob),
      customRiverCosts = [],
      customBiomeCosts = [],
      customHillinessCosts = [],
      customRoadCosts = [],
      winterSpeedMultiplier = 1f
    };
  }

  [TearDown]
  private void DisposeGrid()
  {
    data.winter.Dispose();
    data.isCoastal.Dispose();
    data.pathGrid.Dispose();
  }

  [Test]
  private void AddsBiomeHillinessAndScaledWinterCost()
  {
    data.tileData[0].hilliness = Hilliness.LargeHills;
    data.winter[0] = 0.25f;
    data.winterSpeedMultiplier = 3f;

    Expect.AreEqual(expected: 4.25f, ComputeCost());
  }

  // Geological Landforms makes all impassable hills passable by default, so this test would fail
  // for an otherwise correct result.
  [Test, LoadIfModsInactive(ModPackageIds.GeologicalLandforms)]
  private void ImpassableHillinessWritesImpassableCost()
  {
    data.tileData[0].hilliness = Hilliness.Impassable;

    Expect.AreEqual(expected: ImpassableMovementDifficulty, ComputeCost());
  }

  [Test]
  private void CoastalTileUsesCheaperOceanCost()
  {
    data.canTravelCoast = true;
    data.customBiomeCosts[BiomeDefOf.Ocean] = 1.25f;
    data.isCoastal.Set(0, true);

    Expect.AreEqual(expected: 1.25f, ComputeCost());
  }

  [Test]
  private void CustomRiverCostReplacesLandCost()
  {
    RiverDef river = RiverDefOf.River;
    data.tileData[0].river = new SurfaceTile.RiverLink { neighbor = 1, river = river };
    data.customRiverCosts[river] = 4f;

    Expect.AreEqual(expected: 4f, ComputeCost());
  }

  private float ComputeCost()
  {
    new ComputePathGridJob(data).Run(data.tileData.Length);
    data.pathGrid.CostsRecalculated();
    return data.pathGrid[0];
  }
}