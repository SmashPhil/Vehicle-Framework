using DevTools.Testing;
using RimWorld;
using RimWorld.Planet;
using Unity.Jobs;
using UnityEngine.Assertions;
using Vehicles.World;

namespace Vehicles.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(
  TestCategoryNames.Pathing,
  TestCategoryNames.Caravaning,
  TestCategoryNames.WorldGeneration)]
[TestDescription("Tile data captured for world vehicle pathing.")]
internal sealed class Test_SnapshotWorldGrid
{
  [Test]
  private void CopiesTileAndTerrain()
  {
    SurfaceTile tile = new(0)
    {
      PrimaryBiome = BiomeDefOf.TemperateForest,
      hilliness = Hilliness.SmallHills
    };

    TileData result = SnapshotTile(tile, new TileData { tile = PlanetTile.Invalid });

    Expect.AreEqual(new PlanetTile(0), result.tile);
    Expect.ReferencesAreEqual(BiomeDefOf.TemperateForest, result.primaryBiome);
    Expect.AreEqual(Hilliness.SmallHills, result.hilliness);
  }

  [Test]
  private void KeepsWidestRiver()
  {
    RiverDef narrow = new() { widthOnMap = 2f };
    RiverDef wide = new() { widthOnMap = 4f };
    SurfaceTile tile = new(0)
    {
      PrimaryBiome = BiomeDefOf.TemperateForest,
      potentialRivers =
      [
        new SurfaceTile.RiverLink { neighbor = 1, river = narrow },
        new SurfaceTile.RiverLink { neighbor = 2, river = wide }
      ]
    };

    TileData result = SnapshotTile(tile, new TileData());

    SurfaceTile.RiverLink expected = new() { neighbor = 2, river = wide };
    Expect.AreEqual(expected, result.river);
  }

  [Test]
  private void ReplacesRoadLinksInReusedSnapshot()
  {
    SurfaceTile.RoadLink road = new() { neighbor = 1, road = RoadDefOf.AncientAsphaltRoad };
    SurfaceTile tile = new(0)
    {
      PrimaryBiome = BiomeDefOf.TemperateForest,
      potentialRoads = [road]
    };
    TileData previous = new()
    {
      roads = [new SurfaceTile.RoadLink { neighbor = 2, road = RoadDefOf.AncientAsphaltHighway }]
    };

    TileData result = SnapshotTile(tile, previous);

    Assert.AreEqual(1, result.roads.Count);
    SurfaceTile.RoadLink actual = result.roads[0];
    Expect.AreEqual(road.neighbor, actual.neighbor);
    Expect.ReferencesAreEqual(road.road, actual.road);
  }

  private static TileData SnapshotTile(SurfaceTile tile, TileData previous)
  {
    using WorldGrid grid = new();
    SurfaceLayer layer = (SurfaceLayer)grid.RegisterPlanetLayer(
      new PlanetLayerDef { layerType = typeof(SurfaceLayer) }, subdivisions: 0);
    layer.Tiles.Add(tile);
    TileData[] tiles = [previous];

    new SnapshotWorldGridJob { layer = layer, tiles = tiles }.Run(tiles.Length);

    return tiles[0];
  }
}