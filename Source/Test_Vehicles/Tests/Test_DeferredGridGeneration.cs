using System;
using System.Linq;
using System.Threading;
using CoreLib.Performance;
using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using SmashTools;
using UnityEngine.Assertions;
using Verse;
using Urgency = Vehicles.DeferredGridGeneration.Urgency;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.Multithreading, TestCategoryNames.RegionGeneration)]
[TestDescription("Vehicle grid requests, urgency selection, and suppression of grid release passes.")]
internal sealed class Test_DeferredGridGeneration
{
  private static readonly TimeSpan WorkerTimeout = TimeSpan.FromSeconds(1);

  [ThreadStatic]
  private static Action<GridOwnerList<MapGridOwners.PathConfig>, VehicleDef> beforeForfeitOwnership;

  private VehiclePathingSystem pathing;
  private ThreadDisabler disabler;
  private ManualResetEventSlim workerEntered;
  private ManualResetEventSlim releaseWorker;
  private bool actionComplete;
  private Faction nonPlayerFaction;

  [OneTimeSetUp]
  private void CreateNonPlayerFaction()
  {
    nonPlayerFaction = new Faction { def = new FactionDef { isPlayer = false } };
  }

  [OneTimeTearDown]
  private void ReleaseNonPlayerFaction()
  {
    if (nonPlayerFaction != null)
    {
      Find.CurrentMap.pawnDestinationReservationManager.Notify_FactionRemoved(nonPlayerFaction);
    }
    nonPlayerFaction = null;
  }

  [TearDown]
  private void CleanUpGrids()
  {
    try
    {
      DrainWorker();
      ReleaseAllGrids();
    }
    finally
    {
      workerEntered?.Dispose();
      releaseWorker?.Dispose();
      workerEntered = null;
      releaseWorker = null;
      disabler?.Dispose();
      disabler = null;
      pathing = null;
    }
  }

  [Test]
  [TestDescription("A deferred request waits for the worker to generate the path grid.")]
  private void DeferredRequestRunsOnWorker()
  {
    DeferredGridGeneration generation = PrepareGrids(out VehicleDef owner);
    BlockWorker();
    generation.RequestGridsFor(owner, Urgency.Deferred);

    Assert.IsFalse(pathing[owner].VehiclePathGrid.Enabled);
    DrainWorker();
    Expect.IsTrue(pathing[owner].VehiclePathGrid.Enabled);
  }

  [Test]
  [TestDescription("A deferred request waits for the worker to generate the region grid.")]
  private void DeferredGeneration()
  {
    DeferredGridGeneration generation = PrepareGrids(out VehicleDef owner);
    BlockWorker();
    VehicleRegionAndRoomUpdater updater = pathing[owner].VehicleRegionAndRoomUpdater;

    generation.RequestGridsFor(owner, Urgency.Deferred);

    Assert.IsFalse(updater.Enabled);
    Assert.IsFalse(updater.Initialized);
    DrainWorker();
    Expect.IsTrue(updater.Enabled);
    Expect.IsTrue(updater.Initialized);
  }

  [Test]
  [TestDescription("A deferred request for ready grids adds no work to the worker queue.")]
  private void DeferredRequestSkipsReadyGrids()
  {
    DeferredGridGeneration generation = PrepareGrids(out VehicleDef owner);
    generation.RequestGridsFor(owner, Urgency.Urgent);
    BlockWorker();
    int queuedWork = pathing.dedicatedThread.QueueCount;

    generation.RequestGridsFor(owner, Urgency.Deferred);

    Expect.AreEqual(queuedWork, pathing.dedicatedThread.QueueCount);
  }

  [TestCase(Urgency.Urgent), TestCase(Urgency.None)]
  [TestDescription("A non-deferred request builds regions immediately while the worker is blocked.")]
  private void SynchronousRequestDoesNotWaitForWorker(Urgency urgency)
  {
    DeferredGridGeneration generation = PrepareGrids(out VehicleDef owner);
    BlockWorker();

    generation.RequestGridsFor(owner, urgency);

    Assert.IsFalse(Volatile.Read(ref actionComplete), "The worker completed prematurely.");
    Expect.IsTrue(pathing[owner].VehicleRegionAndRoomUpdater.Initialized);
  }

  [Test]
  [TestDescription("A deferred request builds regions immediately when the worker is unavailable.")]
  private void DeferredRequestFallsBackToSynchronousGeneration()
  {
    DeferredGridGeneration generation = PrepareGrids(out VehicleDef owner);
    Assert.IsFalse(pathing.ThreadAvailable);
    int queuedWork = pathing.dedicatedThread.QueueCount;

    generation.RequestGridsFor(owner, Urgency.Deferred);

    Expect.AreEqual(queuedWork, pathing.dedicatedThread.QueueCount);
    Expect.IsTrue(pathing[owner].VehicleRegionAndRoomUpdater.Initialized);
  }

  [Test]
  [TestDescription("A deferred spawn request made while release is queued rebuilds the region grid after teardown.")]
  private void DeferredSpawnRequestSurvivesQueuedRelease()
  {
    DeferredGridGeneration generation = PrepareGrids(out VehicleDef owner);
    generation.RequestGridsFor(owner, Urgency.Urgent);
    BlockWorker();
    QueueRelease(generation, owner);

    generation.RequestGridsFor(owner, Urgency.Deferred);
    DrainWorker();

    Expect.IsTrue(pathing[owner].VehicleRegionAndRoomUpdater.Initialized);
  }

  [Test]
  [TestDescription("An urgent request drains a pending release before rebuilding regions.")]
  private void UrgentRequestSurvivesQueuedRelease()
  {
    DeferredGridGeneration generation = PrepareGrids(out VehicleDef owner);
    generation.RequestGridsFor(owner, Urgency.Urgent);
    BlockWorker();
    QueueRelease(generation, owner);

    generation.RequestGridsFor(owner, Urgency.Urgent);

    Expect.IsTrue(pathing[owner].VehicleRegionAndRoomUpdater.Enabled);
  }

  [Test]
  [TestDescription("Unused-grid cleanup preserves regions when a deferred request transfers ownership during the pass.")]
  private void CleanupPreservesGridTransferredDuringPass()
  {
    DeferredGridGeneration generation = PrepareGrids(out _);
    MapGridOwners owners = pathing.GridOwners;
    VehicleDef owner = owners.AllOwners.FirstOrDefault(def =>
      PathingHelper.ShouldCreateRegions(def) && owners.GetPiggies(def).Any());
    // TODO - DefList, this should never need to skip. Instead, we should supply transient defs that share grids and
    // reserve array indices via DefList.
    if (owner == null)
    {
      Test.Skip("No movable vehicle defs share a region grid.");
      return;
    }

    VehicleDef newOwner = owners.GetPiggies(owner).First();
    VehicleRegionAndRoomUpdater updater = pathing[newOwner].VehicleRegionAndRoomUpdater;
    using ManualResetEventSlim generationFinished = new();
    using ScopedMethodHook hook = new(
      AccessTools.Method(typeof(GridOwnerList<MapGridOwners.PathConfig>), nameof(owners.TryForfeitOwnership)),
      prefix: new HarmonyMethod(typeof(Test_DeferredGridGeneration), nameof(BeforeForfeitOwnership)));

    try
    {
      BlockWorker(releaseWhenSuspending: true);
      generation.RequestGridsFor(newOwner, Urgency.Deferred);
      AsyncLongOperationAction signal = AsyncPool<AsyncLongOperationAction>.Get();
      signal.OnInvoke += generationFinished.Set;
      pathing.dedicatedThread.Enqueue(signal);

      beforeForfeitOwnership = (gridOwners, def) =>
      {
        if (gridOwners != owners || def != owner)
          return;

        // Cleanup has read the old owner. Let the worker finish the transfer before cleanup continues.
        releaseWorker.Set();
        // ReSharper disable once AccessToDisposedClosure
        generationFinished.Wait(TimeSpan.FromSeconds(1));
      };
      generation.DoIncrementalPass();
      Assert.IsTrue(releaseWorker.IsSet || generationFinished.IsSet,
        "Cleanup did not reach the ownership gate or drain the queued generation.");
      DrainWorker();

      Assert.AreEqual(newOwner, owners.GetOwner(owner));
      Assert.IsTrue(pathing[newOwner].VehiclePathGrid.Enabled);
      Expect.IsTrue(updater.Enabled);
      Expect.IsTrue(updater.Initialized);
    }
    finally
    {
      beforeForfeitOwnership = null;
      DrainWorker();
      owners.TransferOwnership(owner);
    }
  }

  private static void BeforeForfeitOwnership(GridOwnerList<MapGridOwners.PathConfig> __instance, VehicleDef ownerDef)
  {
    beforeForfeitOwnership?.Invoke(__instance, ownerDef);
  }

  [Test]
  [TestDescription("PassDisabler prevents an unused grid from being released during a pass.")]
  private void PassDisablerKeepsUnusedGrid()
  {
    DeferredGridGeneration generation = PrepareGrids(out VehicleDef owner);
    generation.RequestGridsFor(owner, Urgency.Urgent);
    using DeferredGridGeneration.PassDisabler passDisabler = new(generation);
    generation.DoPass();
    Expect.IsTrue(pathing[owner].VehiclePathGrid.Enabled);
  }

  [Test]
  [TestDescription("Disposing PassDisabler allows an unused grid to be released again.")]
  private void DisposingPassDisablerAllowsRelease()
  {
    DeferredGridGeneration generation = PrepareGrids(out VehicleDef owner);
    generation.RequestGridsFor(owner, Urgency.Urgent);
    using (new DeferredGridGeneration.PassDisabler(generation))
    {
      generation.DoPass();
      Assert.IsTrue(pathing[owner].VehiclePathGrid.Enabled);
    }
    generation.DoPass();
    Expect.IsFalse(pathing[owner].VehiclePathGrid.Enabled);
  }

  [TestCase(true, true, ExpectedResult = Urgency.Urgent)]
  [TestCase(true, false, ExpectedResult = Urgency.Deferred)]
  [TestCase(false, false, ExpectedResult = Urgency.Urgent)]
  [TestCase(false, true, ExpectedResult = Urgency.Urgent)]
  [TestDescription("A map's generation tick and faction determine its urgency.")]
  private Urgency MapUrgency(bool playerMap, bool generatedThisTick)
  {
    Map map = CreateUrgencyMap(playerMap ? Faction.OfPlayer : nonPlayerFaction, generatedThisTick);
    return DeferredGridGeneration.UrgencyFor(map);
  }

  [TestCase(VehicleFaction.Player, ExpectedResult = Urgency.Deferred)]
  [TestCase(VehicleFaction.Npc, ExpectedResult = Urgency.Urgent)]
  [TestCase(VehicleFaction.None, ExpectedResult = Urgency.Urgent)]
  [TestDescription("A vehicle's faction determines its urgency.")]
  private Urgency VehicleUrgency(VehicleFaction faction)
  {
    using VehicleGroup group = CreateUrgencyVehicle(faction);
    return DeferredGridGeneration.UrgencyFor(group.vehicle);
  }

  [TestCase(VehicleFaction.Player, ExpectedResult = Urgency.Deferred)]
  [TestCase(VehicleFaction.Npc, ExpectedResult = Urgency.Urgent)]
  [TestCase(VehicleFaction.None, ExpectedResult = Urgency.Urgent)]
  [TestDescription("A player map defers generation for player vehicles after the map's generation tick.")]
  private Urgency CombinedUrgencyOnPlayerMap(VehicleFaction faction)
  {
    Map map = CreateUrgencyMap(Faction.OfPlayer, generatedThisTick: false);
    using VehicleGroup group = CreateUrgencyVehicle(faction);
    return DeferredGridGeneration.UrgencyFor(map, group.vehicle);
  }

  [TestCase(VehicleFaction.Player, ExpectedResult = Urgency.Urgent)]
  [TestCase(VehicleFaction.Npc, ExpectedResult = Urgency.Urgent)]
  [TestCase(VehicleFaction.None, ExpectedResult = Urgency.Urgent)]
  [TestDescription("A player map generates urgently if generated this tick, regardless of the vehicle's faction.")]
  private Urgency UrgencyOnPlayerMapGeneratedThisTick(VehicleFaction faction)
  {
    Map map = CreateUrgencyMap(Faction.OfPlayer, generatedThisTick: true);
    using VehicleGroup group = CreateUrgencyVehicle(faction);
    return DeferredGridGeneration.UrgencyFor(map, group.vehicle);
  }

  [TestCase(false, VehicleFaction.Player, ExpectedResult = Urgency.Urgent)]
  [TestCase(true, VehicleFaction.Player, ExpectedResult = Urgency.Urgent)]
  [TestCase(false, VehicleFaction.Npc, ExpectedResult = Urgency.Urgent)]
  [TestCase(false, VehicleFaction.None, ExpectedResult = Urgency.Urgent)]
  [TestDescription("A non-player map requires urgent generation regardless of the vehicle's faction.")]
  private Urgency CombinedUrgencyOnNonPlayerMap(bool generatedThisTick, VehicleFaction faction)
  {
    Map map = CreateUrgencyMap(nonPlayerFaction, generatedThisTick);
    using VehicleGroup group = CreateUrgencyVehicle(faction);
    return DeferredGridGeneration.UrgencyFor(map, group.vehicle);
  }

  private DeferredGridGeneration PrepareGrids(out VehicleDef owner)
  {
    Map map = Find.CurrentMap;
    Assert.IsNotNull(map);
    pathing = map.GetCachedMapComponent<VehiclePathingSystem>();
    disabler = new ThreadDisabler(map);
    ReleaseAllGrids();

    var usedDefs = map.mapPawns.AllPawns
     .Concat(Find.World.worldPawns.AllPawnsAlive.Where(pawn => pawn.Faction is { IsPlayer: true }))
     .OfType<VehiclePawn>()
     .Select(vehicle => vehicle.VehicleDef)
     .ToHashSet();
    owner = pathing.GridOwners.AllOwners.First(def => PathingHelper.ShouldCreateRegions(def) && !usedDefs.Contains(def));
    return new DeferredGridGeneration(pathing);
  }

  private void ReleaseAllGrids()
  {
    if (pathing != null)
    {
      foreach (PathData data in pathing.PathData.AllPathData)
      {
        data.VehiclePathGrid.Release();
      }

      foreach (VehicleDef owner in pathing.GridOwners.AllOwners)
      {
        pathing[owner].VehicleRegionAndRoomUpdater.Release();
      }
    }
  }

  private void BlockWorker(bool releaseWhenSuspending = false)
  {
    Assert.IsTrue(pathing.ThreadAlive, "Dedicated thread not available.");
    DedicatedThread worker = pathing.dedicatedThread;
    workerEntered = new ManualResetEventSlim();
    releaseWorker = new ManualResetEventSlim();
    actionComplete = false;
    AsyncLongOperationAction blocker = AsyncPool<AsyncLongOperationAction>.Get();
    blocker.OnInvoke += () =>
    {
      workerEntered.Set();
      if (releaseWhenSuspending)
      {
        SpinWait.SpinUntil(() => releaseWorker.IsSet ||
          worker.State == DedicatedThread.ThreadState.Suspending, WorkerTimeout);
      }
      else
      {
        releaseWorker.Wait(WorkerTimeout);
      }
      Volatile.Write(ref actionComplete, true);
    };

    worker.Unsuspend();
    worker.Enqueue(blocker);
    Assert.IsTrue(workerEntered.Wait(WorkerTimeout), "The dedicated worker timed out.");
  }

  private void DrainWorker()
  {
    releaseWorker?.Set();
    if (pathing is { ThreadAlive: true })
    {
      pathing.dedicatedThread.Suspend();
    }
  }

  private void QueueRelease(DeferredGridGeneration generation, VehicleDef owner)
  {
    PathData data = pathing[owner];
    Assert.IsTrue(data.VehicleRegionAndRoomUpdater.Initialized);
    generation.DoPass();
    Assert.AreEqual(VehicleRegionAndRoomUpdater.GridState.Idle, data.VehicleRegionAndRoomUpdater.State);
  }

  private static Map CreateUrgencyMap(Faction faction, bool generatedThisTick)
  {
    Assert.IsNotNull(faction);
    Map map = new()
    {
      info = new MapInfo { parent = new Settlement() },
      generationTick = GenTicks.TicksGame - (generatedThisTick ? 0 : 1)
    };
    AccessTools.Field(typeof(MapParent), "factionInt").SetValue(map.Parent, faction);
    return map;
  }

  private VehicleGroup CreateUrgencyVehicle(VehicleFaction faction)
  {
    return VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      faction = faction switch
      {
        VehicleFaction.Player => Faction.OfPlayer,
        VehicleFaction.Npc => nonPlayerFaction,
        VehicleFaction.None => null,
        _ => throw new ArgumentOutOfRangeException(nameof(faction))
      }
    });
  }

  private enum VehicleFaction
  {
    Player,
    Npc,
    None
  }
}
