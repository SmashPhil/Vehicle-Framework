using System.Collections.Generic;
using System.Linq;
using DevTools.Testing;
using RimWorld;
using RimWorld.Planet;
using Vehicles.World;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.Caravaning)]
[TestDescription("Vehicle movement costs for a leg between neighboring planet tiles.")]
internal sealed class Test_WorldCosts : IWorldGeneration
{
  private const int BaseTicksPerMove = 20;
  private const int OffRoadTicks = 24;

  private SurfaceTile from;
  private SurfaceTile to;
  private SurfaceTile junction;
  private VehicleGroup group;

  private VehicleDef VehicleDef => group.vehicle.VehicleDef;

  WorldGenerationSettings IWorldGeneration.WorldGenerationSettings => new();

  [SetUp]
  private void CreateTravelLeg()
  {
    PlanetLayer layer = Find.WorldGrid.Surface;
    PlanetTile start = new(0, layer);
    List<PlanetTile> startNeighbors = [];
    Find.WorldGrid.GetTileNeighbors(start, startNeighbors);
    PlanetTile destination = startNeighbors[0];
    List<PlanetTile> destinationNeighbors = [];
    Find.WorldGrid.GetTileNeighbors(destination, destinationNeighbors);
    PlanetTile commonNeighbor = startNeighbors.First(destinationNeighbors.Contains);

    BiomeDef land = new() { movementDifficulty = 1f, allowRoads = true, allowRivers = true };
    from = ReplaceTile(layer, start, land);
    to = ReplaceTile(layer, destination, land);
    junction = ReplaceTile(layer, commonNeighbor, land);

    group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      properties = new VehicleProperties { offRoadMultiplier = 1.20f, winterCost = 0f }
    });
    VehicleDef.properties.customHillinessCosts[Hilliness.Flat] = 0f;
    VehicleDef.properties.customRoadCosts[RoadDefOf.AncientAsphaltRoad] = 0.5f;
  }

  [TearDown]
  private void DisposeVehicle()
  {
    group?.Dispose();
    group = null;
  }

  [TestCase(false)]
  [TestCase(true)]
  [TestDescription("A leg between two land tiles uses the off-road multiplier.")]
  private void LandToLand(bool useVehiclePawn)
  {
    Expect.AreEqual(OffRoadTicks, CostToMove(useVehiclePawn));
  }

  [TestCase(false)]
  [TestCase(true)]
  [TestDescription("A road at the destination gives no discount when the leg is off-road.")]
  private void LandToRoad(bool useVehiclePawn)
  {
    ConnectRoad(to, junction);

    Expect.AreEqual(OffRoadTicks, CostToMove(useVehiclePawn));
  }

  [TestCase(false)]
  [TestCase(true)]
  [TestDescription("A road at the start tile gives no discount when the leg is off-road.")]
  private void RoadToLand(bool useVehiclePawn)
  {
    ConnectRoad(from, junction);

    Expect.AreEqual(OffRoadTicks, CostToMove(useVehiclePawn));
  }

  [TestCase(false)]
  [TestCase(true)]
  [TestDescription("A road connecting the start and destination tiles applies its discount.")]
  private void ConnectedRoadTiles(bool useVehiclePawn)
  {
    ConnectRoad(from, to);

    Expect.AreEqual(expected: 10, CostToMove(useVehiclePawn));
  }

  [TestCase(false)]
  [TestCase(true)]
  [TestDescription("Roads leading elsewhere preserve the off-road multiplier for the direct leg.")]
  private void UnconnectedRoadTiles(bool useVehiclePawn)
  {
    ConnectRoad(from, junction);
    ConnectRoad(to, junction);

    Expect.AreEqual(OffRoadTicks, CostToMove(useVehiclePawn));
  }

  [TestCase(false)]
  [TestCase(true)]
  [TestDescription("Entering a river tile by land uses the destination's configured river cost.")]
  private void LandToRiver(bool useVehiclePawn)
  {
    VehicleDef.properties.offRoadMultiplier = 1f;
    VehicleDef.properties.customRiverCosts[RiverDefOf.River] = 3f;
    ConnectRiver(to, junction);

    Expect.AreEqual(expected: 60, CostToMove(useVehiclePawn));
  }

  [TestCase(false)]
  [TestCase(true)]
  [TestDescription("A river leg uses the configured river cost for a vehicle that supports river travel.")]
  private void ConnectedRiverTiles(bool useVehiclePawn)
  {
    VehicleDef.properties.offRoadMultiplier = 1f;
    VehicleDef.properties.customRiverCosts[RiverDefOf.River] = 3f;
    ConnectRiver(from, to);

    Expect.AreEqual(expected: 60, CostToMove(useVehiclePawn));
  }

  private int CostToMove(bool useVehiclePawn)
  {
    TicksPerMoveData data = new()
    {
      tile = from.tile,
      nextTile = to.tile,
      ticksPerMove = BaseTicksPerMove
    };
    return useVehiclePawn ?
      VehicleCaravan_PathFollower.CostToMove([group.vehicle], in data) :
      VehicleCaravan_PathFollower.CostToMove([VehicleDef], in data);
  }

  private static SurfaceTile ReplaceTile(PlanetLayer layer, PlanetTile tile, BiomeDef biome)
  {
    SurfaceTile replacement = new(tile) { PrimaryBiome = biome, hilliness = Hilliness.Flat };
    layer.Tiles[tile] = replacement;
    return replacement;
  }

  private static void ConnectRoad(SurfaceTile first, SurfaceTile second)
  {
    RoadDef road = RoadDefOf.AncientAsphaltRoad;
    (first.potentialRoads ??= []).Add(new SurfaceTile.RoadLink { neighbor = second.tile, road = road });
    (second.potentialRoads ??= []).Add(new SurfaceTile.RoadLink { neighbor = first.tile, road = road });
  }

  private static void ConnectRiver(SurfaceTile first, SurfaceTile second)
  {
    RiverDef river = RiverDefOf.River;
    first.potentialRivers = [new SurfaceTile.RiverLink { neighbor = second.tile, river = river }];
    second.potentialRivers = [new SurfaceTile.RiverLink { neighbor = first.tile, river = river }];
  }
}
