using System;
using System.Collections.Generic;
using JetBrains.Annotations;
using SmashTools;
using SmashTools.Performance;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles;

/// <summary>
/// Dispose pattern for unsuspending dedicated thread activity on VehicleMapping components.
/// </summary>
[PublicAPI]
public sealed class ThreadEnabler : IDisposable
{
  // True = thread was active before disabling
  private readonly Dictionary<Map, bool> threadStates = [];

  public ThreadEnabler()
  {
    // Need to enable from main thread, Find.Maps is not thread safe
    Assert.IsTrue(LongEventUtils.InMainOrEventThread);

    foreach (Map map in Find.Maps)
    {
      UnsuspendFor(map);
    }
  }

  public ThreadEnabler(Map map)
  {
    Assert.IsTrue(LongEventUtils.InMainOrEventThread);
    UnsuspendFor(map);
  }

  private void UnsuspendFor(Map map)
  {
    VehiclePathingSystem mapping = map.GetCachedMapComponent<VehiclePathingSystem>();
    if (mapping.ThreadAlive)
    {
      threadStates[map] = !mapping.dedicatedThread.IsSuspended;
      mapping.dedicatedThread.Unsuspend();
    }
  }

  public void Dispose()
  {
    // Need to dispose from main thread, Find.Maps is not thread safe
    Assert.IsTrue(LongEventUtils.InMainOrEventThread);

    foreach ((Map map, bool wasActive) in threadStates)
    {
      VehiclePathingSystem mapping = map.GetCachedMapComponent<VehiclePathingSystem>();
      if (mapping.ThreadAlive && !wasActive)
      {
        mapping.dedicatedThread.Suspend();
      }
    }
  }
}