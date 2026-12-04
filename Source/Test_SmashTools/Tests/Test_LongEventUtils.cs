using System;
using System.Collections;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CoreLib;
using CoreLib.Performance;
using DevTools.Testing;
using HarmonyLib;
using SmashTools.Performance;
using UnityEngine.Assertions;
using Verse;

namespace SmashTools.Tests;

[TestFixture(TestType.MainMenu)]
[TestDescription("Identifies the main thread and the long-event thread.")]
[TestCategory(TestCategoryNames.Utils)]
internal class Test_LongEventUtils
{
  private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

  [Test]
  private void InMainThread()
  {
    Assert.IsTrue(UnityThread.IsInMainThread);
    Assert.IsTrue(LongEventUtils.InMainOrEventThread);
  }

  [Test]
  private IEnumerator InLongEventThread()
  {
    Assert.IsTrue(UnityThread.IsInMainThread);
    TaskCompletionSource<(bool IsMainThread, bool InMainOrEventThread)> completion = new();
    LongEventHandler.QueueLongEvent(() =>
    {
      try
      {
        completion.SetResult((UnityThread.IsInMainThread, LongEventUtils.InMainOrEventThread));
      }
      catch (Exception ex)
      {
        completion.SetException(ex);
      }
    }, "Testing long-event thread", true, null);

    Stopwatch stopwatch = Stopwatch.StartNew();
    while ((!completion.Task.IsCompleted || LongEventHandler.AnyEventNowOrWaiting) &&
           stopwatch.Elapsed < Timeout)
    {
      yield return null;
    }

    Assert.IsTrue(completion.Task.IsCompleted && !LongEventHandler.AnyEventNowOrWaiting,
      "The long event did not finish before the timeout.");
    var result = completion.Task.GetAwaiter().GetResult();
    Assert.IsFalse(result.IsMainThread);
    Assert.IsTrue(result.InMainOrEventThread);
  }

  [Test]
  private void InOtherThread()
  {
    Assert.IsTrue(UnityThread.IsInMainThread);
    Assert.IsFalse(LongEventHandler.AnyEventNowOrWaiting);
    ref Thread eventThread = ref AccessTools.FieldRefAccess<Thread>(
      typeof(LongEventHandler), "eventThread").Invoke();
    // Exercise the null-field case regardless of earlier long events.
    using ScopedRollback<Thread> rollback = new(ref eventThread, value: null);

    Task<bool> result = Task.Run(() => LongEventUtils.InMainOrEventThread);
    Assert.IsTrue(result.Wait(Timeout), "The worker did not finish before the timeout.");
    Assert.IsFalse(result.Result);
  }
}