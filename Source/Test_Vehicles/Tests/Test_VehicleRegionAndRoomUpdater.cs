using System;
using System.Threading;
using System.Threading.Tasks;
using DevTools.Testing;
using HarmonyLib;
using UnityEngine.Assertions;
using Verse;
using Verse.AI;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.RegionGeneration)]
[TestDescription("Region rebuild state, room assignment, and regeneration across grid lifetimes.")]
internal sealed class Test_VehicleRegionAndRoomUpdater : RegionTestFixture
{
  [Test]
  [TestDescription("PostInit connects the updater to the manager's region grid.")]
  private void PostInitBindsRegionGrid()
  {
    Context.Grid.Release();
    VehicleRegionAndRoomUpdater updater = new(Context, Context.Def, Context.Dirtyer);

    updater.PostInit();
    updater.Init();

    Expect.IsNotNull(Context.Grid.DirectGrid);
  }

  [Test]
  [TestDescription("Init enables an updater after the owning path grid is ready.")]
  private void InitEnablesUpdater()
  {
    Context.Updater.Release();

    Context.Updater.Init();

    Expect.IsTrue(Context.Updater.Enabled);
  }

  [Test]
  [TestDescription("An enabled updater requests its initial rebuild before it has dirty cells.")]
  private void AnythingToRebuildIncludesInitialBuild()
  {
    Assert.IsFalse(Context.Dirtyer.AnyDirty);

    Expect.IsTrue(Context.Updater.AnythingToRebuild);
  }

  [Test]
  [TestDescription("A clean, initialized updater has no pending rebuild.")]
  private void AnythingToRebuildIsFalseAfterDrain()
  {
    Context.Updater.TryRebuildVehicleRegions();

    Expect.IsFalse(Context.Updater.AnythingToRebuild);
  }

  [Test]
  [TestDescription("A new walkability change schedules a rebuild after initialization.")]
  private void AnythingToRebuildTracksNewDirtyWork()
  {
    Context.Updater.TryRebuildVehicleRegions();
    Context.SetPassable(Context.Cell);

    Expect.IsTrue(Context.Updater.AnythingToRebuild);
  }

  [Test]
  [TestDescription("Disable prevents queued region work from running.")]
  private void TryRebuildSkipsDisabledUpdater()
  {
    Context.SetPassable(Context.Cell);
    Context.Updater.SetIdle();

    Context.Updater.TryRebuildVehicleRegions();

    Expect.IsNull(Context.Grid.GetRegionAt(Context.Cell));
  }

  [Test]
  [TestDescription("Release disables the updater.")]
  private void ReleaseDisablesUpdater()
  {
    Context.Updater.Release();

    Expect.IsFalse(Context.Updater.Enabled);
  }

  [Test]
  [TestDescription("Release clears the completed-initial-build state.")]
  private void ReleaseClearsInitialization()
  {
    Context.Updater.TryRebuildVehicleRegions();
    Assert.IsTrue(Context.Updater.Initialized);

    Context.Updater.Release();

    Expect.IsFalse(Context.Updater.Initialized);
  }

  [Test]
  [TestDescription("After changing owners, initialization checks the new owner's path grid.")]
  private void ChangeOwnerUpdatesPathGrid()
  {
    Context.PathGrid.Release();
    Context.Updater.Release();

    Context.Updater.ChangeOwner(Context.OtherDef);
    Context.Updater.Init();

    Expect.IsTrue(Context.Updater.Enabled);
  }

  [Test]
  [TestDescription("A rebuild assigns the new region to a room.")]
  private void TryRebuildAssignsRegionToRoom()
  {
    Context.SetPassable(Context.Cell);
    Context.Updater.TryRebuildVehicleRegions();

    VehicleRegion region = Context.Grid.GetRegionAt(Context.Cell);
    Assert.IsNotNull(region);
    Expect.IsNotNull(region.Room);
  }

  [Test]
  [TestDescription("A failed flood fill retries the affected cell and publishes a complete region.")]
  [ErrorsAllowed("Exception thrown while generating region.*Injected path-grid lookup failure",
    "Failed to create region at")]
  private void RebuildRetriesAfterFloodFillFailure()
  {
    IntVec3 cell = Context.Cell;
    Context.Updater.TryRebuildVehicleRegions();
    Context.SetPassable(cell);

    bool failureInjected = false;
    Context.BeforeGetPathGrid = () =>
    {
      // The first neighbor probe runs after the flood fill writes the root.
      if (Context.Grid.GetRegionAt(cell) is null)
        return;

      failureInjected = true;
      Context.BeforeGetPathGrid = null;
      throw new InvalidOperationException("Injected path-grid lookup failure.");
    };

    Context.Updater.TryRebuildVehicleRegions();

    Assert.IsTrue(failureInjected, "The failure must occur after the root was written.");
    Assert.IsNull(Context.Grid.GetValidRegionAt(cell, rebuild: false));
    Expect.IsTrue(Context.Updater.AnythingToRebuild, "The failed cell must remain queued for a retry.");

    Context.Updater.TryRebuildVehicleRegions();

    VehicleRegion region = Context.Grid.GetValidRegionAt(cell, rebuild: false);
    Assert.IsNotNull(region);
    Expect.IsNotNull(region.Room);
  }

  [Test]
  [TestDescription("The first successful rebuild marks the updater initialized.")]
  private void TryRebuildCompletesInitialization()
  {
    Context.Updater.TryRebuildVehicleRegions();

    Expect.IsTrue(Context.Updater.Initialized);
  }

  [Test]
  [TestDescription("A full rebuild regenerates a valid region even when its cells are clean.")]
  private void RebuildAllRegeneratesCleanRegion()
  {
    Context.Updater.TryRebuildVehicleRegions();
    Context.SetPassable(Context.Cell);
    foreach (IntVec3 _ in Context.Dirtyer.ConsumeDirtyCells())
    {
    }
    int previousId = Context.NewRegion(Context.Cell, id: 1000).Id;

    Context.Updater.RebuildAllVehicleRegions();

    Expect.AreNotEqual(previousId, Context.Grid.GetRegionAt(Context.Cell).Id);
  }

  [Test]
  [TestDescription("After release and initialization, a rebuilt link connects the current generation's regions.")]
  private void RegenerateAfterReleaseRebindsLinkEndpoints()
  {
    CellRect chunk = VehicleRegion.ChunkAt(Context.Cell);
    IntVec3 west = new(chunk.maxX, 0, Context.Cell.z);
    IntVec3 east = west + IntVec3.East;
    Context.SetPassable(west);
    Context.SetPassable(east);
    Context.Updater.RebuildAllVehicleRegions();
    Assert.IsTrue(CurrentRegionsShareLink());

    Context.Updater.Release();
    Context.Updater.Init();
    Context.Updater.RebuildAllVehicleRegions();

    Expect.IsTrue(CurrentRegionsShareLink());
    return;

    bool CurrentRegionsShareLink()
    {
      VehicleRegion first = Context.Grid.GetRegionAt(west);
      VehicleRegion second = Context.Grid.GetRegionAt(east);
      Assert.IsNotNull(first);
      Assert.IsNotNull(second);
      using var links = first.Links;
      foreach (VehicleRegionLink link in links)
      {
        if (link.LinksRegions(first, second))
          return true;
      }
      return false;
    }
  }

  [Test, TestCategory(TestCategoryNames.Multithreading)]
  [TestDescription("The updater reports that a rebuild is in progress while its generation pass is suspended.")]
  private void UpdatingRegionIsTrueDuringBuild()
  {
    DuringFloodFill(() => Expect.IsTrue(Context.Updater.UpdatingRegion));
  }

  [Test, TestCategory(TestCategoryNames.Multithreading)]
  [TestDescription("A reader cannot get a partially generated region before linking and room assignment finish.")]
  private void LookupDoesNotExposeRegionMidBuild()
  {
    DuringFloodFill(() =>
      Expect.IsNull(Context.Grid.GetValidRegionAt(Context.Cell, rebuild: false)));
  }

  [Test, TestCategory(TestCategoryNames.Multithreading)]
  [TestDescription("A walkability notification cannot invalidate a region while it is being generated.")]
  private void WalkabilityChangeDoesNotInvalidateRegionMidBuild()
  {
    IntVec3 cell = Context.Cell;
    Task notification = new(() => Context.SetPassable(cell, passable: false));
    Thread notifier = new(notification.RunSynchronously) { IsBackground = true };
    try
    {
      DuringFloodFill(() =>
      {
        VehicleRegion region = Context.Grid.GetRegionAt(cell);
        Assert.IsNotNull(region);
        Assert.IsTrue(region.valid);

        notifier.Start();
        // Keep flood fill paused until the notification finishes or blocks.
        Assert.IsTrue(SpinWait.SpinUntil(() => notification.IsCompleted ||
          (notifier.ThreadState & ThreadState.WaitSleepJoin) != 0, BlockingSource.Timeout / 2),
          "The walkability notification neither completed nor blocked.");
        Expect.IsTrue(region.valid, "The notification invalidated the region during flood fill.");
      });
    }
    finally
    {
      if ((notifier.ThreadState & ThreadState.Unstarted) == 0)
      {
        Assert.IsTrue(notifier.Join(BlockingSource.Timeout), "The walkability notification did not finish.");
        notification.GetAwaiter().GetResult();
      }
    }

    Expect.IsTrue(Context.Updater.AnythingToRebuild, "The walkability change was lost.");
    Context.Updater.TryRebuildVehicleRegions();
    Expect.IsNull(Context.Grid.GetValidRegionAt(cell, rebuild: false));
  }

  [Test, TestCategory(TestCategoryNames.Multithreading)]
  [TestDescription("Reachability ignores a linked region until the rebuild publishes it.")]
  private void ReachabilityDoesNotCrossUnpublishedRegion()
  {
    CellRect chunk = VehicleRegion.ChunkAt(Context.Cell);
    IntVec3 bridge = new(Context.Cell.x, 0, chunk.minZ + 2);
    IntVec3 west = new(chunk.minX - 1, 0, bridge.z);
    IntVec3 east = new(chunk.maxX + 1, 0, bridge.z);
    for (int x = west.x; x <= east.x; x++)
    {
      Context.SetPassable(new IntVec3(x, 0, bridge.z));
    }
    // The tail provides link-generation probes after both ends of the crossing are linked.
    for (int z = bridge.z + 1; z < chunk.maxZ; z++)
    {
      Context.SetPassable(new IntVec3(bridge.x, 0, z));
    }
    Context.Updater.TryRebuildVehicleRegions();

    ChunkSearch search = new(Context, Context.Def, new VehicleReachabilityCache());
    ChunkSearch.Data data = new()
    {
      start = west,
      destination = east,
      pathEndMode = PathEndMode.OnCell,
      traverseParms = TraverseParms.For(TraverseMode.PassDoors)
    };
    Assert.IsTrue(search.CanReach(data), "The initial crossing must be connected.");

    Context.Dirtyer.NotifyWalkabilityChanged(bridge);
    DuringRebuild(_ => Context.Grid.GetRegionAt(bridge) is { valid: true, LinksCount: 2, Room: null },
      () =>
      {
        Assert.IsNotNull(Context.Grid.GetValidRegionAt(west, rebuild: false));
        Assert.IsNotNull(Context.Grid.GetValidRegionAt(east, rebuild: false));
        Assert.IsNull(Context.Grid.GetValidRegionAt(bridge, rebuild: false));
        Expect.IsFalse(search.CanReach(data), "The search crossed an unpublished region.");
      });

    Expect.IsTrue(search.CanReach(data), "The crossing should be reachable after publication.");
  }

  private void DuringFloodFill(Action inspect)
  {
    Context.Updater.TryRebuildVehicleRegions();
    Context.SetPassable(Context.Cell);
    // The north probe happens after flood fill writes the root.
    IntVec3 neighbor = Context.Cell + IntVec3.North;
    DuringRebuild(cell => cell == neighbor, inspect);
  }

  private void DuringRebuild(Func<IntVec3, bool> shouldPause, Action inspect)
  {
    using var source = new BlockingSource(Context.Grid.Source, shouldPause);
    AccessTools.PropertySetter(typeof(VehicleRegionGrid), nameof(VehicleRegionGrid.Source))
     .Invoke(Context.Grid, [source]);
    Task worker = Task.Run(Context.Updater.TryRebuildVehicleRegions);
    try
    {
      Assert.IsTrue(source.entered.Wait(BlockingSource.Timeout), "The region rebuild did not reach the gate.");
      inspect();
    }
    finally
    {
      source.resume.Set();
      worker.GetAwaiter().GetResult();
    }
  }

  private sealed class BlockingSource(IRegionSource source, Func<IntVec3, bool> shouldPause) :
    IRegionSource, IDisposable
  {
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private int visits;

    public readonly ManualResetEventSlim entered = new();
    public readonly ManualResetEventSlim resume = new();

    public RegionType ExpectedRegionType(IntVec3 cell, IPathingManager pathing, VehicleDef def)
    {
      if (shouldPause(cell) && Interlocked.Increment(ref visits) == 1)
      {
        entered.Set();
        if (!resume.Wait(Timeout))
          throw new TimeoutException("The region test did not release the rebuild.");
      }
      return source.ExpectedRegionType(cell, pathing, def);
    }

    public void Dispose()
    {
      entered.Dispose();
      resume.Dispose();
    }
  }
}
