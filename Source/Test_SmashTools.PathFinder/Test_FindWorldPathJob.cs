using CoreLib.Collections;
using DevTools.Testing;
using RimWorld.Planet;
using SmashTools.PathFinder.World;
using Unity.Collections;
using UnityEngine.Assertions;

namespace SmashTools.PathFinder.Tests;

[TestFixture(TestType.Playing)]
[TestDescription("Searches a planet layer using tile movement costs and road multipliers.")]
internal sealed class Test_FindWorldPathJob
{
  [Test]
  [TestDescription("Reconstructs a path starting from the last tile in the neighbor table.")]
  private void LastTileNeighbors()
  {
    using WorldPathTestGraph graph = new([], [0], [1]);
    using NativeArray<float> costs = new([1, 1, 1], Allocator.TempJob);
    WorldPathRequest request = graph.CreateRequest(2, 0, costs.AsReadOnly());
    using WorldPathData data = new(costs.Length, Allocator.TempJob);

    Execute(request, data);

    Assert.AreEqual(expected: 3, data.path.Count);
    Expect.AreEqual(expected: 0, data.path[0]);
    Expect.AreEqual(expected: 1, data.path[1]);
    Expect.AreEqual(expected: 2, data.path[2]);
  }

  [Test]
  [TestDescription("Returns a single node when the start and destination are the same tile.")]
  private void SameTile()
  {
    using WorldPathTestGraph graph = new([1], [0]);
    using NativeArray<float> costs = new([1, 1], Allocator.TempJob);
    WorldPathRequest request = graph.CreateRequest(1, 1, costs.AsReadOnly());
    using WorldPathData data = new(costs.Length, Allocator.TempJob);

    Execute(request, data);

    Assert.AreEqual(expected: 1, data.path.Count);
    Expect.AreEqual(expected: 1, data.path[0]);
  }

  [Test]
  [TestDescription("Charges the highest destination cost across all movement grids.")]
  private void UsesHighestMovementCost()
  {
    using WorldPathTestGraph graph = new([1], []);
    using NativeArray<float> firstGrid = new([1, 2], Allocator.TempJob);
    using NativeArray<float> secondGrid = new([1, 7], Allocator.TempJob);
    using NativeArray<float> thirdGrid = new([1, 3], Allocator.TempJob);
    WorldPathRequest request = graph.CreateRequest(0, 1,
      firstGrid.AsReadOnly(), secondGrid.AsReadOnly(), thirdGrid.AsReadOnly());
    using WorldPathData data = new(firstGrid.Length, Allocator.TempJob);

    Execute(request, data);

    Expect.AreApproximatelyEqual(expected: 7f, data.gCosts[1]);
  }

  [Test]
  [TestDescription("Cannot reach the destination through a tile at the impassable cost threshold.")]
  private void ImpassableAtThreshold()
  {
    using WorldPathTestGraph graph = new([1], [2], []);
    using NativeArray<float> costs = new([1, WorldPathFinder.ImpassableCost, 1], Allocator.TempJob);
    WorldPathRequest request = graph.CreateRequest(0, 2, costs.AsReadOnly());
    using WorldPathData data = new(costs.Length, Allocator.TempJob);

    Execute(request, data);

    Expect.AreEqual(expected: 0, data.path.Count);
  }

  [Test]
  [TestDescription("Revises the route to an open tile when a road makes a later route cheaper.")]
  private void CheaperRoadRoute()
  {
    using WorldPathTestGraph graph = new([1, 2], [3], [3], []);
    using NativeArray<float> costs = new([1, 1, 2, 4], Allocator.TempJob);
    WorldPathRequest request = graph.CreateRequest(0, 3, costs.AsReadOnly());
    request.roadCostProvider = new RoadToDestination();
    using WorldPathData data = new(costs.Length, Allocator.TempJob);

    Execute(request, data);

    Assert.AreEqual(expected: 3, data.path.Count);
    Expect.AreEqual(expected: 2, data.path[1]);
  }

  [Test]
  [TestDescription("Stops expanding tiles when the iteration limit is reached.")]
  private void ExpansionLimit()
  {
    using WorldPathTestGraph graph = new([1], [2], []);
    using NativeArray<float> costs = new([1, 1, 1], Allocator.TempJob);
    WorldPathRequest request = graph.CreateRequest(0, 2, costs.AsReadOnly());
    request.maxIterations = 1;
    using WorldPathData data = new(costs.Length, Allocator.TempJob);

    Execute(request, data);

    Expect.AreEqual(WorldPathData.Status.Stale, data.NodeStatus(2));
  }

  private static void Execute(in WorldPathRequest request, in WorldPathData data)
  {
    using var grids = NativeArrayList<float>.PackArrayList(request.pathGrids, Allocator.TempJob);
    new FindWorldPathJob(in request, in data, in grids).Execute();
  }

  private sealed class RoadToDestination : IRoadCostProvider
  {
    public float GetRoadMultiplier(PlanetTile from, PlanetTile to)
    {
      return from.tileId == 2 && to.tileId == 3 ? 0.25f : 1f;
    }
  }
}
