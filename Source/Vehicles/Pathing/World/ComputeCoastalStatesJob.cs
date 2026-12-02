using System;
using CoreLib.Collections;
using RimWorld;
using RimWorld.Planet;
using Unity.Collections;
using Unity.Jobs;

namespace Vehicles.World;

internal struct ComputeCoastalStatesJob : IJobFor
{
  [ReadOnly] public required NativeArray<int> offsets;
  [ReadOnly] public required NativeArray<PlanetTile> neighbors;
  [ReadOnly] public required TileData[] tileData;
  public required int tileCount;

  [WriteOnly] public required NativeBitArraySlim isCoastal;

  public void Execute(int wordIndex)
  {
    int firstTile = wordIndex << 6;
    int endTile = Math.Min(firstTile + 64, tileCount);

    for (int tile = firstTile; tile < endTile; tile++)
    {
      int firstNeighbor = offsets[tile];
      int endNeighbor = tile + 1 < offsets.Length ? offsets[tile + 1] : neighbors.Length;
      bool coastal = false;
      for (int i = firstNeighbor; i < endNeighbor; i++)
      {
        if (tileData[neighbors[i].tileId].primaryBiome == BiomeDefOf.Ocean)
        {
          coastal = true;
          break;
        }
      }
      isCoastal.Set(tile, coastal);
    }
  }
}
