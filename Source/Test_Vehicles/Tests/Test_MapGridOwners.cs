using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DevTools.Testing;
using SmashTools;
using SmashTools.Collections;
using UnityEngine.Assertions;
using Verse;
using TestType = DevTools.Testing.TestType;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.RegionGeneration)]
[TestDescription("Ownership of shared vehicle region grids on a map, including lookups and transfers.")]
internal sealed class Test_MapGridOwners
{
  private VehicleGroup groupA;
  private VehicleGroup groupB;
  private MockPathingManager pathing;

  private VehicleDef VehicleDefA => groupA.vehicle.VehicleDef;

  private VehicleDef VehicleDefB => groupB.vehicle.VehicleDef;

  [SetUp]
  private void CreateGridOwners()
  {
    Map map = Find.CurrentMap;
    Assert.IsNotNull(map);
    groupA = CreateGroup(0);
    groupB = CreateGroup(1);
    pathing = new MockPathingManager(map, [VehicleDefA, VehicleDefB]);
    pathing.GridOwners.TransferOwnership(VehicleDefA);
    return;

    static VehicleGroup CreateGroup(int defIndex)
    {
      VehicleGroup group = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
      {
        permissions = VehiclePermissions.Mobile,
        passengers = 1,
        size = new IntVec2(1, 1)
      });
      VehicleDef vehicleDef = group.vehicle.VehicleDef;
      vehicleDef.DefIndex = defIndex;
      Assert.IsTrue(PathingHelper.ShouldCreateRegions(vehicleDef));
      return group;
    }
  }

  [TearDown]
  private void DestroyVehicleGroups()
  {
    groupA.Dispose();
    groupB.Dispose();
    groupA = null;
    groupB = null;
    pathing = null;
  }

  [Test]
  [TestDescription("Checking ownership by vehicle def identifies the owner among defs that share a region grid.")]
  private void IsOwnerByVehicleDef()
  {
    Expect.IsTrue(pathing.GridOwners.IsOwner(VehicleDefA));
    Expect.IsFalse(pathing.GridOwners.IsOwner(VehicleDefB));
  }

  [Test]
  [TestDescription("Checking ownership by def index identifies the owner among defs that share a region grid.")]
  private void IsOwnerById()
  {
    Expect.IsTrue(pathing.GridOwners.IsOwner(VehicleDefA));
    Expect.IsFalse(pathing.GridOwners.IsOwner(VehicleDefB));
  }

  [Test]
  [TestDescription("Looking up either vehicle def returns the same region grid owner.")]
  private void GetOwner()
  {
    Expect.ReferencesAreEqual(VehicleDefA, pathing.GridOwners.GetOwner(VehicleDefA));
    Expect.ReferencesAreEqual(VehicleDefA, pathing.GridOwners.GetOwner(VehicleDefB));
  }

  [Test]
  [TestDescription("Enumerating all piggies returns only the vehicle def sharing its owner's region grid.")]
  private void AllPiggies()
  {
    var piggies = pathing.GridOwners.AllPiggies.ToList();
    Expect.AreEqual(expected: 1, piggies.Count);
    Expect.ReferencesAreEqual(VehicleDefB, piggies[0]);
  }

  [Test]
  [TestDescription("Enumerating piggies for the owner returns the vehicle def that shares its region grid.")]
  private void GetPiggies()
  {
    var piggies = pathing.GridOwners.GetPiggies(VehicleDefA).ToList();
    Assert.AreEqual(expected: 1, piggies.Count);
    Expect.ReferencesAreEqual(VehicleDefB, piggies[0]);
  }

  [Test]
  [TestDescription("Transferring ownership to a piggy makes it the sole region grid owner.")]
  private void TransferOwnershipToPiggy()
  {
    Assert.IsTrue(pathing.GridOwners.IsOwner(VehicleDefA));
    Assert.IsFalse(pathing.GridOwners.IsOwner(VehicleDefB));
    pathing.GridOwners.TransferOwnership(VehicleDefB);
    Expect.IsFalse(pathing.GridOwners.IsOwner(VehicleDefA));
    Expect.IsTrue(pathing.GridOwners.IsOwner(VehicleDefB));
  }

  [Test, TestCategory(TestCategoryNames.Multithreading)]
  [TestDescription("An owner lookup cannot observe the change before the owner list is updated.")]
  private void GetOwnerCannotSeeHalfFinishedTransfer()
  {
    VehicleDef oldOwner = VehicleDefA;
    VehicleDef newOwner = VehicleDefB;
    TestMapGridOwners owners = new(pathing, [oldOwner, newOwner]);
    Assert.AreEqual(oldOwner, owners.GetOwner(newOwner));

    TimeSpan timeout = TimeSpan.FromSeconds(10);
    Task transfer = new(() => owners.TransferOwnership(newOwner));
    Thread worker = new(transfer.RunSynchronously) { IsBackground = true };
    try
    {
      lock (owners.TransferLock)
      {
        worker.Start();
        // The old transfer writes the mapping before it reaches this lock.
        Assert.IsTrue(SpinWait.SpinUntil(() => transfer.IsCompleted ||
          (worker.ThreadState & ThreadState.WaitSleepJoin) != 0, timeout),
          "The transfer did not reach the ownership lock.");
        Expect.ReferencesAreEqual(oldOwner, owners.GetOwner(oldOwner));
      }
    }
    finally
    {
      if ((worker.ThreadState & ThreadState.Unstarted) == 0)
      {
        Assert.IsTrue(worker.Join(timeout), "The ownership transfer did not finish.");
        transfer.GetAwaiter().GetResult();
      }
    }
    Expect.ReferencesAreEqual(newOwner, owners.GetOwner(oldOwner));
  }

  [Test]
  [TestDescription("Transferring ownership to the current owner preserves the existing ownership.")]
  private void TransferOwnershipExistingOwner()
  {
    Assert.IsTrue(pathing.GridOwners.IsOwner(VehicleDefA));
    Assert.IsFalse(pathing.GridOwners.IsOwner(VehicleDefB));
    pathing.GridOwners.TransferOwnership(VehicleDefA);
    Expect.IsTrue(pathing.GridOwners.IsOwner(VehicleDefA));
    Expect.IsFalse(pathing.GridOwners.IsOwner(VehicleDefB));
  }

  [Test]
  [TestDescription("Forfeiting ownership succeeds when a piggy has an enabled path grid and can take over.")]
  private void TryForfeitOwnershipToPiggy()
  {
    Assert.IsTrue(pathing.GridOwners.IsOwner(VehicleDefA));
    Assert.IsFalse(pathing.GridOwners.IsOwner(VehicleDefB));
    Assert.IsTrue(pathing.GridOwners.TryForfeitOwnership(VehicleDefA));
    Expect.IsFalse(pathing.GridOwners.IsOwner(VehicleDefA));
    Expect.IsTrue(pathing.GridOwners.IsOwner(VehicleDefB));
  }

  [Test]
  [TestDescription("Forfeiting ownership fails when the only piggy's path grid is disabled.")]
  private void TryForfeitOwnershipNoPiggy()
  {
    Assert.IsTrue(pathing.GridOwners.IsOwner(VehicleDefA));
    Assert.IsFalse(pathing.GridOwners.IsOwner(VehicleDefB));
    pathing.Release(VehicleDefB);
    Assert.IsFalse(pathing.GetPathGrid(VehicleDefB).Enabled);
    // Vehicle A will still retain ownership, but forfeiting ownership is usually followed up with
    // disabling the path grid / region grid, so it will transfer ownership whenever a piggy
    // enables its path grid.
    Assert.IsFalse(pathing.GridOwners.TryForfeitOwnership(VehicleDefA));
    Expect.IsTrue(pathing.GridOwners.IsOwner(VehicleDefA));
    Expect.IsFalse(pathing.GridOwners.IsOwner(VehicleDefB));
  }

  private sealed class TestMapGridOwners(IPathingManager pathing, List<VehicleDef> vehicleDefs)
    : MapGridOwners(pathing, vehicleDefs)
  {
    public object TransferLock => gridOwnerLock;
  }

  private class MockPathingManager : IPathingManager
  {
    private readonly Map map;

    private readonly MockCalculator calculator = new();

    public MockPathingManager(Map map, List<VehicleDef> vehicleDefs)
    {
      this.map = map;

      PathGrids = new DefList<VehiclePathGrid, VehicleDef>(CreatePathGrid, DestroyPathGrid);
      RegionData = new RegionData(this, vehicleDefs[0], pathFinder: null);
      foreach (VehicleDef vehicleDef in vehicleDefs)
      {
        PathGrids[vehicleDef] = CreatePathGrid(vehicleDef);
      }

      GridOwners = new MapGridOwners(this, vehicleDefs);

      RegionData.PostInit();
      foreach (VehicleDef vehicleDef in vehicleDefs)
      {
        PathGrids[vehicleDef.DefIndex].RecalculateAllPerceivedPathCosts();
      }

      RegionData.regionAndRoomUpdater.Init();
      RegionData.regionAndRoomUpdater.RebuildAllVehicleRegions();
    }

    private RegionData RegionData { get; }

    private DefList<VehiclePathGrid, VehicleDef> PathGrids { get; }

    Map IPathingManager.Map => map;

    public MapGridOwners GridOwners { get; }

    private static void DestroyPathGrid(VehiclePathGrid pathGrid)
    {
      pathGrid.Dispose();
    }

    private VehiclePathGrid CreatePathGrid(VehicleDef vehicleDef)
    {
      return new VehiclePathGrid(this, vehicleDef, calculator);
    }

    public void Release(VehicleDef vehicleDef)
    {
      GetPathGrid(vehicleDef).Release();
      if (GridOwners.IsOwner(vehicleDef) && !GridOwners.TryForfeitOwnership(vehicleDef))
      {
        RegionData.regionAndRoomUpdater.Release();
      }
    }

    public VehiclePathGrid GetPathGrid(VehicleDef def)
    {
      return PathGrids[def.DefIndex];
    }

    VehicleRegionGridManager IPathingManager.GetRegionGridManager(VehicleDef def)
    {
      return RegionData.regionGridManager;
    }

    bool IPathingManager.IsPathDataSuspended(VehicleDef def)
    {
      return false;
    }
  }

  private class MockCalculator : IPathGridCalculator
  {
    public ushort PathCostAt(Map map, IntVec3 cell, VehicleDef vehicleDef)
    {
      return 1;
    }
  }
}
