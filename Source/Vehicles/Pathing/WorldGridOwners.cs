using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using SmashTools;
using SmashTools.Collections;
using UnityEngine;

namespace Vehicles.World;

public class WorldGridOwners : GridOwnerList<WorldGridOwners.PathConfig>
{
  public WorldGridOwners(List<VehicleDef> vehicleDefs) : base(vehicleDefs)
  {
  }

  protected override bool CanTransferOwnershipTo(VehicleDef vehicleDef)
  {
    // WorldVehiclePathGrid does not calculate lazily, so there's no need for ownership transfer
    return false;
  }

  // Accessed from Init, already locked for the duration of owner generation
  protected override void GenerateConfigs()
  {
    configs = new DefList<PathConfig, VehicleDef>(vehicleDef => new PathConfig(vehicleDef));
    foreach (VehicleDef vehicleDef in vehicleDefs)
    {
      configs[vehicleDef.DefIndex] = new PathConfig(vehicleDef);
    }
  }

  public bool MatchingReachability(VehicleDef vehicleDef, VehicleDef otherVehicleDef)
  {
    IPathConfig config = configs[vehicleDef.DefIndex];
    IPathConfig otherConfig = configs[otherVehicleDef.DefIndex];
    return config.MatchesReachability(otherConfig);
  }

  public readonly struct PathConfig : IPathConfig
  {
    private readonly VehicleDef vehicleDef;

    private readonly DefaultImpassable defaultWorldImpassable;
    private readonly SimpleDictionary<RoadDef, float> customRoadCosts;
    private readonly SimpleDictionary<BiomeDef, float> customBiomeCosts;
    private readonly SimpleDictionary<Hilliness, float> customHillinessCosts;
    private readonly SimpleDictionary<RiverDef, float> customRiverCosts;

    internal PathConfig(VehicleDef vehicleDef)
    {
      const DefaultImpassable BitMaskWorld =
        DefaultImpassable.Biomes | DefaultImpassable.Rivers |
        DefaultImpassable.Hilliness | DefaultImpassable.Roads;

      this.vehicleDef = vehicleDef;

      defaultWorldImpassable = vehicleDef.properties.defaultImpassable & BitMaskWorld;
      customRoadCosts = vehicleDef.properties.customRoadCosts;
      customBiomeCosts = vehicleDef.properties.customBiomeCosts;
      customHillinessCosts = vehicleDef.properties.customHillinessCosts;
      customRiverCosts = vehicleDef.properties.customRiverCosts;
    }

    bool IPathConfig.UsesRegions =>
      !Mathf.Approximately(vehicleDef.GetStatValueAbstract(VehicleStatDefOf.MoveSpeed), 0);

    bool IPathConfig.MatchesReachability(IPathConfig other)
    {
      if (other is not PathConfig pathConfig)
        return false;

      if (defaultWorldImpassable != pathConfig.defaultWorldImpassable)
        return false;
      if ((defaultWorldImpassable & DefaultImpassable.Roads) != 0 &&
        !MatchingRoads(customRoadCosts, pathConfig.customRoadCosts))
        return false;
      if (!MatchingValues(customBiomeCosts, pathConfig.customBiomeCosts))
        return false;
      if (!MatchingValues(customHillinessCosts, pathConfig.customHillinessCosts))
        return false;
      if (!MatchingValues(customRiverCosts, pathConfig.customRiverCosts))
        return false;
      return EffectiveWinterCost(vehicleDef).Equals(EffectiveWinterCost(pathConfig.vehicleDef));

      static bool MatchingValues<T>(SimpleDictionary<T, float> lhs, SimpleDictionary<T, float> rhs)
      {
        if (lhs.Count != rhs.Count)
          return false;
        foreach ((T key, float cost) in lhs)
        {
          if (!rhs.TryGetValue(key, out float otherCost) || !cost.Equals(otherCost))
            return false;
        }
        return true;
      }

      static bool MatchingRoads(SimpleDictionary<RoadDef, float> lhs,
        SimpleDictionary<RoadDef, float> rhs)
      {
        if (lhs.Count != rhs.Count)
          return false;
        foreach (RoadDef roadDef in lhs.Keys)
        {
          if (!rhs.ContainsKey(roadDef))
            return false;
        }
        return true;
      }

      static float EffectiveWinterCost(VehicleDef vehicleDef) =>
        SettingsCache.TryGetValue(vehicleDef, typeof(VehicleProperties),
          nameof(VehicleProperties.winterCost), vehicleDef.properties.winterCost);
    }
  }
}
