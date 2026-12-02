using CoreLib.Jobs;
using DevTools.Testing;
using Unity.Collections;
using UnityEngine.Assertions;

namespace CoreLib.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Collections, TestCategoryNames.Multithreading)]
[TestDescription("Disposes a native array from a Unity job.")]
internal class Test_NativeArrayDisposeJob
{
  [TestCase(0)]
  [TestCase(1)]
  public void ExecuteDisposesArray(int length)
  {
    NativeArrayDisposeJob<int> job = new()
    {
      data = new NativeArray<int>(length, Allocator.TempJob)
    };
    try
    {
      job.Execute();
      Assert.IsFalse(job.data.IsCreated);
    }
    finally
    {
      if (job.data.IsCreated)
        job.data.Dispose();
    }
  }

  [Test]
  public void ExecuteWithDefaultArray()
  {
    NativeArrayDisposeJob<int> job = new() { data = default };
    Expect.DoesNotThrow(job.Execute);
  }

  [Test]
  public void ExecuteWithDisposedArray()
  {
    NativeArrayDisposeJob<int> job = new()
    {
      data = new NativeArray<int>(1, Allocator.TempJob)
    };
    job.data.Dispose();
    Expect.DoesNotThrow(job.Execute);
  }
}
