using System;
using System.IO;
using CoreLib;
using CoreLib.PathFinding;
using CoreLib.Performance;
using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using SmashTools;
using Unity.Mathematics;
using UnityEngine.Assertions;
using Verse;
using Verse.AI;
using Path = CoreLib.PathFinding.Path;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.VehiclePawn, TestCategoryNames.Pathing)]
[TestDescription("Vehicle path follower orders, movement, stopping, and path state.")]
internal sealed class Test_VehiclePawn_PathFollower
{
  private const int TickLimit = 10 * VehiclePathFollower.MaxMoveTicks;

  private VehicleGroup group;
  private ThreadDisabler threadDisabler;
  private ScopedFieldRollback<VehiclePathFollower, IPathFinder<PathSettings>> pathFinderOverride;
  private StraightPathFinder pathFinder;

  private VehiclePawn Vehicle => group.vehicle;

  private VehiclePathFollower Follower => Vehicle.vehiclePather;

  private IntVec3 Destination => Vehicle.Position + new IntVec3(0, 0, 4);

  [SetUp]
  private void SpawnVehicle()
  {
    threadDisabler = new ThreadDisabler();
    SpawnVehicleWithSize(IntVec2.One);
  }

  private void SpawnVehicleWithSize(IntVec2 size)
  {
    group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      permissions = VehiclePermissions.Mobile | VehiclePermissions.Autonomous,
      size = size
    });
    group.Spawn();
    Vehicle.ignition.Drafted = true;
    Assert.IsTrue(Vehicle.Drafted && Vehicle.CanMoveFinal);

    // Use predictable pathfinder that mocks scheduled requests, avoiding job scheduling mishaps.
    pathFinder = new StraightPathFinder();
    pathFinderOverride = new ScopedFieldRollback<VehiclePathFollower, IPathFinder<PathSettings>>(
        instance: Follower,
        name: "pathFinder",
        newValue: pathFinder);
  }

  [TearDown]
  private void DestroyVehicle()
  {
    pathFinderOverride.Dispose();
    group.Dispose();
    threadDisabler.Dispose();
  }

  [Test]
  [TestDescription("Path follower starts idle.")]
  private void NewFollowerIsIdle()
  {
    using VehiclePathFollower follower = new(Vehicle);
    Expect.ReferencesAreEqual(Vehicle, follower.vehicle);
    Expect.IsFalse(follower.Moving);
  }

  [Test]
  [TestDescription("Path follower starts with ordinary path search settings.")]
  private void PlayerPathSearch()
  {
    Expect.AreEqual(PathSettings.GridSetting.None, Follower.PathSearch);
  }

  [Test, TestCategory(TestCategoryNames.Events)]
  [TestDescription("The faction-change event enables wall breaching and avoid grid for hostile vehicles.")]
  private void FactionChangeUpdatesPathSearch()
  {
    Faction pirates = new() { def = FactionDefOf.Pirate };
    try
    {
      foreach (Faction faction in Find.FactionManager.AllFactionsListForReading)
      {
        pirates.SetRelation(new FactionRelation
        {
          other = faction,
          kind = faction == Faction.OfPlayer ? FactionRelationKind.Hostile : FactionRelationKind.Ally
        });
      }

      Assert.IsTrue(pirates.HostileTo(Faction.OfPlayer));
      Vehicle.SetFaction(pirates);
      Expect.AreEqual(PathSettings.GridSetting.BreachWalls | PathSettings.GridSetting.UseAvoidGrid,
        Follower.PathSearch);
    }
    finally
    {
      pirates.RemoveAllRelations();
    }
  }

  [Test]
  [TestDescription("Starting a path sets destination.")]
  private void StartPathSetsDestination()
  {
    IntVec3 destination = Destination;
    Follower.StartPath(destination, PathEndMode.OnCell);
    Expect.AreEqual(new LocalTargetInfo(destination), Follower.Destination);
  }

  [Test]
  [TestDescription("An undrafted vehicle cannot start moving.")]
  private void StartPathWhileUndrafted()
  {
    Vehicle.ignition.Drafted = false;
    Follower.StartPath(Destination, PathEndMode.OnCell);
    Expect.IsFalse(Follower.Moving);
  }

  [Test]
  [TestDescription("Starting a path to the current position completes immediately.")]
  private void StartPathAtDestination()
  {
    Follower.StartPath(Vehicle.Position, PathEndMode.OnCell);
    Expect.IsFalse(Follower.Moving);
  }

  [Test]
  [TestDescription("A destination blocked by a wall is rejected by the reachability check.")]
  private void StartPathToUnreachableCell()
  {
    IntVec3 destination = Destination;
    Building wall = SpawnWall(destination);
    using ScopeEntity entity = new(wall);
    Follower.StartPath(destination, PathEndMode.OnCell);
    Expect.IsFalse(Follower.Moving);
  }

  [Test]
  [TestDescription("An ordered move starts a Goto job for the requested cell.")]
  private void OrderMoveCreatesGotoJob()
  {
    IntVec3 destination = Destination;
    Assert.IsTrue(Follower.TryOrderMoveTo(new PathOrderData
    {
      destination = destination
    }));
    Assert.AreEqual(JobDefOf.Goto, Vehicle.CurJobDef);
    Expect.AreEqual(destination, Vehicle.CurJob.targetA.Cell);
  }

  [Test]
  [TestDescription("An ordered move passes the map-exit flag to the Goto job.")]
  private void OrderMoveSetsExitMapOnArrival()
  {
    Assert.IsTrue(Follower.TryOrderMoveTo(new PathOrderData
    {
      destination = Destination,
      exitMapOnArrival = true
    }));
    Expect.IsTrue(Vehicle.CurJob.exitMapOnArrival);
  }

  [Test]
  [TestDescription("A queued move extends the active route without replacing its Goto job.")]
  private void OrderMoveQueuesAnotherDestination()
  {
    IntVec3 destination = Destination;
    Assert.IsTrue(Follower.TryOrderMoveTo(new PathOrderData { destination = destination }));
    if (!Follower.Moving)
    {
      Vehicle.jobs.JobTrackerTick();
    }
    TickUntil(() => Follower.curPath != null);
    Job job = Vehicle.CurJob;
    IntVec3 queuedDestination = destination + IntVec3.North;

    using ScopedMethodHook queueOrder = new(
      AccessTools.PropertyGetter(typeof(KeyBindingDef), nameof(KeyBindingDef.IsDownEvent)),
      postfix: new HarmonyMethod(typeof(Test_VehiclePawn_PathFollower), nameof(HoldQueueOrder)));
    Assert.IsTrue(Follower.TryOrderMoveTo(new PathOrderData { destination = queuedDestination }));
    TickUntil(() => Follower.Destination.Cell == queuedDestination);

    Expect.ReferencesAreEqual(job, Vehicle.CurJob);
    Expect.AreEqual(queuedDestination, Follower.curPath.LastNode);
  }

  [Test, TestCategory(TestCategoryNames.TickBehavior)]
  [TestDescription("A pending path request leaves the vehicle stationary until its result is ready.")]
  private void TickWhileCalculating()
  {
    IntVec3 position = Vehicle.Position;
    pathFinder.CompleteRequests = false;
    Follower.StartPath(Destination, PathEndMode.OnCell);
    Follower.PatherTick();
    Follower.PatherTick();

    Expect.AreEqual(VehiclePathFollower.PathRequestStatus.Calculating, Follower.RequestStatus);
    Expect.AreEqual(position, Vehicle.Position);
  }

  [Test, TestCategory(TestCategoryNames.TickBehavior)]
  [TestDescription("A failed path request ends movement.")]
  private void TickRejectsInvalidPath()
  {
    pathFinder.ReturnInvalidPath = true;
    Follower.StartPath(Destination, PathEndMode.OnCell);
    Follower.PatherTick();
    Follower.PatherTick();

    Expect.IsFalse(Follower.Moving);
  }

  [Test, TestCategory(TestCategoryNames.TickBehavior)]
  [TestDescription("Ticking the follower moves the vehicle to its destination and ends the route.")]
  private void TickMovesToDestination()
  {
    IntVec3 destination = Destination;
    Follower.StartPath(destination, PathEndMode.OnCell);
    Assert.IsTrue(Follower.Moving);
    TickUntil(() => !Follower.Moving);

    Expect.AreEqual(destination, Vehicle.Position);
  }

  [Test]
  [TestDescription("The end rotation is applied when the vehicle arrives.")]
  private void SetEndRotationAppliesOnArrival()
  {
    Follower.StartPath(Destination, PathEndMode.OnCell);
    Assert.IsTrue(Follower.Moving);
    Follower.SetEndRotation(Rot8.West);
    TickUntil(() => !Follower.Moving);

    Expect.AreEqual(Rot8.West, Vehicle.FullRotation);
  }

  [Test]
  [TestDescription("Stopping immediately clears the active path and resets the movement target.")]
  private void StopDeadClearsActivePath()
  {
    StartFollowingPath();
    Follower.StopDead();

    Expect.IsFalse(Follower.Moving);
    Expect.IsNull(Follower.curPath);
    Expect.AreEqual(Vehicle.Position, Follower.nextCell);
  }

  [Test]
  [TestDescription("Stopping while pathfinding disposes the outstanding request.")]
  private void StopDeadDisposesPendingRequest()
  {
    pathFinder.CompleteRequests = false;
    Follower.StartPath(Destination, PathEndMode.OnCell);
    Follower.PatherTick();
    Assert.IsNotNull(pathFinder.LastRequest);

    Follower.StopDead();

    Expect.IsTrue(pathFinder.LastRequest.Disposed);
    Expect.AreEqual(VehiclePathFollower.PathRequestStatus.None, Follower.RequestStatus);
  }

  [Test]
  [TestDescription("Losing movement permissions stops the vehicle.")]
  private void RecalculatePermissionsStopsImmobileVehicle()
  {
    StartFollowingPath();
    Vehicle.movementStatus = VehicleMovementStatus.Offline;
    Follower.RecalculatePermissions();

    Expect.IsFalse(Follower.Moving);
  }

  [Test, TestCategory(TestCategoryNames.Events)]
  [TestDescription("Turning off the ignition stops the vehicle.")]
  private void IgnitionOffStopsMovement()
  {
    StartFollowingPath();
    Vehicle.ignition.Drafted = false;

    Expect.IsFalse(Follower.Moving);
  }

  [Test]
  [TestDescription("A path failure notifies the current job driver.")]
  private void PatherFailedNotifiesJobDriver()
  {
    Vehicle.jobs.StartJob(JobMaker.MakeJob(JobDefOf_Vehicles.IdleVehicle, Vehicle), JobCondition.InterruptForced);
    JobDriver driver = Vehicle.jobs.curDriver;
    Assert.IsTrue(driver is JobDriver_IdleVehicle);
    StartFollowingPath();

    Follower.PatherFailed();

    Expect.ReferencesAreNotEqual(Vehicle.jobs.curDriver, driver);
  }

  [Test]
  [TestDescription("Braking stops the vehicle early.")]
  private void EngageBrakesStopsMovement()
  {
    IntVec3 destination = Destination;
    StartFollowingPath();
    Follower.EngageBrakes();
    TickUntil(() => !Follower.Moving);

    Expect.IsTrue(Vehicle.Position != destination);
  }

  [Test]
  [TestDescription("Braking before a path is requested stops the vehicle dead.")]
  private void EngageBrakesWithoutPath()
  {
    Follower.StartPath(Destination, PathEndMode.OnCell);
    Assert.IsTrue(Follower.Moving);

    Follower.EngageBrakes();
    Expect.IsFalse(Follower.Moving);
  }

  [Test]
  [TestDescription("Teleporting discards the route and synchronizes the next cell with the new position.")]
  private void TeleportStopsMovement()
  {
    StartFollowingPath();
    Vehicle.Position += IntVec3.East;
    Follower.Notify_Teleported();

    Expect.IsFalse(Follower.Moving);
    Expect.AreEqual(Vehicle.Position, Follower.nextCell);
  }

  [Test]
  [TestDescription("Resetting position reinitializes the pending cell transition.")]
  private void ResetToCurrentPositionClearsTransition()
  {
    StartFollowingPath();
    Assert.IsTrue(Follower.nextCell != Vehicle.Position);
    Follower.ResetToCurrentPosition();

    Expect.AreEqual(Vehicle.Position, Follower.nextCell);
    Expect.AreEqual(0f, Follower.nextCellCostLeft);
    Expect.AreEqual(1f, Follower.nextCellCostTotal);
  }

  [Test, TestCategory(TestCategoryNames.TickBehavior)]
  [TestDescription("Wait holds the vehicle at its current position until the specified ticks elapse.")]
  private void WaitDelaysEnteringNextCell()
  {
    StartFollowingPath();
    TickUntil(() => Follower.nextCellCostLeft <= 0);
    IntVec3 position = Vehicle.Position;
    IntVec3 nextCell = Follower.nextCell;

    Follower.Wait(ticks: 2);
    Follower.PatherTick();
    Expect.IsTrue(Follower.Waiting);
    Follower.PatherTick();

    Expect.AreEqual(position, Vehicle.Position);
    Expect.IsFalse(Follower.Waiting);
    Follower.PatherTick();
    Expect.AreEqual(nextCell, Vehicle.Position);
  }

  [Test]
  [TestDescription("A shorter wait overwrites the longer wait already in progress.")]
  private void WaitDoesNotShortenExistingWait()
  {
    StartFollowingPath();
    TickUntil(() => Follower.nextCellCostLeft <= 0);
    Follower.Wait(ticks: 2);
    Follower.Wait(ticks: 1);

    Follower.PatherTick();

    Expect.IsFalse(Follower.Waiting);
  }

  [Test, TestCategory(TestCategoryNames.TickBehavior)]
  [TestDescription("A conditional wait holds the vehicle at its position while its condition is true.")]
  private void WaitUntilPredicateReleasesMovement()
  {
    StartFollowingPath();
    TickUntil(() => Follower.nextCellCostLeft <= 0);
    IntVec3 position = Vehicle.Position;
    IntVec3 nextCell = Follower.nextCell;
    WaitCondition condition = new();

    Follower.WaitUntil(condition.Condition);

    Follower.PatherTick();
    Expect.AreEqual(position, Vehicle.Position);

    condition.ShouldWait = false;
    Follower.PatherTick();
    Expect.AreEqual(nextCell, Vehicle.Position);
  }

  [Test]
  [TestDescription("An idle follower has no last passable path cell.")]
  private void LastPassableCellWithoutPath()
  {
    Expect.AreEqual(IntVec3.Invalid, Follower.LastPassableCellInPath);
  }

  [Test]
  [TestDescription("An unobstructed path reports its destination as the last passable cell.")]
  private void LastPassableCellIsDestination()
  {
    IntVec3 destination = Destination;
    StartFollowingPath();

    Expect.AreEqual(destination, Follower.LastPassableCellInPath);
  }

  [Test]
  [TestDescription("When the destination becomes impassable, the last passable cell is found along the route.")]
  private void LastPassableCellFallsBackToPath()
  {
    IntVec3 destination = Destination;
    StartFollowingPath();
    Building wall = SpawnWall(destination);
    using ScopeEntity entity = new(wall);
    Expect.AreEqual(destination - IntVec3.North, Follower.LastPassableCellInPath);
  }

  [Test]
  [TestDescription("An empty next cell has no blocking building.")]
  private void BuildingBlockingNextPathCellIsNullOnOpenCell()
  {
    StartFollowingPath();
    Expect.IsNull(Follower.BuildingBlockingNextPathCell());
  }

  [Test]
  [TestDescription("An impassable building in the next cell is reported as the obstruction.")]
  private void BuildingBlockingNextPathCellFindsWall()
  {
    StartFollowingPath();
    Building wall = SpawnWall(Follower.nextCell);
    using ScopeEntity entity = new(wall);
    Expect.ReferencesAreEqual(wall, Follower.BuildingBlockingNextPathCell());
  }

  [Test, TestCategory(TestCategoryNames.TickBehavior)]
  [TestDescription("The follower does not enter a path cell after an impassable building appears on it.")]
  [ErrorsAllowed("entering .* which is impassable")]
  private void DoesNotEnterWallBuiltAcrossActivePath()
  {
    StartFollowingPath();
    IntVec3 blocked = Follower.nextCell;
    Assert.AreNotEqual(Vehicle.Position, blocked);
    using ScopeEntity wall = new(SpawnWall(blocked));
    Assert.IsFalse(Vehicle.DrivableFast(blocked));
    Assert.IsTrue(Vehicle.CanTraverseTerrainAt(blocked));

    TickUntil(() => Vehicle.Position == blocked || !Follower.Moving);

    Expect.AreNotEqual(blocked, Vehicle.Position);
  }

  [Test, TestCategory(TestCategoryNames.TickBehavior)]
  [TestDescription("The follower avoids a new wall off-center inside its prepared next footprint.")]
  private void DoesNotOverlapWallBuiltInNextFootprint()
  {
    pathFinderOverride.Dispose();
    group.Dispose();
    SpawnVehicleWithSize(new IntVec2(3, 3));

    StartFollowingPath();
    IntVec3 start = Vehicle.Position;
    IntVec3 next = Follower.nextCell;
    Assert.AreEqual(start + IntVec3.North, next);
    CellRect nextFootprint = Vehicle.VehicleRect(next, Vehicle.Rotation);
    IntVec3 blocked = new(nextFootprint.maxX, 0, nextFootprint.maxZ);
    Assert.AreNotEqual(next.x, blocked.x);
    Assert.IsFalse(Vehicle.VehicleRect().Contains(blocked));

    using ScopeEntity wall = new(SpawnWall(blocked));
    Assert.IsTrue(Vehicle.DrivableFast(next), "The center cell must remain clear.");
    Assert.IsFalse(Vehicle.DrivableFast(blocked));

    TickUntil(() => Vehicle.Position != start || !Follower.Moving);

    Expect.IsFalse(Vehicle.VehicleRect().Contains(blocked));
  }

  [Test]
  [TestDescription("Checking recovery on a drivable cell leaves the vehicle in place.")]
  private void RecoverFromWalkablePosition()
  {
    IntVec3 position = Vehicle.Position;
    Assert.IsTrue(Vehicle.Drivable(position));

    Expect.IsTrue(Follower.TryRecoverFromUnwalkablePosition(error: false));
    Expect.AreEqual(position, Vehicle.Position);
  }

  [Test]
  [TestDescription("Recovery from an impassable cell relocates the vehicle to a drivable cell.")]
  private void RecoverFromUnwalkablePosition()
  {
    Map map = Vehicle.Map;
    IntVec3 position = Vehicle.Position;
    TerrainDef terrain = map.terrainGrid.TerrainAt(position);
    try
    {
      map.terrainGrid.SetTerrain(position, TerrainDefOf.WaterDeep);
      Assert.IsFalse(Vehicle.Drivable(position));
      Assert.IsTrue(Vehicle.Drivable(position + IntVec3.North));

      Expect.IsTrue(Follower.TryRecoverFromUnwalkablePosition(error: false));
      Expect.IsTrue(Vehicle.Position != position && Vehicle.Drivable(Vehicle.Position));
    }
    finally
    {
      map.terrainGrid.SetTerrain(position, terrain);
    }
  }

  [Test]
  [TestDescription("Resuming after load leaves an idle follower idle.")]
  private void ResumeAfterLoadWhileIdle()
  {
    Follower.TryResumePathingAfterLoading();
    Expect.IsFalse(Follower.Moving);
  }

  [Test]
  [TestDescription("An active destination is restored from the save and can be requested again.")]
  private void ResumeSavedPath()
  {
    IntVec3 destination = Destination;
    Follower.StartPath(destination, PathEndMode.OnCell);
    Assert.IsTrue(Follower.Moving);

    using VehiclePathFollower restored = SaveAndReloadFollower();
    Expect.AreEqual(new LocalTargetInfo(destination), restored.Destination);
    using ScopedFieldRollback<VehiclePathFollower, IPathFinder<PathSettings>> restoreFinder =
      new(restored, "pathFinder", pathFinder);
    restored.TryResumePathingAfterLoading();
    restored.PatherTick();

    Expect.IsTrue(restored.Moving);
    Expect.IsNotNull(pathFinder.LastRequest);
  }

  [Test]
  [TestDescription("A cardinal step uses the vehicle's cardinal movement ticks.")]
  private void MoveTicksAtCardinal()
  {
    IntVec3 from = Vehicle.Position;
    Expect.AreEqual(Vehicle.TicksPerMoveCardinal,
      VehiclePathFollower.MoveTicksAt(Vehicle, from, from + IntVec3.North));
  }

  [Test]
  [TestDescription("A diagonal step uses the vehicle's diagonal movement ticks.")]
  private void MoveTicksAtDiagonal()
  {
    IntVec3 from = Vehicle.Position;
    Expect.AreEqual(Vehicle.TicksPerMoveDiagonal,
      VehiclePathFollower.MoveTicksAt(Vehicle, from, from + new IntVec3(1, 0, 1)));
  }

  [Test]
  [TestDescription("The public movement cost includes the path grid cost of the destination cell.")]
  private void CostToMoveIntoCellIncludesGridCost()
  {
    IntVec3 from = Vehicle.Position;
    IntVec3 to = from + IntVec3.North;
    Map map = Vehicle.Map;
    using SetTerrainOnDispose restore = new(map, map.terrainGrid.TerrainAt(to), CellRect.SingleCell(to));
    map.terrainGrid.SetTerrain(to, DefDatabase<TerrainDef>.GetNamed("Sand"));
    VehiclePathGrid grid = map.GetCachedMapComponent<VehiclePathingSystem>()[Vehicle.VehicleDef].VehiclePathGrid;
    int gridCost = grid.PerceivedPathCostAt(to);
    Assert.IsTrue(gridCost > 0);
    float expected = Vehicle.TicksPerMoveCardinal + gridCost;
    Assert.IsNull(Vehicle.CurJob);
    Assert.IsTrue(expected is >= 1 and < VehiclePathFollower.MaxMoveTicks);

    Expect.AreEqual(expected, VehiclePathFollower.CostToMoveIntoCell(Vehicle, from, to));
  }

  [Test]
  [TestDescription("The path footprint uses the center, rotation, and vehicle dimensions.")]
  private void EntityRectAtUsesRequestedPose()
  {
    using VehicleGroup rectangular = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      permissions = VehiclePermissions.Mobile | VehiclePermissions.Autonomous,
      size = new IntVec2(1, 3)
    });
    EntityRect rect = VehiclePathFollower.EntityRectAt(rectangular.vehicle, new IntVec3(10, 0, 20), Rot8.East);

    Expect.AreEqual(new int2(10, 20), rect.position);
    Expect.AreEqual(new int2(1, 3), rect.size);
    Expect.AreEqual(Rot8.East.AsInt, rect.orientation.AsInt);
  }

  [Test]
  [TestDescription("Disposing a follower releases its active path.")]
  private void DisposeReleasesPath()
  {
    VehiclePathFollower follower = new(Vehicle);
    VehiclePath path = AsyncPool<VehiclePath>.Get();
    path.AddNode(Vehicle.Position);
    path.Init(usedHeuristics: false);
    follower.curPath = path;

    follower.Dispose();

    Expect.IsFalse(path.IsValid);
  }

  [Test]
  [TestDescription("Disposing a follower releases an outstanding path request.")]
  private void DisposeReleasesPendingRequest()
  {
    pathFinder.CompleteRequests = false;
    Follower.StartPath(Destination, PathEndMode.OnCell);
    Follower.PatherTick();
    Assert.IsNotNull(pathFinder.LastRequest);

    Follower.Dispose();

    Expect.IsTrue(pathFinder.LastRequest.Disposed);
  }

  private void StartFollowingPath()
  {
    Follower.StartPath(Destination, PathEndMode.OnCell);
    Assert.IsTrue(Follower.Moving);
    TickUntil(() => Follower.curPath != null);
  }

  private Building SpawnWall(IntVec3 cell)
  {
    Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel);
    return (Building)GenSpawn.Spawn(wall, cell, Vehicle.Map);
  }

  private void TickUntil(Func<bool> condition)
  {
    for (int i = 0; i < TickLimit && !condition(); i++)
    {
      Follower.PatherTick();
    }
    Assert.IsTrue(condition(), "The follower did not reach the expected state within the tick limit.");
  }

  private VehiclePathFollower SaveAndReloadFollower()
  {
    string file = System.IO.Path.GetTempFileName();
    try
    {
      VehiclePathFollower follower = Follower;
      Scribe.saver.InitSaving(file, "test");
      Scribe_Deep.Look(ref follower, "follower", Vehicle);
      Scribe.saver.FinalizeSaving();

      VehiclePathFollower restored = null;
      Scribe.loader.InitLoading(file);
      Scribe_Deep.Look(ref restored, "follower", Vehicle);
      Scribe.loader.FinalizeLoading();
      Assert.IsNotNull(restored);
      return restored;
    }
    finally
    {
      Scribe.ForceStop();
      File.Delete(file);
    }
  }

  private static void HoldQueueOrder(KeyBindingDef __instance, ref bool __result)
  {
    if (__instance == KeyBindingDefOf.QueueOrder)
      __result = true;
  }

  private sealed class WaitCondition
  {
    public bool ShouldWait { get; set; } = true;

    public bool Condition()
    {
      return ShouldWait;
    }
  }

  private sealed class StraightPathFinder : IPathFinder<PathSettings>
  {
    public bool CompleteRequests { get; set; } = true;

    public bool ReturnInvalidPath { get; set; }

    public PathResult LastRequest { get; private set; }

    public Path FindPath(Path.Node start, Path.Node end, PathSettings context)
    {
      Assert.AreEqual(start.x, end.x);
      Path path = new();
      if (ReturnInvalidPath)
        return path;

      for (int z = end.y; z >= start.y; z--)
        path.Add(new Path.Node(start.x, z));
      path.IsValid = true;
      path.ResetPathToStart();
      return path;
    }

    public IPathPromise RequestPath(Path.Node start, Path.Node end, PathSettings context)
    {
      LastRequest = new PathResult(FindPath(start, end, context), CompleteRequests);
      return LastRequest;
    }
  }

  private sealed class PathResult(Path path, bool completed) : IPathPromise
  {
    public bool IsCompleted => completed;

    public bool Disposed { get; private set; }

    public Path GetPath()
    {
      Assert.IsTrue(IsCompleted && !Disposed);
      return path;
    }

    public void Cancel()
    {
      Dispose();
    }

    public void Dispose()
    {
      Disposed = true;
    }
  }
}
