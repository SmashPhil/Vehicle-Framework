using System;
using System.Collections.Generic;
using SmashTools;
using SmashTools.Performance;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles;

/// <summary>
/// Disposable pattern for suspending dedicated thread activity on VehicleMapping components.
/// This does not stop or abort the threads, it only flags the thread as being unavailable
/// so that further actions are executed synchronously rather than getting enqueued to
/// the dedicated thread.
/// </summary>
public sealed class ThreadDisabler : IDisposable
{
  // True = thread was active before disabling
  private readonly Dictionary<Map, bool> threadStates = [];

  public ThreadDisabler()
  {
    Assert.IsTrue(LongEventUtils.InMainOrEventThread);
    foreach (Map map in Find.Maps)
    {
      SuspendFor(map);
    }
  }

  public ThreadDisabler(Map map)
  {
    Assert.IsTrue(LongEventUtils.InMainOrEventThread);
    SuspendFor(map);
  }

  private void SuspendFor(Map map)
  {
    VehiclePathingSystem pathing = map.GetCachedMapComponent<VehiclePathingSystem>();
    if (pathing.ThreadAlive)
    {
      threadStates[map] = !pathing.dedicatedThread.IsSuspended;
      pathing.dedicatedThread.Suspend();
    }
  }

  public void Dispose()
  {
    // Need to dispose from main thread, Find.Maps is not thread safe
    Assert.IsTrue(LongEventUtils.InMainOrEventThread);

    foreach (Map map in Find.Maps)
    {
      VehiclePathingSystem pathing = map.GetCachedMapComponent<VehiclePathingSystem>();
      if (pathing.ThreadAlive && threadStates.TryGetValue(map, out bool wasActive) && wasActive)
      {
        pathing.dedicatedThread.Unsuspend();
      }
    }
  }
}