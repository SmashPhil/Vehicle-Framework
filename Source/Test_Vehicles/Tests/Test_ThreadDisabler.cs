using CoreLib.Performance;
using DevTools.Testing;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.Multithreading)]
[TestDescription("Suspension scopes restore the dedicated threads they disable.")]
internal sealed class Test_ThreadDisabler : ThreadScopeTestFixture
{
  [Test]
  [TestDescription("The map constructor suspends the specified worker until disposal.")]
  private void SuspendsSpecifiedMap()
  {
    GetWorker(TestMap, out DedicatedThread worker);
    worker.Unsuspend();

    using (new ThreadDisabler(TestMap))
    {
      Expect.IsTrue(worker.IsSuspended);
    }

    Expect.IsFalse(worker.IsSuspended);
  }

  [Test]
  [TestDescription("The parameterless constructor suspends the workers on both loaded maps until disposal.")]
  private void SuspendsAllMaps()
  {
    GetWorker(TestMap, out DedicatedThread firstWorker);
    Map secondMap = GenerateSecondMap();
    GetWorker(secondMap, out DedicatedThread secondWorker);
    Assert.AreNotEqual(firstWorker, secondWorker);
    firstWorker.Unsuspend();
    secondWorker.Unsuspend();

    using (new ThreadDisabler())
    {
      Expect.IsTrue(firstWorker.IsSuspended);
      Expect.IsTrue(secondWorker.IsSuspended);
    }

    Expect.IsFalse(firstWorker.IsSuspended);
    Expect.IsFalse(secondWorker.IsSuspended);
  }
}
