using CoreLib.Performance;
using DevTools.Testing;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing, TestCategoryNames.Multithreading)]
[TestDescription("Activation scopes restore the dedicated threads they enable.")]
internal sealed class Test_ThreadEnabler : ThreadScopeTestFixture
{
  [Test]
  [TestDescription("The map constructor resumes the specified worker until disposal.")]
  private void ResumesSpecifiedMap()
  {
    GetWorker(TestMap, out DedicatedThread worker);
    worker.Suspend();

    using (new ThreadEnabler(TestMap))
    {
      Expect.IsFalse(worker.IsSuspended);
    }

    Expect.IsTrue(worker.IsSuspended);
  }

  [Test]
  [TestDescription("The parameterless constructor resumes the workers on both loaded maps until disposal.")]
  private void ResumesAllMaps()
  {
    GetWorker(TestMap, out DedicatedThread firstWorker);
    Map secondMap = GenerateSecondMap();
    GetWorker(secondMap, out DedicatedThread secondWorker);
    Assert.AreNotEqual(firstWorker, secondWorker);
    firstWorker.Suspend();
    secondWorker.Suspend();

    using (new ThreadEnabler())
    {
      Expect.IsFalse(firstWorker.IsSuspended);
      Expect.IsFalse(secondWorker.IsSuspended);
    }

    Expect.IsTrue(firstWorker.IsSuspended);
    Expect.IsTrue(secondWorker.IsSuspended);
  }
}
