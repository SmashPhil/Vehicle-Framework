using DevTools.Testing;
using RimWorld.Planet;
using SmashTools.PathFinder.World;
using Unity.Collections;
using UnityEngine.Assertions;

namespace SmashTools.PathFinder.Tests;

[TestFixture(TestType.Playing)]
[TestDescription("Runs world path requests immediately or through scheduled receipts.")]
internal sealed class Test_WorldPathFinder
{
  [Test]
  [TestDescription("Returns the requested path from a synchronous search.")]
  private void FindPathNow()
  {
    using WorldPathTestGraph graph = new([1], [2], []);
    using NativeArray<float> costs = new([1, 2, 3], Allocator.TempJob);
    using WorldPathFinder finder = new(graph.Layer);
    WorldPathRequest request = graph.CreateRequest(0, 2, costs.AsReadOnly());

    using WorldPath path = finder.FindPathNow(request);
    Assert.AreEqual(expected: 3, path.NodesReversed.Count);
    Expect.AreEqual(request.to, path.NodesReversed[0]);
    Expect.AreEqual(new PlanetTile(1, graph.Layer), path.NodesReversed[1]);
    Expect.AreEqual(request.from, path.NodesReversed[2]);
  }

  [Test]
  [TestDescription("Claiming a scheduled path waits for the job and returns its total cost.")]
  private void ClaimScheduledPath()
  {
    using WorldPathTestGraph graph = new([1], [2], []);
    using NativeArray<float> costs = new([1, 2, 3], Allocator.TempJob);
    using WorldPathFinder finder = new(graph.Layer);
    WorldPathRequest request = graph.CreateRequest(0, 2, costs.AsReadOnly());
    using WorldPathReceipt receipt = finder.FindPath(request);

    using WorldPath path = receipt.GetPath();
    Expect.AreApproximatelyEqual(expected: 5f, path.TotalCost);
  }

  [Test]
  [TestDescription("Completing all requests releases every outstanding receipt's path data.")]
  private void CompleteAllReleasesReceipts()
  {
    using WorldPathTestGraph graph = new([1], [0]);
    using NativeArray<float> costs = new([1, 1], Allocator.TempJob);
    using WorldPathFinder finder = new(graph.Layer);
    using WorldPathReceipt first = finder.FindPath(graph.CreateRequest(0, 1, costs.AsReadOnly()));
    using WorldPathReceipt second = finder.FindPath(graph.CreateRequest(1, 0, costs.AsReadOnly()));

    finder.CompleteAll();

    Expect.IsFalse(first.PathData.path.IsCreated);
    Expect.IsFalse(second.PathData.path.IsCreated);
  }
}
