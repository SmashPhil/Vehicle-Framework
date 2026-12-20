using System.Collections.Generic;
using DevTools.Testing;
using SmashTools;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing)]
[TestDescription("Vehicle path cost calculation, cached costs, and walkability.")]
internal sealed class Test_VehiclePathGrid
{
  private const ushort DefaultCost = 5;
  private const ushort HigherCost = 12;

  private readonly Dictionary<IntVec3, ushort> costs = [];
  private Map map;
  private IntVec3 cell;
  private TransientDef<VehicleDef> transientDef;
  private VehiclePathGrid grid;

  private VehicleDef VehicleDef => transientDef.Def;

  [SetUp]
  private void SetUp()
  {
    map = Find.CurrentMap;
    Assert.IsNotNull(map);
    cell = map.Center;
    costs.Clear();
    transientDef = VehicleGroup.CreateVehicleDef(new VehicleGroup.MockSettings());
    grid = new VehiclePathGrid(map.GetCachedMapComponent<VehiclePathingSystem>(), VehicleDef, new MockCalculator(costs));
  }

  [TearDown]
  private void TearDown()
  {
    grid?.Dispose();
    transientDef.Dispose();
    grid = null;
  }

  [Test]
  [TestDescription("A new grid belongs to its vehicle definition and is enabled by a full recalculation.")]
  private void RecalculateAllPopulatesAndEnablesGrid()
  {
    Expect.ReferencesAreEqual(VehicleDef, grid.CreatedFor);
    Expect.IsFalse(grid.Enabled);
    Expect.AreEqual(map.cellIndices.NumGridCells, grid.CostGrid.Length);
    costs[cell] = HigherCost;

    grid.RecalculateAllPerceivedPathCosts();

    int index = map.cellIndices.CellToIndex(cell);
    Expect.IsTrue(grid.Enabled);
    Expect.AreEqual(HigherCost, grid[index]);
    Expect.AreEqual(HigherCost, grid.CostGrid[index]);
    Expect.AreEqual(HigherCost, grid.PerceivedPathCostAt(cell));
    Expect.AreEqual(DefaultCost, grid.PerceivedPathCostAt(cell + IntVec3.East));
  }

  [Test]
  [TestDescription("Calculating a fresh cost leaves the cached cost alone until the cell is recalculated.")]
  private void CalculatedCostDoesNotUpdateCache()
  {
    grid.RecalculateAllPerceivedPathCosts();
    costs[cell] = HigherCost;

    Expect.AreEqual(HigherCost, grid.CalculatedCostAt(cell));
    Expect.AreEqual(DefaultCost, grid.PerceivedPathCostAt(cell));

    grid.RecalculatePerceivedPathCostAt(cell);

    Expect.AreEqual(HigherCost, grid.PerceivedPathCostAt(cell));
  }

  [Test]
  [TestDescription("The walkability queries agree on walkable and impassable cells.")]
  private void WalkabilityQueriesAgree()
  {
    IntVec3 blocked = cell + IntVec3.East;
    costs[blocked] = VehiclePathGrid.ImpassableCost;
    grid.RecalculateAllPerceivedPathCosts();

    Expect.IsTrue(grid.Walkable(cell));
    Expect.IsTrue(grid.WalkableFast(cell));
    Expect.IsTrue(grid.WalkableFast(cell.x, cell.z));
    Expect.IsTrue(grid.WalkableFast(map.cellIndices.CellToIndex(cell)));
    Expect.IsFalse(grid.Walkable(blocked));
    Expect.IsFalse(grid.WalkableFast(blocked));
    Expect.IsFalse(grid.WalkableFast(blocked.x, blocked.z));
    Expect.IsFalse(grid.WalkableFast(map.cellIndices.CellToIndex(blocked)));
  }

  [Test]
  [TestDescription("A rectangular recalculation updates the cells inside the rectangle.")]
  private void RecalculateUnderRectUpdatesOnlyCoveredCells()
  {
    grid.RecalculateAllPerceivedPathCosts();
    IntVec3 adjacent = cell + IntVec3.East;
    IntVec3 outside = adjacent + IntVec3.East;
    costs[cell] = HigherCost;
    costs[adjacent] = HigherCost;
    costs[outside] = HigherCost;

    grid.RecalculatePerceivedPathCostUnderRect(new CellRect(cell.x, cell.z, 2, 1));

    Expect.AreEqual(HigherCost, grid.PerceivedPathCostAt(cell));
    Expect.AreEqual(HigherCost, grid.PerceivedPathCostAt(adjacent));
    Expect.AreEqual(DefaultCost, grid.PerceivedPathCostAt(outside));
  }

  [Test]
  [TestDescription("Terrain cost and passability reflect the vehicle's configured terrain cost.")]
  private void TerrainCostControlsPassability()
  {
    TerrainDef terrain = map.terrainGrid.TerrainAt(cell);
    VehicleDef.properties.customTerrainCosts[terrain] = HigherCost;

    Expect.AreEqual(HigherCost, VehiclePathGrid.TerrainCostAt(VehicleDef, terrain));
    Expect.IsTrue(VehiclePathGrid.PassableTerrainCost(VehicleDef, terrain, out int cost));
    Expect.AreEqual(HigherCost, cost);

    VehicleDef.properties.customTerrainCosts[terrain] = VehiclePathGrid.ImpassableCost;

    Expect.IsFalse(VehiclePathGrid.PassableTerrainCost(VehicleDef, terrain, out cost));
    Expect.AreEqual(VehiclePathGrid.ImpassableCost, cost);
  }

  [Test]
  [TestDescription("A configured thing cost is used for that vehicle.")]
  private void ThingCostUsesVehicleOverride()
  {
    ThingDef thingDef = new() { pathCost = DefaultCost };
    VehicleDef.properties.customThingCosts[thingDef] = HigherCost;

    Expect.AreEqual(HigherCost, VehiclePathGrid.ThingCostOf(VehicleDef, thingDef));
  }

  [Test]
  [TestDescription("The static path cost calculation respects impassable terrain.")]
  private void CalculatePathCostForRespectsImpassableTerrain()
  {
    TerrainDef terrain = map.terrainGrid.TerrainAt(cell);
    VehicleDef.properties.customTerrainCosts[terrain] = VehiclePathGrid.ImpassableCost;

#pragma warning disable CS0618
    int cost = VehiclePathGrid.CalculatePathCostFor(VehicleDef, map, cell);
#pragma warning restore CS0618

    Expect.AreEqual(VehiclePathGrid.ImpassableCost, cost);
  }

  [Test]
  [TestDescription("Disposing the grid releases its cost storage.")]
  private void DisposeReleasesCostStorage()
  {
    grid.Dispose();

    Expect.IsFalse(grid.CostGrid.IsCreated);
  }

  private sealed class MockCalculator(Dictionary<IntVec3, ushort> costs) : IPathGridCalculator
  {
    ushort IPathGridCalculator.PathCostAt(Map currentMap, IntVec3 costCell, VehicleDef def)
    {
      return costs.GetValueOrDefault(costCell, DefaultCost);
    }
  }
}
