using System.Linq;
using DevTools.Testing;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.VehiclePawn)]
internal sealed class Test_VehiclePawn
{
	[Test]
	private void VehicleRoleParent()
	{
		using VehicleGroup group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
		{
			permissions = VehiclePermissions.Mobile,
			drivers = 1
		});
		group.Spawn();

		Pawn driver = group.pawns.First();
		Assert.IsTrue(driver.InVehicle());
		Assert.IsTrue(driver.ParentHolder is VehicleRoleHandler);
		Thing firstParentThing = ThingOwnerUtility.GetFirstParentThing(driver);
		Expect.ReferencesAreEqual(group.vehicle, firstParentThing);
	}

	[Test]
	private void VehicleInventoryParent()
	{
		using VehicleGroup group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
		{
			permissions = VehiclePermissions.Mobile,
			animals = 1
		});
		group.Spawn();

		Pawn animal = group.pawns.First();
		Assert.IsTrue(animal.InVehicle());
		Assert.IsTrue(animal.ParentHolder is Pawn_InventoryTracker { pawn: VehiclePawn });
		Thing firstParentThing = ThingOwnerUtility.GetFirstParentThing(animal);
		Expect.ReferencesAreEqual(group.vehicle, firstParentThing);
	}

	[Test]
  private void SpawnDestroy()
  {
    using VehicleGroup group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      drivers = 1
    });
    VehiclePawn vehicle = group.vehicle;
    Pawn colonist = group.pawns.First(static pawn => pawn.IsColonist);
    Assert.IsTrue(vehicle.TryAddPawn(colonist));
    Assert.IsTrue(colonist.InVehicle());
    Assert.IsTrue(vehicle.AllPawnsAboard.Contains(colonist));

    TestUtils.ForceSpawn(vehicle);
    Assert.IsTrue(vehicle.Spawned);

    vehicle.Destroy();
    Assert.IsTrue(vehicle.Destroyed);
    Expect.IsTrue(vehicle.Discarded);
    // Colonist is ejected out of the vehicle
    Expect.IsFalse(colonist.Destroyed);
    Expect.IsFalse(colonist.Discarded);
    Expect.IsTrue(colonist.Spawned);
    Expect.IsFalse(Find.WorldPawns.Contains(vehicle));

    colonist.Destroy();
    Assert.IsTrue(colonist.Destroyed);
  }
}