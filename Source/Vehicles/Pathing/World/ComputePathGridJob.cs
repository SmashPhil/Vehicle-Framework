using System.Collections.Generic;
using CoreLib.Collections;
using RimWorld;
using RimWorld.Planet;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using static Vehicles.World.WorldVehiclePathGrid;

namespace Vehicles.World;

internal readonly struct ComputePathGridJob : IJobFor
{
  private readonly PathGrid pathGrid;
  [ReadOnly] private readonly TileData[] tileData;
  [ReadOnly] private readonly NativeBitArraySlim isCoastal;
  [ReadOnly] private readonly NativeArray<float> winter;

  private readonly bool canTravelCoast;
  private readonly DefaultImpassable defaultImpassable;
  private readonly Dictionary<RiverDef, float> customRiverCosts;
  private readonly Dictionary<BiomeDef, float> customBiomeCosts;
  private readonly Dictionary<Hilliness, float> customHillinessCosts;
  private readonly Dictionary<RoadDef, float> customRoadCosts;
  private readonly bool ignoreBiomeCostOnRoad;
  private readonly float winterSpeedMultiplier;

  public ComputePathGridJob(in Data data)
  {
    pathGrid = data.pathGrid;
    tileData = data.tileData;
    isCoastal = data.isCoastal;
    winter = data.winter;

    canTravelCoast = data.canTravelCoast;
    defaultImpassable = data.defaultImpassable;
    customRiverCosts = data.customRiverCosts;
    customBiomeCosts = data.customBiomeCosts;
    customHillinessCosts = data.customHillinessCosts;
    customRoadCosts = data.customRoadCosts;
    ignoreBiomeCostOnRoad = data.ignoreBiomeCostOnRoad;
    winterSpeedMultiplier = data.winterSpeedMultiplier;
  }

  public void Execute(int index)
  {
    // TODO - Support other planet layers
    TileData data = tileData[index];
    PlanetTile tile = data.tile;
    pathGrid[tile] = CalculatedMovementDifficultyAt(data);
  }

  private float CalculatedMovementDifficultyAt(in TileData data)
  {
    if (GetRiverCostAt(data, out float riverCost))
      return riverCost;

    if (!customBiomeCosts.TryGetValue(data.primaryBiome, out float biomeCost))
    {
      biomeCost = GetDefaultBiomeCost(data);
    }
    if (!customHillinessCosts.TryGetValue(data.hilliness, out float hillinessCost))
    {
      if ((defaultImpassable & DefaultImpassable.Hilliness) != 0)
        return ImpassableMovementDifficulty;

      hillinessCost = HillinessMovementDifficultyOffset(data.hilliness);
    }
    if (hillinessCost >= ImpassableMovementDifficulty)
      return ImpassableMovementDifficulty;

    if (data.roads.Count > 0)
    {
      if (ImpassableRoadAt(data))
        return ImpassableMovementDifficulty;

      if (ignoreBiomeCostOnRoad && biomeCost < ImpassableMovementDifficulty)
      {
        biomeCost = 1;
        hillinessCost = 0;
      }
    }
    if (biomeCost >= ImpassableMovementDifficulty)
      return ImpassableMovementDifficulty;

    float winterCost = GetWinterCost(data.tile);
    float totalCost = biomeCost + hillinessCost + winterCost;
    return totalCost;
  }

  private bool GetRiverCostAt(in TileData data, out float riverCost)
  {
    riverCost = 0;
    if (data.river is not { river: not null } riverLink)
      return false;

    if ((defaultImpassable & DefaultImpassable.Rivers) != 0)
    {
      riverCost = ImpassableMovementDifficulty;
      return true;
    }
    return customRiverCosts.TryGetValue(riverLink.river, out riverCost)
           && !Mathf.Approximately(riverCost, ImpassableMovementDifficulty);
  }

  private float GetDefaultBiomeCost(in TileData data)
  {
    float defaultBiomeCost;
    if ((defaultImpassable & DefaultImpassable.Biomes) != 0)
    {
      defaultBiomeCost = ImpassableMovementDifficulty;
    }
    else
    {
      BiomeDef biomeDef = data.primaryBiome;
      defaultBiomeCost = biomeDef.impassable ? ImpassableMovementDifficulty : biomeDef.movementDifficulty;
    }
    if (canTravelCoast && isCoastal.IsSet(data.tile) && customBiomeCosts.TryGetValue(BiomeDefOf.Ocean, out float oceanCost))
    {
      defaultBiomeCost = Mathf.Min(defaultBiomeCost, oceanCost);
    }
    return defaultBiomeCost;
  }

  private bool ImpassableRoadAt(in TileData data)
  {
    if ((defaultImpassable & DefaultImpassable.Roads) == 0)
      return false;

    foreach (SurfaceTile.RoadLink link in data.roads)
    {
      if (customRoadCosts.ContainsKey(link.road))
        return false;
    }
    return true;
  }

  private float GetWinterCost(PlanetTile tile)
  {
    return winter[tile] * winterSpeedMultiplier;
  }

  public struct Data
  {
    public required PathGrid pathGrid;
    public required TileData[] tileData;
    public required NativeBitArraySlim isCoastal;
    public required NativeArray<float> winter;

    public bool canTravelCoast;
    public DefaultImpassable defaultImpassable;
    public Dictionary<RiverDef, float> customRiverCosts;
    public Dictionary<BiomeDef, float> customBiomeCosts;
    public Dictionary<Hilliness, float> customHillinessCosts;
    public Dictionary<RoadDef, float> customRoadCosts;
    public bool ignoreBiomeCostOnRoad;
    public float winterSpeedMultiplier;

    public Data(VehicleDef vehicleDef)
    {
      canTravelCoast = vehicleDef.properties.customBiomeCosts.TryGetValue(BiomeDefOf.Ocean, out float pathCost) &&
                       pathCost < ImpassableMovementDifficulty;
      defaultImpassable = vehicleDef.properties.defaultImpassable;
      customRiverCosts = vehicleDef.properties.customRiverCosts;
      customBiomeCosts = vehicleDef.properties.customBiomeCosts;
      customHillinessCosts = vehicleDef.properties.customHillinessCosts;
      customRoadCosts = vehicleDef.properties.customRoadCosts;

      ignoreBiomeCostOnRoad = VehicleMod.settings.main.ignoreBiomeCostOnRoads;
      winterSpeedMultiplier = SettingsCache.TryGetValue(vehicleDef, typeof(VehicleProperties),
        nameof(VehicleProperties.winterCost), vehicleDef.properties.winterCost);
    }
  }
}
