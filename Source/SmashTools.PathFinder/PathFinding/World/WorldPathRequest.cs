using System;
using CoreLib.Collections;
using JetBrains.Annotations;
using RimWorld.Planet;
using Unity.Collections;

namespace SmashTools.PathFinder.World;

/// <summary>
/// Path parameters for a world pathfinding job on a single <see cref="PlanetLayer"/>.
/// </summary>
[PublicAPI]
public struct WorldPathRequest
{
  /// <summary>
  /// Starting tile of the path.
  /// </summary>
  public readonly PlanetTile from;

  /// <summary>
  /// Destination tile of the path.
  /// </summary>
  public readonly PlanetTile to;

  /// <summary>
  /// Movement cost grids indexed by tile ID.
  /// </summary>
  /// <remarks>
  /// The search uses the highest cost across the grids for each tile.
  /// </remarks>
  public required NativeArray<float>.ReadOnly[] pathGrids;

  /// <summary>
  /// Provides the road cost multiplier for movement between neighboring tiles.
  /// </summary>
  public required IRoadCostProvider roadCostProvider;

  /// <summary>
  /// Starting index in <see cref="neighbors"/> for each tile ID.
  /// </summary>
  /// <remarks>
  /// A tile's neighbor range ends before the next offset. For the last tile, it extends
  /// to the end of <see cref="neighbors"/>.
  /// </remarks>
  public required NativeArray<int> offsets;

  /// <summary>
  /// Flattened list of neighboring tiles, grouped by tile ID in <see cref="offsets"/> order.
  /// </summary>
  public required NativeArray<PlanetTile> neighbors;

  /// <summary>
  /// Indicates whether the request allows ocean travel.
  /// </summary>
  /// <remarks>This flag is currently unused by <see cref="WorldPathFinder"/>.</remarks>
  public bool hasOceanTravel;

  /// <summary>
  /// Multiplier applied to the estimated distance in tiles to the destination.
  /// </summary>
  public float heuristicStrength = 1;

  /// <summary>
  /// Minimum movement cost at which a tile is considered impassable, before applying road multipliers.
  /// </summary>
  public float impassablePathCost = WorldPathFinder.ImpassableCost;

  /// <summary>
  /// Maximum number of tiles to expand during the search or include when reconstructing the path.
  /// </summary>
  public int maxIterations = 250_000;

  /// <summary>
  /// Creates a world path request between two tiles on the same layer.
  /// </summary>
  /// <param name="from">Starting tile of the path.</param>
  /// <param name="to">Destination tile of the path.</param>
  /// <exception cref="ArgumentException">
  /// <paramref name="from"/> and <paramref name="to"/> belong to different layers.
  /// </exception>
  public WorldPathRequest(PlanetTile from, PlanetTile to)
  {
    if (from.Layer != to.Layer)
      throw new ArgumentException("Both PlanetTiles must belong to the same PlanetLayer.");

    this.from = from;
    this.to = to;
  }
}
