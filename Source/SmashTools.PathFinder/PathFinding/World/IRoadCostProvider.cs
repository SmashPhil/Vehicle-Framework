using JetBrains.Annotations;
using RimWorld.Planet;

namespace SmashTools.PathFinder.World;

[PublicAPI]
public interface IRoadCostProvider
{
  float GetRoadMultiplier(PlanetTile from, PlanetTile to);
}
