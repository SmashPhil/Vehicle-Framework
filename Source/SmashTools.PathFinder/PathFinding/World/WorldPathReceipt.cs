using System;
using CoreLib.PathFinding;
using CoreLib.Performance;
using JetBrains.Annotations;
using RimWorld.Planet;
using Unity.Jobs;
using UnityEngine.Assertions;
using Verse;

namespace SmashTools.PathFinder.World;

[PublicAPI]
public sealed class WorldPathReceipt : IPathPromise<WorldPath>
{
  private WorldPathData pathData;
  private IObjectPool<WorldPathData> dataPool;

  private bool disposed;

  internal event Action<WorldPathReceipt> OnPathDataReleased;

  internal WorldPathReceipt(in WorldPathRequest request, WorldPathData pathData)
  {
    WorldPathRequest = request;
    this.pathData = pathData;
  }

  internal WorldPathReceipt(in WorldPathRequest request, WorldPathData pathData, IObjectPool<WorldPathData> dataPool)
    : this(request, pathData)
  {
    this.dataPool = dataPool;
  }

  public bool IsCompleted => JobHandle.IsCompleted;

  internal JobHandle JobHandle { get; set; }

  public WorldPathRequest WorldPathRequest { get; private set; }

  internal WorldPathData PathData => pathData;

  public WorldPath GetPath()
  {
    Assert.IsTrue(UnityThread.IsInMainThread);
    JobHandle.Complete();
    if (!pathData.path.IsCreated)
    {
      Log.Error("Claiming path after path data was destroyed.");
      return WorldPath.NotFound;
    }
    // NativeFixedList has both Length and Count, representing the number of buffers held + the
    // size of each buffer respectively. Using ^1 it's not clear which the compiler would choose,
    // and Length - 1 could crash.
    // ReSharper disable once UseIndexFromEndExpression
    if (pathData.path.Count == 0 || pathData.path[pathData.path.Count - 1] != WorldPathRequest.from.tileId)
    {
      Log.Error($"Unable to find path from {WorldPathRequest.from} to {WorldPathRequest.to}.");
      return WorldPath.NotFound;
    }
    WorldPath path = Find.WorldPathPool.GetEmptyWorldPath();
    Populate(path, WorldPathRequest.to, in pathData);
    return path;
  }

  private static void Populate(WorldPath path, PlanetTile dest, in WorldPathData pathData)
  {
    for (int i = 0; i < pathData.path.Count; i++)
    {
      int tile = pathData.path[i];
      path.AddNodeAtStart(new PlanetTile(tile, dest.Layer));
    }
    path.SetupFound(pathData.gCosts[dest], dest.Layer);
  }

  public void Cancel()
  {
    // Jobs cannot be canceled, the best we can do is complete and dispose
    JobHandle.Complete();
    Dispose();
  }

  public void Dispose()
  {
    if (disposed)
      return;

    JobHandle.Complete();
    disposed = true;

    if (dataPool != null)
    {
      pathData.Reset();
      dataPool.Return(pathData);
    }
    else
    {
      pathData.Dispose();
    }
    OnPathDataReleased?.Invoke(this);
    pathData = default;
  }
}
