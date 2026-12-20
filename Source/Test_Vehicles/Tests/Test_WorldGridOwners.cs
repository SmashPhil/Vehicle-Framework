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
  private TransientDef<VehicleDef> vehicleDefA;
  private TransientDef<VehicleDef> vehicleDefB;

  private VehicleDef VehicleDefA => vehicleDefA.Def;

  private VehicleDef VehicleDefB => vehicleDefB.Def;

  [SetUp]
  private void CreateVehicleDefs()
  {
    vehicleDefA = CreateVehicleDef(0);
    vehicleDefB = CreateVehicleDef(1);
  }

  [TearDown]
  private void DisposeVehicleDefs()
  {
    VehicleDefA.Dispose();
    VehicleDefB.Dispose();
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
    Expect.IsTrue(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsTrue(owners.AnyOwners);
    Expect.AreEqual(expected: 1, owners.AllOwners.Length);
    Expect.ReferencesAreEqual(VehicleDefA, owners.AllOwners[0]);
  }

  [Test]
  private void CustomCostMatchesItself()
  {
    VehicleDefA.properties.customBiomeCosts[BiomeDefOf.Ocean] = 1f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(VehicleDefA, VehicleDefA));
  }

  [Test]
  private void IsOwnerByVehicleDef()
  {
    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.IsOwner(VehicleDefA));
    Expect.IsFalse(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void IsOwnerById()
  {
    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.IsOwner(VehicleDefA));
    Expect.IsFalse(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void GetOwner()
  {
    WorldGridOwners owners = CreateGridOwners();
    Expect.ReferencesAreEqual(VehicleDefA, owners.GetOwner(VehicleDefA));
    Expect.ReferencesAreEqual(VehicleDefA, owners.GetOwner(VehicleDefB));
  }

  [Test]
  private void AllPiggies()
  {
    WorldGridOwners owners = CreateGridOwners();
    List<VehicleDef> piggies = owners.AllPiggies.ToList();
    Expect.AreEqual(expected: 1, piggies.Count);
    Expect.ReferencesAreEqual(VehicleDefB, piggies[0]);
  }

  [Test]
  private void GetPiggies()
  {
    WorldGridOwners owners = CreateGridOwners();
    List<VehicleDef> piggies = owners.GetPiggies(VehicleDefA).ToList();
    Expect.AreEqual(expected: 1, piggies.Count);
    Expect.ReferencesAreEqual(VehicleDefB, piggies[0]);
  }

  [Test]
  private void ForceTransferOwnershipToPiggy()
  {
    WorldGridOwners owners = CreateGridOwners();
    owners.TransferOwnership(VehicleDefB);
    Expect.IsFalse(owners.IsOwner(VehicleDefA));
    Expect.IsTrue(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void TryForfeitOwnershipNoPiggy()
  {
    WorldGridOwners owners = new([VehicleDefA]);
    Expect.IsFalse(owners.TryForfeitOwnership(VehicleDefA));
    Expect.IsTrue(owners.IsOwner(VehicleDefA));
  }

  [Test]
  private void TryForfeitOwnershipWithPiggy()
  {
    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.TryForfeitOwnership(VehicleDefA));
  }

  [TestCase(CostKind.Biome)]
  [TestCase(CostKind.River)]
  [TestCase(CostKind.Hilliness)]
  private void EqualCustomCostsShareReachability(CostKind costKind)
  {
    SetCost(VehicleDefA, costKind, 1f);
    SetCost(VehicleDefB, costKind, 1f);

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsFalse(owners.IsOwner(VehicleDefB));
  }

  [TestCase(CostKind.Biome)]
  [TestCase(CostKind.River)]
  [TestCase(CostKind.Hilliness)]
  private void DifferentCustomCostsSeparateOwners(CostKind costKind)
  {
    SetCost(VehicleDefA, costKind, 1f);
    SetCost(VehicleDefB, costKind, 2f);

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsTrue(owners.IsOwner(VehicleDefB));
  }

  [TestCase(CostKind.Biome)]
  [TestCase(CostKind.Hilliness)]
  private void DifferentCustomPassabilitySeparatesOwners(CostKind costKind)
  {
    SetCost(VehicleDefA, costKind, 1f);
    SetCost(VehicleDefB, costKind, WorldVehiclePathGrid.ImpassableMovementDifficulty);

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsFalse(owners.MatchingReachability(VehicleDefB, VehicleDefA));
    Expect.IsTrue(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void MissingCustomCostSeparatesOwners()
  {
    VehicleDefA.properties.customBiomeCosts[BiomeDefOf.Ocean] = 1f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsFalse(owners.MatchingReachability(VehicleDefB, VehicleDefA));
    Expect.IsTrue(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void DifferentWorldImpassabilitySeparatesOwners()
  {
    VehicleDefB.properties.defaultImpassable = DefaultImpassable.Biomes;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsTrue(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void MapImpassabilityDoesNotSeparateWorldOwners()
  {
    VehicleDefB.properties.defaultImpassable = DefaultImpassable.Terrain;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsFalse(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void CombinedCostsCrossingImpassableThresholdSeparateOwners()
  {
    VehicleDefA.properties.customBiomeCosts[BiomeDefOf.Ocean] = 600f;
    VehicleDefB.properties.customBiomeCosts[BiomeDefOf.Ocean] = 1f;
    VehicleDefA.properties.customHillinessCosts[Hilliness.Flat] = 500f;
    VehicleDefB.properties.customHillinessCosts[Hilliness.Flat] = 500f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsTrue(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void RoadImpassabilitySeparatesOwners()
  {
    VehicleDefB.properties.defaultImpassable = DefaultImpassable.Roads;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsTrue(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void DifferentPassableRoadsSeparateOwners()
  {
    VehicleDefA.properties.defaultImpassable = DefaultImpassable.Roads;
    VehicleDefB.properties.defaultImpassable = DefaultImpassable.Roads;
    RoadDef roadDef = new() { defName = "WorldGridOwners_TestRoad" };
    VehicleDefA.properties.customRoadCosts[roadDef] = 1f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsTrue(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void MatchingRoadAccessSharesOwner()
  {
    VehicleDefA.properties.defaultImpassable = DefaultImpassable.Roads;
    VehicleDefB.properties.defaultImpassable = DefaultImpassable.Roads;
    RoadDef roadDef = new() { defName = "WorldGridOwners_TestRoad" };
    VehicleDefA.properties.customRoadCosts[roadDef] = 1f;
    VehicleDefB.properties.customRoadCosts[roadDef] = 2f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsFalse(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void RoadOverridesWithoutRestrictionShareOwner()
  {
    RoadDef roadDef = new() { defName = "WorldGridOwners_TestRoad" };
    VehicleDefA.properties.customRoadCosts[roadDef] = 1f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsFalse(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void DifferentWinterCostsSeparateOwners()
  {
    VehicleDefB.properties.winterCost = VehicleDefA.properties.winterCost + 1f;

    WorldGridOwners owners = CreateGridOwners();
    Expect.IsFalse(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsTrue(owners.IsOwner(VehicleDefB));
  }

  [Test]
  private void DifferentMovementCapabilitySeparatesOwners()
  {
    using TransientDef<VehicleDef> vehicleDef = VehicleGroup.CreateVehicleDef(new VehicleGroup.MockSettings
    {
      permissions = VehiclePermissions.None
    });
    WorldGridOwners owners = CreateGridOwners();
    Expect.IsTrue(owners.MatchingReachability(VehicleDefA, VehicleDefB));
    Expect.IsTrue(owners.IsOwner(VehicleDefB));
  }

  private WorldGridOwners CreateGridOwners()
  {
    return new WorldGridOwners([VehicleDefA, VehicleDefB]);
  }

  private static TransientDef<VehicleDef> CreateVehicleDef(int defIndex,
    VehiclePermissions permissions = VehiclePermissions.Mobile)
  {
    // TODO DefList - can be switched over
    TransientDef<VehicleDef> vehicleDef = VehicleGroup.CreateVehicleDef(new VehicleGroup.MockSettings
    {
      permissions = permissions
    });
    vehicleDef.Def.DefIndex = defIndex;
    vehicleDef.Def.properties.customBiomeCosts.Clear();
    vehicleDef.Def.properties.customRiverCosts.Clear();
    vehicleDef.Def.properties.customHillinessCosts.Clear();
    vehicleDef.Def.properties.customRoadCosts.Clear();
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
