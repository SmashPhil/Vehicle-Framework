using System;
using DevTools.Testing;
using RimWorld;
using SmashTools;
using UnityEngine.Assertions;
using Verse;
using Verse.AI;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.VehiclePawn, TestCategoryNames.Pathing)]
[TestDescription(
  "Validate pathfinding behavior for multi-cell vehicles, ensuring reachability correctness based on vehicle size.")]
internal sealed class Test_VehiclePawn_Pathing
{
  private static CellRect GetGotoArea(VehiclePawn vehicle, out IntVec3 dest)
  {
    Assert.IsTrue(vehicle.Spawned);
    CellRect testArea = TestUtils.GetTestArea(vehicle.Position, vehicle.def.Size);
    dest = vehicle.Position + new IntVec3(0, 0, testArea.Height);
    CellRect adjustedArea = TestUtils.GetTestArea(dest, vehicle.def.size);
    TestUtils.PrepareArea(vehicle.Map, dest, vehicle.VehicleDef);
    return adjustedArea;
  }

  [Test]
  private void OrderGoto()
  {
    using VehicleGroup group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      permissions = VehiclePermissions.Mobile,
      drivers = 1,
      passengers = 1
    });
    group.Spawn();
    group.vehicle.ignition.Drafted = true;
    Assert.IsTrue(group.vehicle.Drafted);
    Assert.IsTrue(group.vehicle.CanMoveFinal);
    IntVec3 gotoLoc = group.vehicle.Position + new IntVec3(0, 0, 1);
    Assert.IsTrue(gotoLoc.Walkable(group.vehicle.VehicleDef, group.vehicle.Map));
    FloatMenuOptionProvider_OrderVehicle.PawnGotoAction(gotoLoc, group.vehicle, gotoLoc,
      Rot8.North);
    Assert.AreEqual(JobDefOf.Goto, group.vehicle.jobs.curJob.def);
  }

  [Test]
  [TestDescription("A vehicle ordered to the map edge exits when it reaches the closest outward-facing position.")]
  private void OrderGotoExitsMapEdge(
    [ParametersSource(typeof(Test_MapTest), nameof(Test_MapTest.VehicleSizes))] IntVec2 size)
  {
    Map map = Find.CurrentMap;
    using ThreadDisabler threads = new(map);
    using VehicleGroup group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      permissions = VehiclePermissions.Mobile | VehiclePermissions.Autonomous,
      size = size
    });
    VehiclePawn vehicle = group.vehicle;
    // The north exit grid extends one cell inward from the map edge.
    IntVec3 exitCell = new(map.Center.x, 0, map.Size.z - 2);
    int northOffset = vehicle.VehicleRect(IntVec3.Zero, Rot4.North).maxZ;
    IntVec3 destination = exitCell - IntVec3.North * northOffset;
    IntVec3 start = destination - IntVec3.North;
    TestUtils.PrepareArea(map, start, vehicle.VehicleDef);
    GenSpawn.Spawn(vehicle, start, map, Rot4.North);
    vehicle.ignition.Drafted = true;

    using VehiclePathFollower.SynchronousPathScope pathScope = new(group.vehicle.vehiclePather);

    // Enable RimWorld's exit grid for the home test map while ticking only the vehicle.
    using ScopedFieldRollback<ExitMapGrid, bool> enabled = new(map.exitMapGrid, "mapUsesExitGrid", true);
    using ScopedFieldRollback<ExitMapGrid, int> checkedTick =
      new(map.exitMapGrid, "lastCheckedMapTick", GenTicks.TicksGame);

    Assert.IsTrue(map.exitMapGrid.IsExitCell(exitCell));
    Assert.IsFalse(map.exitMapGrid.IsExitCell(exitCell - IntVec3.North));
    FloatMenuOptionProvider_OrderVehicle.PawnGotoAction(exitCell, vehicle, destination, Rot8.North);
    Assert.AreEqual(JobDefOf.Goto, vehicle.CurJobDef,
      $"Vehicle at {vehicle.Position} did not start its goto to {destination}.");
    Assert.IsTrue(vehicle.CurJob.exitMapOnArrival);
    for (int i = 0; i < 3 * VehiclePathFollower.MaxMoveTicks && vehicle.Spawned &&
      vehicle.CurJobDef == JobDefOf.Goto; i++)
    {
      vehicle.DoTick();
    }

    Expect.IsFalse(vehicle.Spawned,
      $"The vehicle stayed on the map at {vehicle.Position} after moving toward {destination}.");
  }

  [Test]
  private void OrderCorridorEvenWidth()
  {
    using ThreadDisabler td = new();
    using VehicleGroup group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      permissions = VehiclePermissions.Mobile,
      drivers = 1,
      passengers = 1,
      size = new IntVec2(2, 4)
    });
    group.Spawn();

    group.vehicle.ignition.Drafted = true;
    Assert.IsTrue(group.vehicle.Drafted);
    Assert.IsTrue(group.vehicle.CanMoveFinal);
    CellRect testArea = GetGotoArea(group.vehicle, out IntVec3 gotoLoc);
    using DestroyAreaScope das = new(group.vehicle.Map, testArea);
    DebugHelper.FillArea(testArea, group.vehicle.Map, ThingDefOf.Wall);
    CellRect corridor = CellRect.CenteredOn(gotoLoc, group.vehicle.def.size.x, testArea.Height);
    DebugHelper.DestroyArea(corridor, group.vehicle.Map);
    Expect.IsFalse(group.vehicle.CanReachVehicle(gotoLoc, PathEndMode.OnCell, Danger.Deadly));
  }

  [Test]
  private void OrderUnreachable()
  {
    using ThreadDisabler td = new();
    using VehicleGroup group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      permissions = VehiclePermissions.Mobile,
      drivers = 1,
      passengers = 1
    });
    group.Spawn();

    group.vehicle.ignition.Drafted = true;
    Assert.IsTrue(group.vehicle.Drafted);
    Assert.IsTrue(group.vehicle.CanMoveFinal);
    CellRect testArea = GetGotoArea(group.vehicle, out IntVec3 gotoLoc);
    using DestroyAreaScope das = new(group.vehicle.Map, testArea);
    DebugHelper.FillEdge(testArea, group.vehicle.Map, ThingDefOf.Wall);
    Expect.IsFalse(group.vehicle.CanReachVehicle(gotoLoc, PathEndMode.OnCell, Danger.Deadly));
  }

  public readonly struct DestroyAreaScope(Map map, CellRect rect) : IDisposable
  {
    void IDisposable.Dispose()
    {
      DebugHelper.DestroyArea(rect, map);
    }
  }
}
