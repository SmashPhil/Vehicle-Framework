using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using JetBrains.Annotations;
using RimWorld;
using RimWorld.Planet;
using SmashTools.PathFinder.World;
using SmashTools.Performance;
using UnityEngine;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.World;

[PublicAPI]
public sealed class VehicleCaravan_PathFollower : IExposable
{
  private const int MaxMoveTicks = 30000;

  // TODO 1.8 - Remove
  public const float DefaultPathCostToPayPerTick = 1f;
  public const int FinalNoRestPushMaxDurationTicks = 10000;

  private readonly VehicleCaravan caravan;

  private bool moving;
  private bool paused;
  private PlanetTile nextTile = PlanetTile.Invalid;
  public int previousTileForDrawingIfInDoubt = -1;
  public float nextTileCostLeft;
  public float nextTileCostTotal = 1f;
  private PlanetTile destTile;
  private CaravanArrivalAction arrivalAction;
  private WorldPathReceipt receipt;
  public WorldPath curPath;

  public VehicleCaravan_PathFollower(VehicleCaravan caravan)
  {
    this.caravan = caravan;
  }

  public PlanetTile Destination => destTile;

  public PlanetTile NextTile => nextTile;

  public bool Moving => moving && caravan.Spawned;

  public bool MovingNow
  {
    get
    {
      return Moving && !Paused && !caravan.CantMove && !caravan.OutOfFuel &&
        !caravan.VehicleCantMove;
    }
  }

  public CaravanArrivalAction ArrivalAction => Moving ? arrivalAction : null;

  public bool Paused
  {
    get { return Moving && paused; }
    set
    {
      if (value == paused)
      {
        return;
      }
      if (!value)
      {
        paused = false;
      }
      else if (!Moving)
      {
        Log.Error($"Tried to pause caravan movement of {caravan.ToStringSafe<Caravan>()} but it's not moving.");
      }
      else
      {
        paused = true;
      }
      caravan.Notify_DestinationOrPauseStatusChanged();
    }
  }

  public bool StartPath(PlanetTile destTile, CaravanArrivalAction arrivalAction,
    bool repathImmediately = false, bool resetPauseStatus = true)
  {
    caravan.autoJoinable = false;
    if (resetPauseStatus)
    {
      paused = false;
    }
    if (arrivalAction != null && !arrivalAction.StillValid(caravan, destTile))
    {
      return false;
    }
    if (!IsPassable(caravan.Tile) && !TryRecoverFromUnwalkablePosition())
    {
      return false;
    }
    if (moving && curPath != null && this.destTile == destTile)
    {
      this.arrivalAction = arrivalAction;
      return true;
    }
    if (!WorldVehiclePathGrid.Instance.reachability.CanReach(caravan, destTile))
    {
      PatherFailed();
      return false;
    }

    receipt?.Dispose();
    receipt = null;

    this.destTile = destTile;
    this.arrivalAction = arrivalAction;
    caravan.Notify_DestinationOrPauseStatusChanged();
    if (nextTile < 0 || !IsNextTilePassable())
    {
      nextTile = caravan.Tile;
      nextTileCostLeft = 0f;
      previousTileForDrawingIfInDoubt = -1;
    }
    if (AtDestinationPosition())
    {
      PatherArrived();
      return true;
    }
    curPath?.Dispose();
    curPath = null;
    moving = true;
    if (repathImmediately)
    {
      SetPath(GenerateNewPath());
      if (curPath is { Found: true } && nextTileCostLeft <= 0f && moving)
      {
        TryEnterNextPathTile();
      }
    }
    else
    {
      RequestNewPath();
    }
    return true;
  }

  public void StopDead()
  {
    receipt?.Dispose();
    receipt = null;
    curPath?.Dispose();
    curPath = null;
    moving = false;
    paused = false;
    nextTile = caravan.Tile;
    previousTileForDrawingIfInDoubt = -1;
    arrivalAction = null;
    nextTileCostLeft = 0f;
    caravan.Notify_DestinationOrPauseStatusChanged();
  }

  public void PatherTick()
  {
    if (moving && arrivalAction != null && !arrivalAction.StillValid(caravan, Destination))
    {
      string failMessage = arrivalAction.StillValid(caravan, Destination).FailMessage;
      Messages.Message(
        "MessageCaravanArrivalActionNoLongerValid".Translate(caravan.Name).CapitalizeFirst() +
        (failMessage != null ? " " + failMessage : ""), caravan,
        MessageTypeDefOf.NegativeEvent);
      StopDead();
    }

    if (receipt != null && !TrySetNewPath())
      return;

    if (caravan.CantMove || caravan.VehicleCantMove || caravan.OutOfFuel || paused)
      return;

    if (nextTileCostLeft > 0f)
    {
      nextTileCostLeft -= CostToPayThisTick();
      return;
    }
    if (moving)
    {
      TryEnterNextPathTile();
    }
  }

  public void Notify_Teleported_Int()
  {
    StopDead();
  }

  public bool IsPassable(PlanetTile tile)
  {
    return caravan.UniqueVehicleDefsInCaravan()
     .All(v => WorldVehiclePathGrid.Instance.Passable(tile, v));
  }

  public bool IsNextTilePassable()
  {
    return caravan.UniqueVehicleDefsInCaravan()
     .All(v => WorldVehiclePathGrid.Instance.Passable(nextTile, v));
  }

  private bool TryRecoverFromUnwalkablePosition()
  {
    if (caravan.VehiclesListForReading.All(vehicle =>
      vehicle.VehicleDef.type == VehicleType.Air))
    {
      return false;
    }
    if (GenWorldClosest.TryFindClosestTile(caravan.Tile,
      planetTile => IsPassable(planetTile) &&
        WorldVehiclePathGrid.Instance.reachability.CanReach(caravan, planetTile),
      out PlanetTile tile))
    {
      Log.Warning($"{caravan} on impassable tile: {caravan.Tile}. Teleporting to {tile}");
      caravan.Tile = tile;
      caravan.Notify_VehicleTeleported();
      return true;
    }
    Log.Error(
      $"{caravan} on impassable tile: {caravan.Tile}. Could not find moveable position nearby. Destroying caravan.");
    caravan.Destroy();
    return false;
  }

  private void PatherArrived()
  {
    CaravanArrivalAction caravanArrivalAction = arrivalAction;
    StopDead();
    if (caravanArrivalAction != null && caravanArrivalAction.StillValid(caravan, caravan.Tile))
    {
      caravanArrivalAction.Arrived(caravan);
      return;
    }
    if (caravan.IsPlayerControlled && !caravan.VisibleToCameraNow())
    {
      Messages.Message("MessageCaravanArrivedAtDestination".Translate(caravan.Label), caravan,
        MessageTypeDefOf.TaskCompletion);
    }
  }

  private void PatherFailed()
  {
    StopDead();
  }

  private void TryEnterNextPathTile()
  {
    if (!IsNextTilePassable())
    {
      PatherFailed();
      return;
    }
    caravan.Tile = nextTile;
    if (AtDestinationPosition())
    {
      PatherArrived();
      return;
    }
    if (NeedNewPath())
    {
      RequestNewPath();
      return;
    }

    if (curPath.NodesLeftCount == 0)
    {
      Log.Error(caravan + " ran out of path nodes. Force-arriving.");
      PatherArrived();
      return;
    }
    SetupMoveIntoNextTile();
  }

  private void SetupMoveIntoNextTile()
  {
    if (curPath.NodesLeftCount < 2)
    {
      Log.Error($"{caravan} at {caravan.Tile} ran out of path nodes while pathing to {destTile}.");
      PatherFailed();
      return;
    }
    nextTile = curPath.ConsumeNextNode();
    previousTileForDrawingIfInDoubt = -1;
    if (!IsPassable(nextTile))
    {
      Log.Error($"{caravan} entering {nextTile} which is impassable");
    }
    int cost = CostToMove(caravan.Tile, nextTile);
    nextTileCostTotal = cost;
    nextTileCostLeft = cost;
  }

  private int CostToMove(PlanetTile start, PlanetTile end)
  {
    return CostToMove(caravan, start, end);
  }

  [Obsolete("Use other overload for CostToMove")] // TODO 1.8 - Remove
  public static int CostToMove(VehicleCaravan caravan, PlanetTile start, PlanetTile end, int? ticksAbs)
  {
    return CostToMove(caravan.VehiclesListForReading, caravan.TicksPerMove, start, end,
      ticksAbs: ticksAbs);
  }

  public static int CostToMove(VehicleCaravan caravan, PlanetTile start, PlanetTile end)
  {
    var data = new TicksPerMoveData { tile = start, nextTile = end, ticksPerMove = caravan.TicksPerMove };
    return CostToMove(caravan.VehiclesListForReading, in data);
  }

  [Obsolete("Use other overload for CostToMove")] // TODO 1.8 - Remove
  public static int CostToMove(List<VehicleDef> vehicleDefs, int ticksPerMove, PlanetTile start,
    PlanetTile end, int? ticksAbs = null, StringBuilder explanation = null,
    string caravanTicksPerMoveExplanation = null)
  {
    var data = new TicksPerMoveData { tile = start, nextTile = end, ticksAbs = ticksAbs, explanation = explanation };
    return CostToMove(vehicleDefs, in data);
  }

  [Profile]
  public static int CostToMove(List<VehicleDef> vehicleDefs, ref readonly TicksPerMoveData data)
  {
    PlanetTile start = data.tile;
    PlanetTile end = data.nextTile;
    if (start == end)
      return 0;

    StringBuilder explanation = data.explanation;
    explanation?.AppendLine(data.caravanTicksPerMoveExplanation);
    if (explanation != null)
    {
      explanation.AppendLine();
      explanation.AppendLine("TileMovementDifficulty".Translate() + ":");
    }

    float cost = float.MinValue;
    string tileExplanation = null;
    foreach (VehicleDef vehicleDef in vehicleDefs)
    {
      using var tileSbScope = GlobalObjectPool.Get(out StringBuilder tileStringBuilder);
      float newCost = WorldVehiclePathGrid.CalculatedMovementDifficultyAt(end, vehicleDef,
        explanation != null ? tileStringBuilder : null);
      if (newCost > cost)
      {
        cost = newCost;
        tileExplanation = tileStringBuilder.ToString();
      }
    }
    explanation?.AppendLine(tileExplanation.Indented("  "));

    RoadCostHelper.RoadMultiplier roadSummary =
      RoadCostHelper.GetRoadMovementMultiplier(vehicleDefs, start, end);
    if (explanation != null)
    {
      if (roadSummary.HasMultiplier)
      {
        explanation.AppendLine($"  {roadSummary.Explanation}");
      }
      explanation.AppendLine($"  = {cost * roadSummary.multiplier:0.##}");
    }

    int finalTicksPerMove = Mathf.RoundToInt(data.ticksPerMove * cost * roadSummary.multiplier);
    finalTicksPerMove = Mathf.Clamp(finalTicksPerMove, 1, MaxMoveTicks);
    if (explanation != null)
    {
      explanation.AppendLine();
      explanation.AppendLine("FinalCaravanMovementSpeed".Translate() + ":");
      float preProcessSpeed = GenDate.TicksPerDay / (float)data.ticksPerMove;
      float finalCost = cost * roadSummary.multiplier;
      explanation.Append(
        $"  {preProcessSpeed:0.#} / {finalCost:0.##} = " +
        $"{GenDate.TicksPerDay / finalTicksPerMove:0.##} {"TilesPerDay".Translate()}");
    }
    return finalTicksPerMove;
  }

  // TODO 1.8 - Remove
  [Profile, Obsolete("Use overload with TicksPerMoveData")]
  public static int CostToMove(List<VehiclePawn> vehicles, int ticksPerMove, PlanetTile start,
    PlanetTile end, int? ticksAbs = null, StringBuilder explanation = null,
    string caravanTicksPerMoveExplanation = null)
  {
    var data = new TicksPerMoveData { tile = start, nextTile = end, ticksAbs = ticksAbs, explanation = explanation };
    return CostToMove(vehicles, in data);
  }

  [Profile]
  public static int CostToMove(List<VehiclePawn> vehicles, ref readonly TicksPerMoveData data)
  {
    PlanetTile start = data.tile;
    PlanetTile end = data.nextTile;
    if (start == end)
      return 0;

    StringBuilder explanation = data.explanation;
    explanation?.AppendLine(data.caravanTicksPerMoveExplanation);
    float winterCost = WinterPathingHelper.GetCurrentWinterMovementDifficultyOffset(vehicles, end);
    RiverDef river = winterCost > 0f && Find.WorldGrid[end] is SurfaceTile { Rivers: { Count: > 0 } rivers }
      ? WorldHelper.BiggestRiverOnTile(rivers).river
      : null;
    float cost = float.MinValue;
    bool showWinterCost = false;

    string tileExplanation = null;
    foreach (VehiclePawn vehicle in vehicles)
    {
      VehicleDef vehicleDef = vehicle.VehicleDef;
      using var tileSbScope = GlobalObjectPool.Get(out StringBuilder tileStringBuilder);
      float newCost = WorldVehiclePathGrid.CalculatedMovementDifficultyAt(end, vehicleDef,
        explanation != null ? tileStringBuilder : null);
      // Custom river costs return before the tile calculation adds winter.
      bool includesBaseWinter = winterCost > 0f && newCost < WorldVehiclePathGrid.ImpassableMovementDifficulty &&
        (river == null || !vehicleDef.properties.customRiverCosts.TryGetValue(river, out float riverCost) ||
          Mathf.Approximately(riverCost, WorldVehiclePathGrid.ImpassableMovementDifficulty));
      if (includesBaseWinter)
      {
        newCost += winterCost - WinterPathingHelper.GetCurrentWinterMovementDifficultyFor(vehicleDef, end);
      }
      if (newCost > cost)
      {
        cost = newCost;
        showWinterCost = includesBaseWinter;
        if (explanation != null)
        {
          tileExplanation = tileStringBuilder.ToString();
          if (includesBaseWinter)
          {
            // Replace the tile's final winter line with the caravan penalty below.
            tileExplanation = tileExplanation[..tileExplanation.LastIndexOf('\n')].TrimEnd('\r');
          }
        }
      }
    }
    if (explanation != null)
    {
      if (tileExplanation != null)
        explanation.AppendLine(tileExplanation.Indented("  "));
      if (showWinterCost)
        explanation.AppendLine($"  {"Winter".Translate()}: {winterCost.ToStringWithSign("0.#")}");
    }

    RoadCostHelper.RoadMultiplier roadSummary = RoadCostHelper.GetRoadMovementMultiplier(vehicles, start, end);
    if (explanation != null)
    {
      if (roadSummary.HasMultiplier)
      {
        explanation.AppendLine($"  {roadSummary.Explanation}");
      }
      explanation.AppendLine($"  = {cost * roadSummary.multiplier:0.##}");
    }

    int finalTicksPerMove = (int)(data.ticksPerMove * cost * roadSummary.multiplier);
    finalTicksPerMove = Mathf.Clamp(finalTicksPerMove, 1, MaxMoveTicks);
    if (explanation != null)
    {
      explanation.AppendLine();
      explanation.AppendLine("FinalCaravanMovementSpeed".Translate() + ":");
      float preProcessSpeed = GenDate.TicksPerDay / (float)data.ticksPerMove;
      float finalCost = cost * roadSummary.multiplier;
      explanation.Append(
        $"  {preProcessSpeed:0.#} / {finalCost:0.##} = " +
        $"{GenDate.TicksPerDay / finalTicksPerMove:0.##} {"TilesPerDay".Translate()}");
    }
    return finalTicksPerMove;
  }

  public static bool IsValidFinalPushDestination(PlanetTile tile)
  {
    foreach (WorldObject worldObject in Find.WorldObjects.AllWorldObjects)
    {
      if (worldObject.Tile == tile && worldObject is not Caravan)
        return true;
    }
    return false;
  }

  private float CostToPayThisTick()
  {
    float num = 1f;
    if (DebugSettings.fastCaravans)
    {
      num = 100f;
    }
    if (num < nextTileCostTotal / MaxMoveTicks)
    {
      num = nextTileCostTotal / MaxMoveTicks;
    }
    return num;
  }

  private bool TrySetNewPath()
  {
    if (receipt is not { IsCompleted: true })
      return false;

    WorldPath worldPath = receipt.GetPath();
    receipt.Dispose();
    receipt = null;
    if (!worldPath.Found)
    {
      PatherFailed();
      return false;
    }
    SetPath(worldPath);
    return true;
  }

  private void SetPath(WorldPath worldPath)
  {
    if (worldPath is not { Found: true })
      return;

    PlanetTile startTile = worldPath.FirstNode;
    if (startTile != caravan.Tile)
    {
      if (worldPath.NodesLeftCount >= 2 && worldPath.Peek(1) == caravan.Tile)
      {
        worldPath.ConsumeNextNode();
        if (moving)
        {
          previousTileForDrawingIfInDoubt = nextTile;
          nextTile = caravan.Tile;
          nextTileCostLeft = nextTileCostTotal - nextTileCostLeft;
        }
      }
      else
      {
        worldPath.AddNodeAtStart(caravan.Tile);
      }
    }
    curPath?.Dispose();
    curPath = worldPath;
  }

  private WorldPath GenerateNewPath()
  {
    PlanetTile startTile = moving && nextTile.Valid && IsNextTilePassable() ? nextTile : caravan.Tile;
    return WorldVehiclePathfinder.Instance.FindPath(startTile, destTile, caravan);
  }

  private void RequestNewPath()
  {
    Assert.IsNull(receipt);
    PlanetTile startTile = moving && nextTile.Valid && IsNextTilePassable() ? nextTile : caravan.Tile;
    receipt = WorldVehiclePathfinder.Instance.RequestPath(startTile, destTile,
      caravan.UniqueVehicleDefsInCaravan().ToList());
  }

  private bool AtDestinationPosition()
  {
    return caravan.Tile == destTile;
  }

  private bool NeedNewPath()
  {
    const int MaxCheckAheadNodes = 20;

    if (!moving || receipt != null)
      return false;

    if (curPath is not { Found: true, NodesLeftCount: > 0 })
      return true;

    for (int i = 0; i < MaxCheckAheadNodes && i < curPath.NodesLeftCount; i++)
    {
      PlanetTile tileId = curPath.Peek(i);
      if (!IsPassable(tileId))
      {
        return true;
      }
    }
    return false;
  }

  public void ExposeData()
  {
    Scribe_Values.Look(ref moving, nameof(moving), true);
    Scribe_Values.Look(ref paused, nameof(paused));
    Scribe_Values.Look(ref nextTile, nameof(nextTile));
    Scribe_Values.Look(ref previousTileForDrawingIfInDoubt,
      nameof(previousTileForDrawingIfInDoubt));
    Scribe_Values.Look(ref nextTileCostLeft, nameof(nextTileCostLeft));
    Scribe_Values.Look(ref nextTileCostTotal, nameof(nextTileCostTotal));
    Scribe_Values.Look(ref destTile, nameof(destTile));
    Scribe_Deep.Look(ref arrivalAction, nameof(arrivalAction));
    if (Scribe.mode == LoadSaveMode.PostLoadInit)
    {
      // If vehicles failed to load, it may no longer be a valid VehicleCaravan
      caravan.RecacheVehiclesOrConvertCaravan();
      if (Current.ProgramState != ProgramState.Entry && moving &&
        !StartPath(destTile, arrivalAction, repathImmediately: false, resetPauseStatus: false))
      {
        StopDead();
      }
    }
  }
}
