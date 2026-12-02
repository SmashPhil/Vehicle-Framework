using System;
using System.Collections.Generic;
using CoreLib.Collections;
using CoreLib.Performance;
using JetBrains.Annotations;
using RimWorld.Planet;
using Unity.Collections;
using Unity.Jobs;
using Verse;

namespace SmashTools.PathFinder.World;

[PublicAPI]
public sealed class WorldPathFinder : IDisposable
{
  public const float ImpassableCost = 1000;
  private const int JobBufferSize = 12;

  private readonly PlanetLayer planetLayer;

  private readonly ObjectPool<WorldPathData> pathDataPool;
  private readonly List<WorldPathReceipt> scheduledJobs;

  private bool disposed;

  public WorldPathFinder(PlanetLayer planetLayer)
  {
    this.planetLayer = planetLayer;
    pathDataPool = new ObjectPool<WorldPathData>(JobBufferSize,
      factory: () => CreateWorldPathData(Allocator.Persistent));
    scheduledJobs = new List<WorldPathReceipt>(JobBufferSize);
  }

  public WorldPathReceipt FindPath(in WorldPathRequest request)
  {
    ObjectDisposedException.ThrowIf(disposed, this);
    WorldPathReceipt receipt = null;
    NativeArrayList<float> packedGrids = default;
    try
    {
      receipt = CreateReceipt(request);
      packedGrids = NativeArrayList<float>.PackArrayList(request.pathGrids, Allocator.TempJob);
      receipt.JobHandle = new FindWorldPathJob(in request, receipt.PathData, packedGrids).Schedule();
      receipt.OnPathDataReleased += UntrackPathRequest;
      packedGrids.Dispose(receipt.JobHandle);
    }
    catch
    {
      receipt?.Dispose();
      packedGrids.Dispose();
      throw;
    }
    scheduledJobs.Add(receipt);
    return receipt;
  }

  public WorldPath FindPathNow(in WorldPathRequest request)
  {
    ObjectDisposedException.ThrowIf(disposed, this);
    using WorldPathReceipt receipt = CreateReceipt(request);
    using var packedGrids = NativeArrayList<float>.PackArrayList(request.pathGrids, Allocator.TempJob);
    new FindWorldPathJob(in request, receipt.PathData, packedGrids).Run();
    return receipt.GetPath();
  }

  public void CompleteAll()
  {
    if (scheduledJobs.Count == 0)
      return;

    while (scheduledJobs.Count > 0)
    {
      WorldPathReceipt receipt = scheduledJobs.Pop();
      try
      {
        receipt.Dispose();
      }
      catch (Exception ex)
      {
        Log.Error($"Exception thrown completing WorldPath job.\n{ex}");
      }
    }
  }

  private void UntrackPathRequest(WorldPathReceipt receipt)
  {
    receipt.OnPathDataReleased -= UntrackPathRequest;
    scheduledJobs.Remove(receipt);
  }

  private WorldPathReceipt CreateReceipt(in WorldPathRequest request)
  {
    WorldPathData pathData = GetWorldPathData(request);
    WorldPathReceipt receipt = new(request, pathData, pathDataPool);
    return receipt;
  }

  private WorldPathData GetWorldPathData(in WorldPathRequest request)
  {
    if (pathDataPool != null)
      return pathDataPool.Get();

    return CreateWorldPathData(Allocator.Persistent);
  }

  private WorldPathData CreateWorldPathData(Allocator allocator)
  {
    return new WorldPathData(planetLayer.TilesCount, Allocator.Persistent);
  }

  public void Dispose()
  {
    if (disposed)
      return;

    disposed = true;
    CompleteAll();
    pathDataPool.Clear();
  }
}
