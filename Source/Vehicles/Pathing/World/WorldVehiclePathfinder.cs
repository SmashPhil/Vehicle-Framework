using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using SmashTools;
using SmashTools.PathFinder.World;
using Unity.Collections;
using UnityEngine;
using Verse;

namespace Vehicles.World;

/// <summary>
/// Vehicle pathfinder for world map
/// </summary>
public class WorldVehiclePathfinder : WorldComponent, IDisposable
{
  private const int SearchLimit = 500000;

  private static readonly SimpleCurve HeuristicWeights =
  [
    new CurvePoint(30f, 1f),
    new CurvePoint(40f, 1.3f),
    new CurvePoint(130f, 2f),
  ];

  private static readonly SimpleCurve HeuristicWeightByVehicleCount =
  [
    new CurvePoint(1, 0.05f),
    new CurvePoint(5, 0.25f),
    new CurvePoint(10, 1)
  ];

  private readonly WorldPathFinder pathFinder;

  private readonly FastPriorityQueue<CostNode> openList;

  private readonly PathFinderNodeFast[] calcGrid;

  private ushort statusOpenValue = 1;
  private ushort statusClosedValue = 2;

  private bool disposed;

  static WorldVehiclePathfinder()
  {
    GameEvent.OnGameDisposing += delegate
    {
      if (Instance is { disposed: false })
      {
        Instance.Dispose();
      }
    };
  }

  public WorldVehiclePathfinder(RimWorld.Planet.World world) : base(world)
  {
    this.world = world;
    calcGrid = new PathFinderNodeFast[Find.WorldGrid.TilesCount];
    openList = new FastPriorityQueue<CostNode>(new CostNodeComparer());

    pathFinder = new WorldPathFinder(Find.WorldGrid.Surface);
    Instance = this;
  }

  /// <summary>
  /// Singleton getter
  /// </summary>
  public static WorldVehiclePathfinder Instance { get; private set; }

  /// <summary>
  /// Find path from <paramref name="startTile"/> to <paramref name="destTile"/> for <paramref name="caravan"/>
  /// </summary>
  public WorldPath FindPath(PlanetTile startTile, PlanetTile destTile, VehicleCaravan caravan)
  {
    return FindPath(startTile, destTile, caravan.VehiclesListForReading);
  }

  /// <summary>
  /// Find path from <paramref name="startTile"/> to <paramref name="destTile"/> for <paramref name="vehicles"/>
  /// </summary>
  public WorldPath FindPath(PlanetTile startTile, PlanetTile destTile, List<VehiclePawn> vehicles)
  {
    return FindPath(startTile, destTile, vehicles.UniqueVehicleDefsInList());
  }

  /// <summary>
  /// Find path from <paramref name="startTile"/> to <paramref name="destTile"/> for <paramref name="vehicleDefs"/>
  /// </summary>
  public WorldPath FindPath(PlanetTile startTile, PlanetTile destTile, List<VehicleDef> vehicleDefs)
  {
    if (disposed)
      return null;
    if (vehicleDefs.Count == 0)
      throw new ArgumentException("Trying to find path with no vehicles.");

    var reachability = WorldVehiclePathGrid.Instance.reachability;
    foreach (VehicleDef vehicleDef in vehicleDefs)
    {
      if (!reachability.CanReach(vehicleDef, startTile, destTile))
        return WorldPath.NotFound;
    }

    NativeArray<float>.ReadOnly[] vehicleGrids = vehicleDefs.Select(def => WorldVehiclePathGrid.Instance[def].ReadableGrid)
      .ToArray();
    return pathFinder.FindPathNow(new WorldPathRequest(startTile, destTile)
    {
      roadCostProvider = new RoadCostProvider(vehicleDefs),
      pathGrids = vehicleGrids,
      heuristicStrength = HeuristicWeightByVehicleCount.Evaluate(vehicleDefs.Count),
      neighbors = Find.WorldGrid.UnsafeTileIDToNeighbors_values,
      offsets = Find.WorldGrid.UnsafeTileIDToNeighbors_offsets
    });
  }

  /// <summary>
  /// Find path from <paramref name="startTile"/> to <paramref name="destTile"/> for <paramref name="vehicleDefs"/>
  /// </summary>
  public WorldPathReceipt RequestPath(PlanetTile startTile, PlanetTile destTile, List<VehicleDef> vehicleDefs)
  {
    if (disposed)
      return null;

    NativeArray<float>.ReadOnly[] vehicleGrids = vehicleDefs.Select(def => WorldVehiclePathGrid.Instance[def].ReadableGrid)
      .ToArray();
    return pathFinder.FindPath(new WorldPathRequest(startTile, destTile)
    {
      roadCostProvider = new RoadCostProvider(vehicleDefs),
      pathGrids = vehicleGrids,
      heuristicStrength = HeuristicWeightByVehicleCount.Evaluate(vehicleDefs.Count),
      neighbors = Find.WorldGrid.UnsafeTileIDToNeighbors_values,
      offsets = Find.WorldGrid.UnsafeTileIDToNeighbors_offsets
    });
  }

  /// <summary>
  /// Find path from <paramref name="startTile"/> to <paramref name="destTile"/> for <paramref name="caravan"/>
  /// </summary>
  // TODO 1.8 - Remove
  [Obsolete("Use overload with no terminator, the legacy pathfinder is unoptimized and will be removed on 1.8.", error: true)]
  public WorldPath FindPath(PlanetTile startTile, PlanetTile destTile, VehicleCaravan caravan,
    Func<float, bool> terminator)
  {
    return FindPath(startTile, destTile, caravan.VehiclesListForReading, caravan.TicksPerMove,
      terminator);
  }

  /// <summary>
  /// Find path from <paramref name="startTile"/> to <paramref name="destTile"/> for <paramref name="vehicles"/>
  /// </summary>
  // TODO 1.8 - Remove
  [Obsolete("Use overload with no terminator, the legacy pathfinder is unoptimized and will be removed on 1.8.", error: true)]
  public WorldPath FindPath(PlanetTile startTile, PlanetTile destTile, List<VehiclePawn> vehicles,
    int ticksPerMove, Func<float, bool> terminator)
  {
    return FindPath(startTile, destTile, vehicles.UniqueVehicleDefsInList(), ticksPerMove, terminator: null);
  }

  // TODO 1.8 - Remove
  [Obsolete("Use overload with no terminator, the legacy pathfinder is unoptimized and will be removed on 1.8.")]
  public WorldPath FindPath(PlanetTile startTile, PlanetTile destTile, List<VehicleDef> vehicleDefs,
    int ticksPerMove, Func<float, bool> terminator)
  {
    if (vehicleDefs.NullOrEmpty())
    {
      Log.Error("Attempting to find path with no vehicles.");
      return WorldPath.NotFound;
    }
    string vehiclesPathing = string.Join(",", vehicleDefs.Select(v => v.defName));
    if (startTile < 0)
    {
      Log.Error(
        $"Tried to FindPath with invalid startTile={startTile} vehicles={vehiclesPathing}");
      return WorldPath.NotFound;
    }
    if (destTile < 0)
    {
      Log.Error(
        $"Tried to FindPath with invalid destTile={destTile} vehicles={vehiclesPathing}");
      return WorldPath.NotFound;
    }
    if (!vehicleDefs.All(vehicleDef =>
      WorldVehiclePathGrid.Instance.reachability.CanReach(vehicleDef, startTile, destTile)))
    {
      return WorldPath.NotFound;
    }

    WorldGrid grid = world.grid;
    bool coastalTravel =
      vehicleDefs.All(v => v.properties.customBiomeCosts.ContainsKey(BiomeDefOf.Ocean));
    NativeArray<int> tileIDToNeighborsOffsets = grid.UnsafeTileIDToNeighbors_offsets;
    NativeArray<PlanetTile> tileIDToNeighborsValues = grid.UnsafeTileIDToNeighbors_values;
    Vector3 normalized = grid.GetTileCenter(destTile).normalized;
    float bestRoadDiscount = DefDatabase<RoadDef>.AllDefsListForReading.Min(road =>
      RoadCostHelper.GetRoadMovementDifficultyMultiplier(vehicleDefs, road));
    int tilesSearched = 0;
    int heuristicStrength = CalculateHeuristicStrength(startTile, destTile);
    statusOpenValue += 2;
    statusClosedValue += 2;
    if (statusClosedValue >= 65435)
    {
      ResetStatuses();
    }
    calcGrid[startTile].knownCost = 0;
    calcGrid[startTile].heuristicCost = 0;
    calcGrid[startTile].costNodeCost = 0;
    calcGrid[startTile].parentTile = startTile;
    calcGrid[startTile].status = statusOpenValue;
    openList.Clear();
    openList.Push(new CostNode(startTile, 0));
    while (openList.Count > 0)
    {
      CostNode costNode = openList.Pop();
      if (costNode.cost == calcGrid[costNode.tile].costNodeCost)
      {
        int tile = costNode.tile;
        if (calcGrid[tile].status != statusClosedValue)
        {
          if (tile == destTile)
          {
            return FinalizedPath(tile);
          }
          if (tilesSearched > SearchLimit)
          {
            Log.Warning(
              $"{vehiclesPathing} pathing from {startTile} to {destTile}. Hit search limit of {SearchLimit} tiles.");
            return WorldPath.NotFound;
          }
          int neighborOffsetCount = (tile + 1 < tileIDToNeighborsOffsets.Length) ?
            tileIDToNeighborsOffsets[tile + 1] :
            tileIDToNeighborsValues.Length;
          for (int i = tileIDToNeighborsOffsets[tile]; i < neighborOffsetCount; i++)
          {
            int neighbor = tileIDToNeighborsValues[i];
            if (calcGrid[neighbor].status != statusClosedValue)
            {
              bool allPassable = vehicleDefs.All(vehicleDef =>
                WorldVehiclePathGrid.Instance.Passable(neighbor, vehicleDef));
              if (allPassable)
              {
                float highestTerrainCost = TileTypeCost(neighbor, vehicleDefs);
                if (coastalTravel)
                {
                  if (tile != startTile && neighbor != destTile)
                  {
                    highestTerrainCost = vehicleDefs.Max(vehicleDef =>
                      WorldVehiclePathGrid.ConsistentDirectionCost(tile, neighbor, vehicleDef));
                  }
                }
                RoadCostHelper.RoadMultiplier roadMultiplier =
                  RoadCostHelper.GetRoadMovementMultiplier(vehicleDefs, tile, neighbor);
                int totalPathCost = (int)(ticksPerMove * highestTerrainCost * roadMultiplier.multiplier) +
                  calcGrid[tile].knownCost;
                ushort status = calcGrid[neighbor].status;
                bool diffStatusValues =
                  status != statusClosedValue && status != statusOpenValue;
                if (diffStatusValues || calcGrid[neighbor].knownCost > totalPathCost)
                {
                  Vector3 tileCenter = grid.GetTileCenter(neighbor);
                  if (diffStatusValues)
                  {
                    float tileDistance = grid.ApproxDistanceInTiles(
                      GenMath.SphericalDistance(tileCenter.normalized, normalized));
                    calcGrid[neighbor].heuristicCost = Mathf.RoundToInt(ticksPerMove *
                      tileDistance * heuristicStrength * bestRoadDiscount);
                  }
                  int costNodeCost = totalPathCost + calcGrid[neighbor].heuristicCost;
                  calcGrid[neighbor].parentTile = tile;
                  calcGrid[neighbor].knownCost = totalPathCost;
                  calcGrid[neighbor].status = statusOpenValue;
                  calcGrid[neighbor].costNodeCost = costNodeCost;
                  if (DebugHelper.World.VehicleDef != null)
                  {
                    if (DebugHelper.World.DebugType == WorldPathingDebugType.PathCosts)
                    {
                      Find.World.debugDrawer.FlashTile(neighbor,
                        colorPct: calcGrid[neighbor].knownCost / 150f,
                        text: $"t:{ticksPerMove} h:{calcGrid[neighbor].heuristicCost}");
                    }
                    else if (DebugHelper.World.DebugType == WorldPathingDebugType.Reachability)
                    {
                      Find.World.debugDrawer.FlashTile(neighbor, colorPct: 0.55f);
                    }
                  }
                  openList.Push(new CostNode(neighbor, costNodeCost));
                }
              }
            }
          }
          tilesSearched++;
          calcGrid[tile].status = statusClosedValue;
          if (terminator != null && terminator(calcGrid[tile].costNodeCost))
          {
            return WorldPath.NotFound;
          }
        }
      }
    }
    Log.Warning(
      $"{vehiclesPathing} pathing from {startTile} to {destTile} ran out of tiles to process.");
    return WorldPath.NotFound;
  }

  // TODO 1.8 - Remove
  /// <summary>
  /// Retrieve cached cost for tile give biome and feature types
  /// </summary>
  private float TileTypeCost(int tile, List<VehicleDef> vehicleDefs)
  {
    float cost = vehicleDefs.Max(vehicleDef =>
      WorldVehiclePathGrid.Instance.pathGrids[vehicleDef.DefIndex][tile]);
    return cost;
  }

  // TODO 1.8 - Remove
  /// <summary>
  /// Finalize path from <paramref name="lastTile"/>
  /// </summary>
  /// <param name="lastTile"></param>
  private WorldPath FinalizedPath(int lastTile)
  {
    WorldPath emptyWorldPath = Find.WorldPathPool.GetEmptyWorldPath();
    int num = lastTile;
    while(true)
    {
      int parentTile = calcGrid[num].parentTile;
      int num2 = num;
      emptyWorldPath.AddNodeAtStart(num2);
      if (num2 == parentTile)
      {
        break;
      }
      num = parentTile;
    }
    emptyWorldPath.SetupFound(calcGrid[lastTile].knownCost, Find.WorldGrid.Surface);
    return emptyWorldPath;
  }

  /// <summary>
  /// Reset all statuses
  /// </summary>
  private void ResetStatuses()
  {
    int num = calcGrid.Length;
    for (int i = 0; i < num; i++)
    {
      calcGrid[i].status = 0;
    }
    statusOpenValue = 1;
    statusClosedValue = 2;
  }

  /// <summary>
  /// Calculate heuristic strength from <paramref name="startTile"/> to <paramref name="destTile"/>
  /// </summary>
  /// <param name="startTile"></param>
  /// <param name="destTile"></param>
  private static int CalculateHeuristicStrength(int startTile, int destTile)
  {
    float x = Find.WorldGrid.ApproxDistanceInTiles(startTile, destTile);
    return Mathf.RoundToInt(HeuristicWeights.Evaluate(x));
  }

  public void Dispose()
  {
    if (disposed)
      return;

    disposed = true;
    pathFinder.Dispose();
    Instance = null;
  }

  /// <summary>
  /// Cost node for world tiles
  /// </summary>
  private readonly struct CostNode
  {
    public CostNode(int tile, int cost)
    {
      this.tile = tile;
      this.cost = cost;
    }

    public readonly int tile;
    public readonly int cost;
  }

  /// <summary>
  /// Node values for each Tile
  /// </summary>
  private struct PathFinderNodeFast
  {
    public int knownCost;
    public int heuristicCost;
    public int parentTile;
    public int costNodeCost;
    public ushort status;
  }

  /// <summary>
  /// Cost comparer between tiles
  /// </summary>
  private class CostNodeComparer : IComparer<CostNode>
  {
    public int Compare(CostNode a, CostNode b)
    {
      int cost = a.cost;
      int cost2 = b.cost;
      if (cost > cost2)
      {
        return 1;
      }
      if (cost < cost2)
      {
        return -1;
      }
      return 0;
    }
  }

  private class TileFeatureLookup
  {
    private readonly List<BiomeDef> biomeDefs = [];
    private readonly List<RiverDef> riverDefs = [];
    private readonly List<RoadDef> roadDefs = [];
    private readonly List<Hilliness> hills = [];

    public TileFeatureLookup(WorldGrid worldGrid)
    {
      WorldGrid = worldGrid;
    }

    private WorldGrid WorldGrid { get; }

    public void RegisterAllFeatureTypes()
    {
      biomeDefs.AddRange(DefDatabase<BiomeDef>.AllDefsListForReading);
      roadDefs.AddRange(DefDatabase<RoadDef>.AllDefsListForReading);
      riverDefs.AddRange(DefDatabase<RiverDef>.AllDefsListForReading);
      hills.AddRange(Enum.GetValues(typeof(Hilliness)).Cast<Hilliness>());
    }

    public int TileCacheSize => biomeDefs.Count * riverDefs.Count * roadDefs.Count * hills.Count;

    private int IndexFor(BiomeDef biomeDef)
    {
      return biomeDefs.IndexOf(biomeDef) + 1;
    }

    private int IndexFor(RiverDef riverDef)
    {
      return riverDefs.IndexOf(riverDef) + 1;
    }

    // TODO - Needs implementation for TileTo -> TileFrom calculation
    private int IndexFor(RoadDef roadDef)
    {
      return roadDefs.IndexOf(roadDef) + 1;
    }

    private int IndexFor(Hilliness hilliness)
    {
      return hills.IndexOf(hilliness) + 1;
    }

    public int IndexFor(PlanetTile tileId)
    {
      Tile tile = WorldGrid[tileId];
      if (tile is not SurfaceTile surfaceTile)
      {
        Log.Error("Invalid tile for indexing.");
        return -1;
      }
      BiomeDef biomeDef = surfaceTile.PrimaryBiome;
      RiverDef riverDef = surfaceTile.Rivers?.MaxBy(river => river.river.widthOnWorld).river;
      RoadDef roadDef = surfaceTile.Roads?.MinBy(road => road.road.movementCostMultiplier).road;
      Hilliness hilliness = surfaceTile.hilliness;
      return (IndexFor(biomeDef) * biomeDefs.Count) + (IndexFor(riverDef) * riverDefs.Count) +
        (IndexFor(roadDef) * roadDefs.Count) + (IndexFor(hilliness) * hills.Count);
    }
  }

  private class RoadCostProvider(List<VehicleDef> vehicleDefs) : IRoadCostProvider
  {
    public float GetRoadMultiplier(PlanetTile from, PlanetTile to)
    {
      return RoadCostHelper.GetRoadMovementMultiplier(vehicleDefs, from, to).multiplier;
    }
  }
}
