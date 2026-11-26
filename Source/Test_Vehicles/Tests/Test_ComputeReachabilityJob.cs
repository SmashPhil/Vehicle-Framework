using CoreLib.Collections;
using DevTools.Testing;
using RimWorld.Planet;
using Unity.Collections;
using Unity.Jobs;
using Vehicles.World;

namespace Vehicles.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Pathing)]
[TestDescription("Region IDs assigned to passable and blocked world tiles.")]
internal sealed class Test_ComputeReachabilityJob
{
  [Test]
  private void ImpassableTileSplitsTwoRegions()
  {
    // 0 -- 1 -- blocked (2) -- 3 -- 4
    using NativeArray<float> pathCosts = new([1f, 999f, 1000f, 1f, 1f], Allocator.TempJob);
    using NativeArray<int> offsets = new([0, 1, 3, 5, 7], Allocator.TempJob);
    using NativeArray<PlanetTile> neighbors = new([1, 0, 2, 1, 3, 2, 4, 3], Allocator.TempJob);
    using NativeQueue<int> queue = new(Allocator.TempJob);
    using NativeBitArraySlim visited = new(pathCosts.Length, Allocator.TempJob);
    int[] regionIds = new int[pathCosts.Length];

    new ComputeReachabilityJob(pathCosts)
    {
      offsets = offsets,
      neighbors = neighbors,
      regionIds = regionIds,
      queue = queue,
      visited = visited
    }.Run(pathCosts.Length);

    int[] expected = [1, 1, -1, 2, 2];
    for (int tile = 0; tile < expected.Length; tile++)
    {
      Expect.AreEqual(expected[tile], regionIds[tile], $"Tile {tile}");
    }
  }
}