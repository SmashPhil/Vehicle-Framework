using CoreLib.Collections;
using DevTools.Testing;
using RimWorld;
using RimWorld.Planet;
using Unity.Collections;
using Unity.Jobs;
using Vehicles.World;

namespace Vehicles.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Pathing)]
[TestDescription("World tiles are coastal when they have an ocean neighbor.")]
internal sealed class Test_ComputeCoastalStates
{
  [Test]
  private void OnlyTilesWithOceanNeighborsAreCoastal()
  {
    // Ocean (0) -- land (1) -- land (2)
    TileData[] tiles =
    [
      new() { primaryBiome = BiomeDefOf.Ocean },
      new() { primaryBiome = BiomeDefOf.TemperateForest },
      new() { primaryBiome = BiomeDefOf.TemperateForest }
    ];
    using NativeArray<int> offsets = new([0, 1, 3], Allocator.TempJob);
    using NativeArray<PlanetTile> neighbors = new([1, 2, 0, 1], Allocator.TempJob);
    using NativeBitArraySlim isCoastal = new(tiles.Length, Allocator.TempJob);
    isCoastal.Set(2, true);

    new ComputeCoastalStatesJob
    {
      offsets = offsets,
      neighbors = neighbors,
      tileData = tiles,
      tileCount = tiles.Length,
      isCoastal = isCoastal
    }.Run(1);

    Expect.IsFalse(isCoastal.IsSet(0));
    Expect.IsTrue(isCoastal.IsSet(1));
    Expect.IsFalse(isCoastal.IsSet(2));
  }

  [Test]
  private void CoastalTileInPartialFinalWord()
  {
    // Only the final two tiles are neighbors.
    TileData[] tiles = new TileData[65];
    tiles[63].primaryBiome = BiomeDefOf.Ocean;
    tiles[64].primaryBiome = BiomeDefOf.TemperateForest;
    int[] neighborOffsets = new int[65];
    neighborOffsets[64] = 1;
    using NativeArray<int> offsets = new(neighborOffsets, Allocator.TempJob);
    using NativeArray<PlanetTile> neighbors = new([64, 63], Allocator.TempJob);
    using NativeBitArraySlim isCoastal = new(tiles.Length, Allocator.TempJob);

    new ComputeCoastalStatesJob
    {
      offsets = offsets,
      neighbors = neighbors,
      tileData = tiles,
      tileCount = tiles.Length,
      isCoastal = isCoastal
    }.Run(arrayLength: 2);

    Expect.IsFalse(isCoastal.IsSet(63));
    Expect.IsTrue(isCoastal.IsSet(64));
  }
}