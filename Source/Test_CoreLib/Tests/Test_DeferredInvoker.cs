using System;
using System.Collections;
using DevTools.Testing;

namespace CoreLib.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Utils)]
[TestDescription("Defers an action until its condition is met or its timeout expires.")]
internal class Test_DeferredInvoker
{
  private const int TimeoutMs = 100;

  [Test]
  [TestDescription("The constructor rejects a null action.")]
  private void RejectNullAction()
  {
    Expect.Throws<ArgumentNullException>(() =>
      _ = new DeferredInvoker(null, static () => true, new DeferredInvoker.Settings()));
  }

  [Test]
  [TestDescription("The constructor rejects a null condition.")]
  private void RejectNullCondition()
  {
    Expect.Throws<ArgumentNullException>(() =>
      _ = new DeferredInvoker(static () => { }, null, new DeferredInvoker.Settings()));
  }

  [Test]
  [TestDescription("The initial time remaining is the configured timeout in seconds.")]
  private void InitialTimeRemaining()
  {
    DeferredInvoker invoker = new(static () => { }, static () => false,
      new DeferredInvoker.Settings { timeoutMs = TimeoutMs });

    Expect.AreApproximatelyEqual(expected: TimeoutMs / 1000f, invoker.TimeRemaining);
    invoker.Cancel();
  }

  [Test]
  [TestDescription("The action stays pending while the condition is false.")]
  private IEnumerator WaitForCondition()
  {
    bool invoked = false;
    DeferredInvoker invoker = new(() => invoked = true, static () => false,
      new DeferredInvoker.Settings { timeoutMs = TimeoutMs });

    yield return null;

    Expect.IsFalse(invoked);
    invoker.Cancel();
  }

  [Test]
  [TestDescription("A pending action runs when the condition becomes true.")]
  private IEnumerator InvokeWhenConditionBecomesTrue()
  {
    bool ready = false;
    bool invoked = false;
    // ReSharper disable once AccessToModifiedClosure
    _ = new DeferredInvoker(() => invoked = true, () => ready,
      new DeferredInvoker.Settings { timeoutMs = TimeoutMs });
    yield return null;

    ready = true;
    yield return null;

    Expect.IsTrue(invoked);
  }

  [Test]
  [TestDescription("The action runs once when the condition stays true across updates.")]
  private IEnumerator InvokeOnce()
  {
    int invocationCount = 0;
    _ = new DeferredInvoker(() => invocationCount++, static () => true,
      new DeferredInvoker.Settings { timeoutMs = TimeoutMs });

    yield return null;
    yield return null;

    Expect.AreEqual(expected: 1, invocationCount);
  }

  [Test]
  [TestDescription("Expiry invokes the action when invocation on expiry is enabled.")]
  private IEnumerator InvokeOnExpiry()
  {
    bool invoked = false;
    _ = new DeferredInvoker(() => invoked = true, static () => false,
      new DeferredInvoker.Settings { timeoutMs = 0, invokeOnExpiry = true });

    yield return null;

    Expect.IsTrue(invoked);
  }

  [Test]
  [TestDescription("Expiry skips the action when invocation on expiry is disabled.")]
  private IEnumerator SkipOnExpiry()
  {
    bool invoked = false;
    _ = new DeferredInvoker(() => invoked = true, static () => false,
      new DeferredInvoker.Settings { timeoutMs = 0 });

    yield return null;

    Expect.IsFalse(invoked);
  }

  [Test]
  [TestDescription("Cancelling a pending action prevents it from running on the next update.")]
  private IEnumerator CancelPendingAction()
  {
    bool invoked = false;
    DeferredInvoker invoker = new(() => invoked = true, static () => true,
      new DeferredInvoker.Settings { timeoutMs = TimeoutMs });

    invoker.Cancel();
    yield return null;

    Expect.IsFalse(invoked);
  }

  [Test]
  [TestDescription("Cancelling the invoker clears its remaining time.")]
  private void CancelClearsTimeRemaining()
  {
    DeferredInvoker invoker = new(static () => { }, static () => false,
      new DeferredInvoker.Settings { timeoutMs = TimeoutMs });

    invoker.Cancel();

    Expect.AreApproximatelyEqual(expected: 0f, invoker.TimeRemaining);
  }
}
