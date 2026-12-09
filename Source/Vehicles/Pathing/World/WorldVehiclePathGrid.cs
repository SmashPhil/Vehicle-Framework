using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Threading;
using CoreLib;
using CoreLib.Collections;
using CoreLib.Collections.Concurrent;
using CoreLib.Performance;
using HarmonyLib;
using JetBrains.Annotations;
using LudeonTK;
using RimWorld;
using RimWorld.Planet;
using SmashTools;
using SmashTools.Collections;
using SmashTools.PathFinder.World;
using SmashTools.Performance;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.World;

/// <summary>
/// WorldGrid for vehicles
/// </summary>
[PublicAPI]
public sealed class WorldVehiclePathGrid : WorldComponent, IEventManager<WorldVehiclePathGrid.Event>, IDisposable
{
  public const float ImpassableMovementDifficulty = WorldPathFinder.ImpassableCost;

  internal static readonly Func<Hilliness, float> HillinessMovementDifficultyOffset;

  [Obsolete("Use EventManager instead.")]
  public event ReachabilityGridDirtyed OnReachabilityDirty;

  // TODO 1.8 - make private
  /// <summary>
  /// Store entire pathGrid for each <see cref="VehicleDef"/>
  /// </summary>
  [Obsolete("Use indexer instead, this array reference can grow stale if anyone creates a VehicleDef at runtime.")]
  public readonly PathGrid[] pathGrids;

  private readonly DefList<PathGrid, VehicleDef> pathGridList;

  public readonly WorldVehicleReachability reachability;

  private readonly TileData[] tiles;
  private NativeBitArraySlim isCoastal;
  private DoubleBuffer<NativeArray<float>> winter;
  private readonly Ref<bool> recalculating;

  private int allPathCostsRecalculatedDayOfYear = -1;
  private JobHandle handle;

  private bool disposing;
  private bool disposed;

  // TODO 1.8 - Remove
  public delegate void ReachabilityGridDirtyed(VehicleDef def, CancellationToken token);

  static WorldVehiclePathGrid()
  {
    // Removes singleton references, we shouldn't rely on reference being overwritten on
    // subsequent playthroughs.
    GameEvent.OnWorldUnloading += delegate
    {
      // Game.Dispose is not called for commitment mode saves so if this condition is true we need
      // to first dispose WorldVehiclePathfinder which could have scheduled jobs using path grids.
      if (Instance is { disposed: false })
      {
        WorldVehiclePathfinder.Instance?.Dispose();
        Instance.Dispose();
      }
      Instance = null;
    };
    GameEvent.OnGameDisposing += delegate
    {
      Instance.disposing = true;
      if (Instance.Recalculating)
      {
        Instance.CompletePathGridJob();
      }
    };

    MethodInfo hillinessMethod =
      AccessTools.Method(typeof(WorldPathGrid), "HillinessMovementDifficultyOffset");
    HillinessMovementDifficultyOffset =
      (Func<Hilliness, float>)Delegate.CreateDelegate(typeof(Func<Hilliness, float>),
        hillinessMethod);
  }

  public WorldVehiclePathGrid(RimWorld.Planet.World world) : base(world)
  {
    Instance = this;

    this.FillEventsEnum();
    this.world = world;
    recalculating = new Ref<bool>();
    int tileCount = Find.WorldGrid.TilesCount;
    tiles = new TileData[tileCount];
    tiles.PopulateNew();
    isCoastal = new NativeBitArraySlim(tileCount, Allocator.Persistent);
    winter = new DoubleBuffer<NativeArray<float>>(
      a: new NativeArray<float>(tileCount, Allocator.Persistent),
      b: new NativeArray<float>(tileCount, Allocator.Persistent));
    pathGridList = new DefList<PathGrid, VehicleDef>(CreatePathGrid, DestroyPathGrid);
    pathGridList.Populate(DefDatabase<VehicleDef>.AllDefs);
#pragma warning disable CS0618 // Type or member is obsolete
    pathGrids = (PathGrid[])AccessTools.Field(typeof(DefList<PathGrid, VehicleDef>), "array").GetValue(pathGridList);
#pragma warning restore CS0618 // Type or member is obsolete
    reachability = new WorldVehicleReachability(this);
  }

  /// <summary>
  /// Singleton getter
  /// </summary>
  public static WorldVehiclePathGrid Instance { get; private set; }

  public Ref<bool>.ReadOnly Recalculating => recalculating.View;

  public PathGrid this[VehicleDef vehicleDef] => pathGridList[vehicleDef];

  /// <summary>
  /// Day of year at 0 longitude for recalculating pathGrids
  /// </summary>
  private static int DayOfYearAt0Long => GenDate.DayOfYear(GenTicks.TicksAbs, 0f);

  public EventManager<Event> EventRegistry { get; set; }

  private static void DestroyPathGrid(PathGrid pathGrid)
  {
    pathGrid.Dispose();
  }

  private static PathGrid CreatePathGrid(VehicleDef vehicleDef)
  {
    return new PathGrid(vehicleDef, Find.WorldGrid.TilesCount);
  }

  /// <summary>
  /// Recalculate all perceived path costs at <see cref="DayOfYearAt0Long"/>
  /// </summary>
  public override void WorldComponentTick()
  {
    if (Prefs.DevMode)
    {
      FlashWorldGrid();
    }

    if (Recalculating)
    {
      if (!handle.IsCompleted)
        return;

      CompletePathGridJob();
    }
    else if (allPathCostsRecalculatedDayOfYear != DayOfYearAt0Long)
    {
      allPathCostsRecalculatedDayOfYear = DayOfYearAt0Long;
      RecalculateAllPathCosts();
#if DEV_TOOLS
      // Run synchronously if conducting unit tests, as inconsistent timing can invalidate test results.
      if (TestWatcher.RunningTests)
      {
        CompletePathGridJob();
      }
#endif
    }
  }

  private void CompletePathGridJob()
  {
    Assert.IsTrue(Recalculating);
    handle.Complete();
    recalculating.Value = false;

    winter.Swap();
    foreach (PathGrid pathGrid in pathGridList)
    {
      pathGrid.CostsRecalculated();
    }
    EventRegistry[Event.RecalculateFinished].ExecuteEvents();

    // TODO 1.8 - Remove
    foreach (VehicleDef vehicleDef in DefDatabase<VehicleDef>.AllDefsListForReading)
    {
      try
      {
        OnReachabilityDirty?.Invoke(vehicleDef, CancellationToken.None);
      }
      catch (Exception ex)
      {
        Log.Error($"Exception thrown emitting OnReachabilityDirty for {vehicleDef}.\n{ex}");
      }
    }
  }

  private void FlashWorldGrid()
  {
    // Twice per second at 60 tps
    if (DebugHelper.World.VehicleDef == null || !Find.WorldSelector.SelectedTile.Valid ||
      Find.TickManager.TicksGame % 30 != 0)
    {
      return;
    }

    switch (DebugHelper.World.DebugType)
    {
      case WorldPathingDebugType.PathCosts:
      {
        PlanetTile tile = Find.WorldSelector.SelectedTile;
        List<PlanetTile> neighbors = [];
        Find.WorldGrid.GetTileNeighbors(tile, neighbors);

        float cost = pathGridList[DebugHelper.World.VehicleDef][tile];
        Find.World.debugDrawer.FlashTile(tile, colorPct: cost * 10 / ImpassableMovementDifficulty,
          text: cost.ToString(CultureInfo.InvariantCulture), duration: 15);
        foreach (PlanetTile neighborTile in neighbors)
        {
          Find.World.debugDrawer.FlashTile(neighborTile,
            text: pathGridList[DebugHelper.World.VehicleDef][neighborTile]
             .ToString(CultureInfo.InvariantCulture), duration: 30);
        }
      }
      break;
      case WorldPathingDebugType.Reachability:
      {
        PlanetTile tile = Find.WorldSelector.SelectedTile;
        List<PlanetTile> neighbors = [];
        Ext_World.Bfs(tile, neighbors.Add, radius: 10);

        Find.World.debugDrawer.FlashTile(tile, colorPct: 0.8f, text: IdStringAt(tile), 15);
        foreach (PlanetTile neighbor in neighbors)
        {
          bool canReach =
            Instance.reachability.CanReach(vehicleDef: DebugHelper.World.VehicleDef,
              tile, neighbor);
          float colorPct = canReach ? 0.65f : 0f;
          Find.World.debugDrawer.FlashTile(neighbor, colorPct: colorPct,
            text: IdStringAt(neighbor),
            duration: 30);
        }

        static string IdStringAt(PlanetTile t) => Instance.reachability.GetRegionId(
          DebugHelper.World.VehicleDef,
          t).ToString();
      }
      break;
      case WorldPathingDebugType.WinterPct:
      {
        PlanetTile tile = Find.WorldSelector.SelectedTile;
        List<PlanetTile> neighbors = [];
        Ext_World.Bfs(tile, neighbors.Add, radius: 10);

        float winterPct = WinterPercentAt(tile);
        Find.World.debugDrawer.FlashTile(tile, colorPct: winterPct,
          text: winterPct.ToString("#.00"), duration: 15);
        foreach (PlanetTile neighbor in neighbors)
        {
          winterPct = WinterPercentAt(neighbor);
          Find.World.debugDrawer.FlashTile(neighbor, colorPct: winterPct,
            text: winterPct.ToString("#.00"), duration: 30);
        }
      }
      break;
      default:
        throw new NotImplementedException(nameof(WorldPathingDebugType));
    }
  }

  /// <summary>
  /// <paramref name="tile"/> is passable for <paramref name="vehicleDef"/>
  /// </summary>
  /// <param name="tile"></param>
  /// <param name="vehicleDef"></param>
  public bool Passable(PlanetTile tile, VehicleDef vehicleDef)
  {
    return Find.WorldGrid.InBounds(tile) &&
           pathGridList[vehicleDef][tile] < ImpassableMovementDifficulty;
  }

  /// <summary>
  /// <paramref name="tile"/> is passable for <paramref name="vehicleDef"/> (no bounds check)
  /// </summary>
  /// <param name="tile"></param>
  /// <param name="vehicleDef"></param>
  public bool PassableFast(PlanetTile tile, VehicleDef vehicleDef)
  {
    Assert.IsTrue(Find.WorldGrid.InBounds(tile));
    return pathGridList[vehicleDef][tile] < ImpassableMovementDifficulty;
  }

  /// <summary>
  /// pathCost for <paramref name="vehicleDef"/> at <paramref name="tile"/>
  /// </summary>
  /// <param name="tile"></param>
  /// <param name="vehicleDef"></param>
  public float PerceivedMovementDifficultyAt(PlanetTile tile, VehicleDef vehicleDef)
  {
    return pathGridList[vehicleDef][tile];
  }

  /// <summary>
  /// Winter factor applied to path cost at <paramref name="tile"/>
  /// </summary>
  /// <param name="tile"></param>
  /// <returns></returns>
  public float WinterPercentAt(PlanetTile tile)
  {
    return winter.Read[tile];
  }

  /// <summary>
  /// Recomputes and stores the perceived movement difficulty for a single world tile
  /// and reports which part of the pathing data needs updating.
  /// </summary>
  /// <param name="tile">
  /// The <see cref="PlanetTile"/> whose difficulty to recalculate.
  /// </param>
  /// <param name="vehicleDef">
  /// The <see cref="VehicleDef"/> for which the difficulty is calculated.
  /// </param>
  /// <returns>
  /// A <see cref="GridState"/> flag indicating:
  /// <list type="bullet">
  ///   <item>
  ///     <term>None</term>
  ///     <description>If <paramref name="tile"/> is out of bounds.</description>
  ///   </item>
  ///   <item>
  ///     <term>RegionsDirty</term>
  ///     <description>If the tile’s passability crossed the impassable threshold, potentially changing region connectivity.</description>
  ///   </item>
  ///   <item>
  ///     <term>PathGridDirty</term>
  ///     <description>If only the movement cost changed but passability remained the same.</description>
  ///   </item>
  /// </list>
  /// </returns>
  // TODO 1.8 - Remove
  [PublicAPI, Obsolete("Assigns to writable grid, which will be overwritten onthe next recalc.", error: true)]
  public GridState RecalculatePerceivedMovementDifficultyAt(PlanetTile tile, VehicleDef vehicleDef)
  {
    Assert.IsTrue(UnityThread.IsInMainThread);
    if (Recalculating)
    {
      Log.WarningOnce($"Writing to path grid while job is ongoing. Force completing",
        "WorldVehiclePathGridRecalc".GetHashCode());
      CompletePathGridJob();
    }
    if (!Find.WorldGrid.InBounds(tile))
      return GridState.None;
    PathGrid pathGrid = pathGridList[vehicleDef];
    float before = pathGrid[tile.tileId];
    float after = CalculatedMovementDifficultyAt(tile, vehicleDef);
    pathGrid[tile.tileId] = after;
    if (before >= ImpassableMovementDifficulty ^ after >= ImpassableMovementDifficulty)
      return GridState.RegionsDirty;
    return GridState.PathGridDirty;
  }

  internal void RecalculateAllPathCosts()
  {
    Assert.IsTrue(LongEventUtils.InMainOrEventThread);
    if (disposing || GridOwners.World.AllOwners.Length == 0)
      return;

    if (Recalculating)
    {
      Trace.Fail("Regenerating world path grid for all vehicles but it is already running.");
      CompletePathGridJob();
    }

    recalculating.Value = true;
    EventRegistry[Event.RecalculateStarting].ExecuteEvents();

    int tileCount = Find.WorldGrid.TilesCount;
    int wordCount = (tileCount + 63) >> 6;
    SurfaceLayer surface = Find.WorldGrid.Surface;

    // These two read from RimWorld world grid, and must be completed immediately to avoid racing.
    JobHandle snapshotHandle = new SnapshotWorldGridJob
    {
      layer = Find.WorldGrid.Surface,
      tiles = tiles
    }.ScheduleParallel(Find.WorldGrid.TilesCount,
      UnityData.GetIdealBatchCount(Find.WorldGrid.TilesCount),
      dependency: default);
    snapshotHandle = new ComputeWinterCostsJob
    {
      ticksAbs = GenTicks.TicksAbs,
      winter = winter.Write
    }.ScheduleParallel(Find.WorldGrid.TilesCount,
      UnityData.GetIdealBatchCount(Find.WorldGrid.TilesCount),
      dependency: snapshotHandle);
    snapshotHandle.Complete();

    // The rest can be computed asynchronously
    handle = new ComputeCoastalStatesJob
    {
      offsets = surface.UnsafeTileIDToNeighbors_offsets,
      neighbors = surface.UnsafeTileIDToNeighbors_values,
      tileData = tiles,
      tileCount = tileCount,
      isCoastal = isCoastal
    }.ScheduleParallel(wordCount, UnityData.GetIdealBatchCount(wordCount),
      dependency: default);
    List<VehicleDef> vehicleDefs = DefDatabase<VehicleDef>.AllDefsListForReading;
    NativeArray<JobHandle> handles = new(vehicleDefs.Count, Allocator.TempJob);
    try
    {
      for (int i = 0; i < vehicleDefs.Count; i++)
      {
        VehicleDef vehicleDef = vehicleDefs[i];
        JobHandle pathHandle = new ComputePathGridJob(new ComputePathGridJob.Data(vehicleDef)
        {
          pathGrid = pathGridList[vehicleDef], tileData = tiles, isCoastal = isCoastal, winter = winter.Write
        }).ScheduleParallel(Find.WorldGrid.TilesCount, UnityData.GetIdealBatchCount(Find.WorldGrid.TilesCount),
          dependency: handle);
        if (GridOwners.World.IsOwner(vehicleDef))
        {
          pathHandle = reachability.ScheduleRegeneration(vehicleDef, this[vehicleDef].WritableGrid, pathHandle);
        }

        handles[i] = pathHandle;
      }

      handle = JobHandle.CombineDependencies(handles);
    }
    catch
    {
      recalculating.Value = false;
      handle.Complete();
      throw;
    }
    finally
    {
      handles.Dispose();
    }
  }

  /// <summary>
  /// Calculate path cost for <paramref name="vehicleDef"/> at <paramref name="tile"/>
  /// </summary>
  [Profile] // TODO 1.8 - Remove or refactor into purely explanation function.
  public static float CalculatedMovementDifficultyAt(PlanetTile tile, VehicleDef vehicleDef,
    StringBuilder explanation = null, bool coastalTravel = true)
  {
    Tile worldTile = Find.WorldGrid[tile];
    if (worldTile is not SurfaceTile surfaceTile)
    {
      Log.Error("Attempting to calculate movement difficulty for non-surface tile.");
      return ImpassableMovementDifficulty;
    }

    if (explanation is { Length: > 0 })
      explanation.AppendLine();

    List<SurfaceTile.RiverLink> rivers = surfaceTile.Rivers;
    if (!rivers.NullOrEmpty())
    {
      SurfaceTile.RiverLink riverLink = WorldHelper.BiggestRiverOnTile(rivers);
      if (riverLink.river != null)
      {
        if ((vehicleDef.properties.defaultImpassable & DefaultImpassable.Rivers) != 0)
        {
          explanation?.Append($"{riverLink.river.LabelCap}: Impassable");
          return ImpassableMovementDifficulty;
        }
        if (vehicleDef.properties.customRiverCosts.TryGetValue(riverLink.river, out float riverCost)
          && !Mathf.Approximately(riverCost, ImpassableMovementDifficulty))
        {
          explanation?.Append($"{riverLink.river.LabelCap}: {riverCost.ToStringWithSign("0.#")}");
          return riverCost;
        }
      }
    }

    float defaultBiomeCost;
    if ((vehicleDef.properties.defaultImpassable & DefaultImpassable.Biomes) != 0)
    {
      defaultBiomeCost = ImpassableMovementDifficulty;
    }
    else
    {
      BiomeDef biomeDef = surfaceTile.PrimaryBiome;
      defaultBiomeCost = biomeDef.impassable ?
        ImpassableMovementDifficulty :
        biomeDef.movementDifficulty;
    }

    if (coastalTravel && vehicleDef.CoastalTravel(tile))
    {
      defaultBiomeCost = Mathf.Min(defaultBiomeCost,
        vehicleDef.properties.customBiomeCosts[BiomeDefOf.Ocean]);
    }

    float biomeCost =
      vehicleDef.properties.customBiomeCosts.TryGetValue(surfaceTile.PrimaryBiome,
        defaultBiomeCost);

    if (!vehicleDef.properties.customHillinessCosts.TryGetValue(surfaceTile.hilliness, out float hillinessCost))
    {
      if ((vehicleDef.properties.defaultImpassable & DefaultImpassable.Hilliness) != 0)
        return ImpassableMovementDifficulty;

      hillinessCost = HillinessMovementDifficultyOffset(surfaceTile.hilliness);
    }

    if (biomeCost >= ImpassableMovementDifficulty || hillinessCost >= ImpassableMovementDifficulty)
    {
      explanation?.Append("Impassable".Translate());
      return ImpassableMovementDifficulty;
    }

    if (!surfaceTile.Roads.NullOrEmpty())
    {
      if ((vehicleDef.properties.defaultImpassable & DefaultImpassable.Roads) != 0 &&
        !surfaceTile.Roads.Exists(PassableRoad))
      {
        return ImpassableMovementDifficulty;
      }
      if (biomeCost < ImpassableMovementDifficulty && VehicleMod.settings.main.ignoreBiomeCostOnRoads)
      {
        biomeCost = 1;
        hillinessCost = 0;
      }
    }

    explanation?.Append(surfaceTile.PrimaryBiome.LabelCap + ": " +
      biomeCost.ToStringWithSign("0.#"));

    float totalCost = biomeCost + hillinessCost;
    if (explanation != null && !Mathf.Approximately(hillinessCost, 0))
    {
      explanation.AppendLine();
      explanation.Append(surfaceTile.hilliness.GetLabelCap() + ": " +
        hillinessCost.ToStringWithSign("0.#"));
    }
    totalCost +=
      WinterPathingHelper.GetCurrentWinterMovementDifficultyFor(vehicleDef, tile,
        explanation: explanation);
    return totalCost;

    bool PassableRoad(SurfaceTile.RoadLink roadLink)
    {
      return vehicleDef.properties.customRoadCosts.ContainsKey(roadLink.road);
    }
  }

  /// <summary>
  /// Max cost on <paramref name="tile"/> given neighbor tile <paramref name="neighbor"/> for <paramref name="vehicleDef"/>
  /// </summary>
  /// <remarks>
  /// <paramref name="tile"/> must have coast
  /// </remarks>
  /// <param name="tile"></param>
  /// <param name="neighbor"></param>
  /// <param name="vehicleDef"></param>
  public static float ConsistentDirectionCost(PlanetTile tile, PlanetTile neighbor,
    VehicleDef vehicleDef)
  {
    return Mathf.Max(CalculatedMovementDifficultyAt(tile, vehicleDef),
      CalculatedMovementDifficultyAt(neighbor, vehicleDef));
  }

  public override void FinalizeInit(bool fromLoad)
  {
    allPathCostsRecalculatedDayOfYear = DayOfYearAt0Long;
    RecalculateAllPathCosts();
    CompletePathGridJob();
  }

  [DebugAction(VehicleHarmony.VehiclesLabel, name = "Regen WorldGrid",
    allowedGameStates = AllowedGameStates.PlayingOnWorld)]
  private static void RecalculatePathGrid()
  {
    Find.World.GetComponent<WorldVehiclePathGrid>().RecalculateAllPathCosts();
  }

  public void Dispose()
  {
    if (disposed)
      return;

    disposed = true;
    handle.Complete();

    isCoastal.Dispose();
    winter.Dispose();
    winter = null;
    for (int i = 0; i < pathGridList.Length; i++)
    {
      if (pathGridList[i] is { } pathGrid)
      {
        pathGrid.Dispose();
        pathGridList[i] = null;
      }
    }
    reachability.Dispose();
  }

  [PublicAPI]
  public enum GridState
  {
    None,
    PathGridDirty,
    RegionsDirty
  }

  public enum Event
  {
    RecalculateStarting,
    RecalculateFinished,
  }

  public sealed class PathGrid : IDisposable
  {
    private readonly DoubleBuffer<NativeArray<float>> costs;

    public float this[int index]
    {
      get => costs.Read[index];
      internal set
      {
        costs.Write[index] = value;
      }
    }

    public PathGrid(VehicleDef owner, int size)
    {
      Owner = owner;
      costs = new DoubleBuffer<NativeArray<float>>(
        a: new NativeArray<float>(size, Allocator.Persistent,
          options: NativeArrayOptions.UninitializedMemory),
        b: new NativeArray<float>(size, Allocator.Persistent,
          options: NativeArrayOptions.UninitializedMemory));
    }

    public bool Enabled { get; internal set; }

    public VehicleDef Owner { get; }

    internal NativeArray<float>.ReadOnly ReadableGrid => costs.Read.AsReadOnly();

    internal NativeArray<float> WritableGrid => costs.Write;

    public void CostsRecalculated()
    {
      Enabled = true;
      costs.Swap();
    }

    public void Reset()
    {
      Enabled = false;
    }

    public void Dispose()
    {
      ObjectDisposedException.ThrowIf(costs.Disposed, this);
      costs.Dispose();
    }
  }
}
