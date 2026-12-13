using System;
using System.Collections.Generic;
using CoreLib.Jobs;
using DevTools.Testing;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine.Assertions;

namespace SmashTools.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Utils)]
[TestDescription("Utility functions related to JobHandle including combining dependencies and reading handle ids.")]
internal sealed class Test_JobHandleUtils
{
  [Test]
  [TestDescription("Completing the handle combined from a list completes both jobs.")]
  private void CombineListCompletesBothJobs()
  {
    AssertCombinedCompletesBoth((first, second) =>
      JobHandleUtils.CombineDependencies(new List<JobHandle> { first, second }));
  }

  [Test]
  [TestDescription("Completing the handle combined from a span of handles completes both jobs.")]
  private void CombineHandleSpanCompletesBothJobs()
  {
    AssertCombinedCompletesBoth((first, second) =>
    {
      ReadOnlySpan<JobHandle> handles = [first, second];
      return JobHandleUtils.CombineDependencies(handles);
    });
  }

  [Test]
  [TestDescription("Completing the handle combined from a span of job IDs completes both jobs.")]
  private void CombineIdSpanCompletesBothJobs()
  {
    AssertCombinedCompletesBoth((first, second) =>
      JobHandleUtils.CombineDependencies([first.GetId(), second.GetId()]));
  }

  [Test]
  [TestDescription("Combining an empty list returns the default handle.")]
  private void CombineEmptyListReturnsDefaultHandle()
  {
    Assert.AreEqual(default, JobHandleUtils.CombineDependencies(new List<JobHandle>()));
  }

  [Test]
  [TestDescription("Combining an empty span of handles returns the default handle.")]
  private void CombineEmptyHandleSpanReturnsDefaultHandle()
  {
    Assert.AreEqual(default, JobHandleUtils.CombineDependencies(ReadOnlySpan<JobHandle>.Empty));
  }

  [Test]
  [TestDescription("Combining an empty span of job IDs returns the default handle.")]
  private void CombineEmptyIdSpanReturnsDefaultHandle()
  {
    Assert.AreEqual(default, JobHandleUtils.CombineDependencies(ReadOnlySpan<int>.Empty));
  }

  [Test]
  [TestDescription("GetId returns zero for the default handle and distinct IDs for two scheduled jobs.")]
  private void GetIdDistinguishesScheduledJobs()
  {
    using NativeArray<int> firstResult = new(1, Allocator.TempJob);
    using NativeArray<int> secondResult = new(1, Allocator.TempJob);
    JobHandle first = new WriteResultJob { result = firstResult, value = 1 }.Schedule();
    JobHandle second = default;
    try
    {
      second = new WriteResultJob { result = secondResult, value = 2 }.Schedule();

      Assert.AreEqual(0, default(JobHandle).GetId());
      Assert.IsTrue(first.GetId() != 0);
      Assert.IsTrue(second.GetId() != 0);
      Assert.IsTrue(first.GetId() != second.GetId());
    }
    finally
    {
      first.Complete();
      second.Complete();
    }
  }

  private static void AssertCombinedCompletesBoth(Func<JobHandle, JobHandle, JobHandle> combine)
  {
    using NativeArray<int> firstResult = new(1, Allocator.TempJob);
    using NativeArray<int> secondResult = new(1, Allocator.TempJob);
    JobHandle first = new WriteResultJob { result = firstResult, value = 1 }.Schedule();
    JobHandle second = default;
    try
    {
      second = new WriteResultJob { result = secondResult, value = 2 }.Schedule();

      JobHandle combined = combine(first, second);
      Assert.IsTrue(combined.GetId() != 0);
      Assert.IsTrue(combined.GetId() != first.GetId());
      Assert.IsTrue(combined.GetId() != second.GetId());
      combined.Complete();

      Assert.IsTrue(first.IsCompleted);
      Assert.IsTrue(second.IsCompleted);
      Assert.AreEqual(1, firstResult[0]);
      Assert.AreEqual(2, secondResult[0]);
    }
    finally
    {
      first.Complete();
      second.Complete();
    }
  }

  private struct WriteResultJob : IJob
  {
    public NativeArray<int> result;
    public int value;

    public void Execute()
    {
      result[0] = value;
    }
  }
}
