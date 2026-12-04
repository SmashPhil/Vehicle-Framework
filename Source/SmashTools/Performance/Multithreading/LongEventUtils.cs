using System;
using System.Threading;
using CoreLib.Performance;
using HarmonyLib;
using JetBrains.Annotations;
using Verse;

namespace SmashTools.Performance;

/// <summary>
/// Provides thread checks for <see cref="LongEventHandler"/>.
/// </summary>
[PublicAPI]
public static class LongEventUtils
{
  private static readonly AccessTools.FieldRef<object, Thread> EventThreadFieldRef;

  static LongEventUtils()
  {
    EventThreadFieldRef =
      AccessTools.FieldRefAccess<Thread>(typeof(LongEventHandler), "eventThread");
  }

  /// <summary>
  /// Gets whether the current thread is the main thread or the long-event thread.
  /// </summary>
  public static bool InMainOrEventThread
  {
    get
    {
      if (UnityThread.IsInMainThread)
        return true;

      Thread eventThread = EventThreadFieldRef.Invoke();
      return eventThread != null &&
             Environment.CurrentManagedThreadId == eventThread.ManagedThreadId;
    }
  }
}
