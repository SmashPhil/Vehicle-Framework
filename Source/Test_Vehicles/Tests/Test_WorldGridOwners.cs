using System;
using System.Collections.Generic;
using System.Linq;
using DevTools.Testing;
using RimWorld;
using RimWorld.Planet;
using Vehicles.World;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.WorldObject)]
[TestDescription("World vehicle grid ownership and reachability equivalence.")]
internal sealed class Test_WorldGridOwners
{
  private VehicleDef vehicleDefA;
  private VehicleDef vehicleDefB;

  [SetUp]
  private void CreateVehicleDefs()
  {
    vehicleDefA = CreateVehicleDef(0);
    vehicleDefB = CreateVehicleDef(1);
  }

  [TearDown]
  private void DisposeVehicleDefs()
  {
    vehicleDefA?.Dispose();
    vehicleDefB?.Dispose();
    vehicleDefA = null;
    vehicleDefB = null;
  }

  [Test]
  private void NoVehicleDefs()
  {
    WorldGridOwners owners = new([]);
    Expect.IsFalse(owners.AnyOwners);
    Expect.AreEqual(expected: 0, owners.AllOwners.Length);
    Expect.AreEqual(expected: 0, owners.AllPiggies.Count());
  }

  [Test]
  private void MatchingVehiclesShareOwner()
  {
    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsTrue(owners.AnyOwners);
    Expect.AreEqual(expected: 1, owners.AllOwners.Length);
    Expect.ReferencesAreEqual(vehicleDefA, owners.AllOwners[0]);
  }

  [Test]
  private void CustomCostMatchesItself()
  {
    vehicleDefA.properties.customBiomeCosts[BiomeDefOf.Ocean] = 1f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(vehicleDefA, vehicleDefA));
  }

  [Test]
  private void IsOwnerByVehicleDef()
  {
    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.IsOwner(vehicleDefA));
    Expect.IsFalse(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void IsOwnerById()
  {
    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.IsOwner(vehicleDefA.DefIndex));
    Expect.IsFalse(owners.IsOwner(vehicleDefB.DefIndex));
  }

  [Test]
  private void GetOwner()
  {
    WorldGridOwners owners = CreateGridOwners();
    Expect.ReferencesAreEqual(vehicleDefA, owners.GetOwner(vehicleDefA));
    Expect.ReferencesAreEqual(vehicleDefA, owners.GetOwner(vehicleDefB));
  }

  [Test]
  private void AllPiggies()
  {
    WorldGridOwners owners = CreateGridOwners();
    List<VehicleDef> piggies = owners.AllPiggies.ToList();
    Expect.AreEqual(expected: 1, piggies.Count);
    Expect.ReferencesAreEqual(vehicleDefB, piggies[0]);
  }

  [Test]
  private void GetPiggies()
  {
    WorldGridOwners owners = CreateGridOwners();
    List<VehicleDef> piggies = owners.GetPiggies(vehicleDefA).ToList();
    Expect.AreEqual(expected: 1, piggies.Count);
    Expect.ReferencesAreEqual(vehicleDefB, piggies[0]);
  }

  [Test]
  private void ForceTransferOwnershipToPiggy()
  {
    WorldGridOwners owners = CreateGridOwners();
    owners.TransferOwnership(vehicleDefB);
    Expect.IsFalse(owners.IsOwner(vehicleDefA));
    Expect.IsTrue(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void TryForfeitOwnershipNoPiggy()
  {
    WorldGridOwners owners = new([vehicleDefA]);
    Expect.IsFalse(owners.TryForfeitOwnership(vehicleDefA));
    Expect.IsTrue(owners.IsOwner(vehicleDefA));
  }

  [Test]
  private void TryForfeitOwnershipWithPiggy()
  {
    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.TryForfeitOwnership(vehicleDefA));
  }

  [TestCase(CostKind.Biome)]
  [TestCase(CostKind.River)]
  [TestCase(CostKind.Hilliness)]
  private void EqualCustomCostsShareReachability(CostKind costKind)
  {
    SetCost(vehicleDefA, costKind, 1f);
    SetCost(vehicleDefB, costKind, 1f);

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsFalse(owners.IsOwner(vehicleDefB));
  }

  [TestCase(CostKind.Biome)]
  [TestCase(CostKind.River)]
  [TestCase(CostKind.Hilliness)]
  private void DifferentCustomCostsSeparateOwners(CostKind costKind)
  {
    SetCost(vehicleDefA, costKind, 1f);
    SetCost(vehicleDefB, costKind, 2f);

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsTrue(owners.IsOwner(vehicleDefB));
  }

  [TestCase(CostKind.Biome)]
  [TestCase(CostKind.Hilliness)]
  private void DifferentCustomPassabilitySeparatesOwners(CostKind costKind)
  {
    SetCost(vehicleDefA, costKind, 1f);
    SetCost(vehicleDefB, costKind, WorldVehiclePathGrid.ImpassableMovementDifficulty);

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsFalse(owners.MatchingReachability(vehicleDefB, vehicleDefA));
    Expect.IsTrue(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void MissingCustomCostSeparatesOwners()
  {
    vehicleDefA.properties.customBiomeCosts[BiomeDefOf.Ocean] = 1f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsFalse(owners.MatchingReachability(vehicleDefB, vehicleDefA));
    Expect.IsTrue(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void DifferentWorldImpassabilitySeparatesOwners()
  {
    vehicleDefB.properties.defaultImpassable = DefaultImpassable.Biomes;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsTrue(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void MapImpassabilityDoesNotSeparateWorldOwners()
  {
    vehicleDefB.properties.defaultImpassable = DefaultImpassable.Terrain;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsFalse(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void CombinedCostsCrossingImpassableThresholdSeparateOwners()
  {
    vehicleDefA.properties.customBiomeCosts[BiomeDefOf.Ocean] = 600f;
    vehicleDefB.properties.customBiomeCosts[BiomeDefOf.Ocean] = 1f;
    vehicleDefA.properties.customHillinessCosts[Hilliness.Flat] = 500f;
    vehicleDefB.properties.customHillinessCosts[Hilliness.Flat] = 500f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsTrue(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void RoadImpassabilitySeparatesOwners()
  {
    vehicleDefB.properties.defaultImpassable = DefaultImpassable.Roads;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsTrue(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void DifferentPassableRoadsSeparateOwners()
  {
    vehicleDefA.properties.defaultImpassable = DefaultImpassable.Roads;
    vehicleDefB.properties.defaultImpassable = DefaultImpassable.Roads;
    RoadDef roadDef = new() { defName = "WorldGridOwners_TestRoad" };
    vehicleDefA.properties.customRoadCosts[roadDef] = 1f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsTrue(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void MatchingRoadAccessSharesOwner()
  {
    vehicleDefA.properties.defaultImpassable = DefaultImpassable.Roads;
    vehicleDefB.properties.defaultImpassable = DefaultImpassable.Roads;
    RoadDef roadDef = new() { defName = "WorldGridOwners_TestRoad" };
    vehicleDefA.properties.customRoadCosts[roadDef] = 1f;
    vehicleDefB.properties.customRoadCosts[roadDef] = 2f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsFalse(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void RoadOverridesWithoutRestrictionShareOwner()
  {
    RoadDef roadDef = new() { defName = "WorldGridOwners_TestRoad" };
    vehicleDefA.properties.customRoadCosts[roadDef] = 1f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsFalse(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void DifferentWinterCostsSeparateOwners()
  {
    vehicleDefB.properties.winterCost = vehicleDefA.properties.winterCost + 1f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsTrue(owners.IsOwner(vehicleDefB));
  }

  [Test]
  private void DifferentMovementCapabilitySeparatesOwners()
  {
    vehicleDefB.Dispose();
    vehicleDefB = CreateVehicleDef(1, VehiclePermissions.None);

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(vehicleDefA, vehicleDefB));
    Expect.IsTrue(owners.IsOwner(vehicleDefB));
  }

  private WorldGridOwners CreateGridOwners()
  {
    return new WorldGridOwners([vehicleDefA, vehicleDefB]);
  }

  private static VehicleDef CreateVehicleDef(int defIndex,
    VehiclePermissions permissions = VehiclePermissions.Mobile)
  {
    VehicleDef vehicleDef = VehicleGroup.CreateVehicleDef(new VehicleGroup.MockSettings
    {
      permissions = permissions
    });
    vehicleDef.DefIndex = defIndex;
    vehicleDef.properties.customBiomeCosts.Clear();
    vehicleDef.properties.customRiverCosts.Clear();
    vehicleDef.properties.customHillinessCosts.Clear();
    vehicleDef.properties.customRoadCosts.Clear();
    return vehicleDef;
  }

  private static void SetCost(VehicleDef vehicleDef, CostKind costKind, float cost)
  {
    switch (costKind)
    {
      case CostKind.Biome:
        vehicleDef.properties.customBiomeCosts[BiomeDefOf.Ocean] = cost;
        break;
      case CostKind.River:
        vehicleDef.properties.customRiverCosts[RiverDefOf.River] = cost;
        break;
      case CostKind.Hilliness:
        vehicleDef.properties.customHillinessCosts[Hilliness.SmallHills] = cost;
        break;
      default:
        throw new ArgumentOutOfRangeException(nameof(costKind));
    }
  }

  private enum CostKind
  {
    Biome,
    River,
    Hilliness
  }
}
