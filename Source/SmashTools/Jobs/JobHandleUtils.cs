using System;
using System.Collections.Generic;
using HarmonyLib;
using JetBrains.Annotations;
using Unity.Jobs;
using Waylith.Jobs;

namespace CoreLib.Jobs;

[PublicAPI]
public static class JobHandleUtils
{
  private static readonly AccessTools.StructFieldRef<JobHandle, int> jobHandleIdRef;

  static JobHandleUtils()
  {
    jobHandleIdRef = AccessTools.StructFieldRefAccess<JobHandle, int>("_id");
  }

  public static JobHandle CombineDependencies(List<JobHandle> jobs)
  {
    if (jobs is not { Count: > 0 })
      return default;

    Span<int> jobIds = stackalloc int[jobs.Count];
    for (int i = 0; i < jobs.Count; i++)
    {
      JobHandle handle = jobs[i];
      jobIds[i] = jobHandleIdRef.Invoke(ref handle);
    }

    JobHandle newHandle = new();
    jobHandleIdRef.Invoke(ref newHandle) = WaylithJobRuntime.CombineDependencies(jobIds);
    return newHandle;
  }

  public static JobHandle CombineDependencies(ReadOnlySpan<JobHandle> jobs)
  {
    if (jobs is not { Length: > 0 })
      return default;

    Span<int> jobIds = stackalloc int[jobs.Length];
    for (int i = 0; i < jobs.Length; i++)
    {
      JobHandle handle = jobs[i];
      jobIds[i] = jobHandleIdRef.Invoke(ref handle);
    }
    JobHandle newHandle = new();
    jobHandleIdRef.Invoke(ref newHandle) = WaylithJobRuntime.CombineDependencies(jobIds);
    return newHandle;
  }

  public static JobHandle CombineDependencies(ReadOnlySpan<int> jobIds)
  {
    if (jobIds is not { Length: > 0 })
      return default;

    JobHandle newHandle = new();
    jobHandleIdRef.Invoke(ref newHandle) = WaylithJobRuntime.CombineDependencies(jobIds);
    return newHandle;
  }

  public static int GetId(this JobHandle handle)
  {
    return jobHandleIdRef.Invoke(ref handle);
  }
}
