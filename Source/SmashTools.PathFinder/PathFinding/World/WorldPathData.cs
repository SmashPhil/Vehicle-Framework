using System;
using CoreLib;
using CoreLib.Collections;
using Unity.Collections;

namespace SmashTools.PathFinder.World;

internal struct WorldPathData : IDisposable
{
  public NativeFixedList<int> path;
  public NativeMinHeap frontier;

  public NativeArray<float> gCosts;
  public NativeArray<int> parents;
  public NativeArray<int> heading;

  public NativeArray<ushort> visited;

  public ushort openStatus;
  public ushort closeStatus;

  public WorldPathData(int tileCount, Allocator allocator)
  {
    path = new NativeFixedList<int>(tileCount, allocator);
    frontier = new NativeMinHeap(tileCount, allocator);
    gCosts = new NativeArray<float>(tileCount, allocator);
    parents = new NativeArray<int>(tileCount, allocator);
    heading = new NativeArray<int>(tileCount, allocator);
    visited = new NativeArray<ushort>(tileCount, allocator);

    openStatus = 0;
    closeStatus = 0;

    ResetStatus();
  }

  public readonly Status NodeStatus(int index)
  {
    ushort status = visited[index];
    if (status == closeStatus)
      return Status.Closed;

    return status == openStatus ? Status.Open : Status.Stale;
  }

  public void SetNodeStatus(int index, Status status)
  {
    visited[index] = status switch
    {
      Status.Open => openStatus,
      Status.Closed => closeStatus,
      Status.Stale => throw new InvalidOperationException("Invalid status value."),
      _ => throw new NotImplementedException(nameof(Status))
    };
  }

  public void Reset()
  {
    path.Clear();
    frontier.Clear();

    // Bump generation
    if (closeStatus == ushort.MaxValue - 1)
    {
      NativeUtils.MemClear(gCosts);
      NativeUtils.MemClear(heading);
      NativeUtils.MemClear(parents);
      NativeUtils.MemClear(visited);
      ResetStatus();
    }
    else
    {
      openStatus += 2;
      closeStatus += 2;
    }
  }

  private void ResetStatus()
  {
    openStatus = 1;
    closeStatus = 2;
  }

  public void Dispose()
  {
    path.Dispose();
    frontier.Dispose();
    gCosts.Dispose();
    heading.Dispose();
    parents.Dispose();
    visited.Dispose();
  }

  public enum Status
  {
    Stale,
    Open,
    Closed
  }
}
