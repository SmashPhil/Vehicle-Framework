using DevTools.Testing;
using UnityEngine.Assertions;
using Vehicles.Rendering;

namespace Vehicles.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.ParallelRenderer)]
[Disabled] // TODO VF-125
internal sealed class Test_BlitTarget
{
  [Test]
  private void VehicleGraphic()
  {
    using var vehicleDef = TestDefGenerator.CreateTransientVehicleDef("VehicleDef_BlitTarget",
      new VehicleGroup.MockSettings
      {
      });
    BlitRequest request = BlitRequest.For(vehicleDef.Def);
    Assert.AreEqual(request.blitTargets.Count, 1);
    Expect.IsNotNull(request.patternData);
    Expect.AreEqual(request.rot, vehicleDef.Def.drawProperties.displayRotation);
    Expect.ReferencesAreEqual(request.blitTargets[0], vehicleDef.Def);
  }

  [Test]
  private void VehicleTurret()
  {
    using VehicleGroup group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      permissions = VehiclePermissions.Mobile,
      drivers = 1,
      passengers = 1
    });
    BlitRequest request = BlitRequest.For(group.vehicle);
    Assert.AreEqual(request.blitTargets.Count, 1);
    Expect.ReferencesAreEqual(request.blitTargets[0], group.vehicle.VehicleDef);
  }
}