using System;
using System.Threading;
using System.Threading.Tasks;
using CoreLib.Performance;
using DevTools.Testing;
using UnityEngine.Assertions;

namespace CoreLib.Tests;

[TestFixture(TestType.MainMenu)]
[TestDescription(
  "DedicatedThread execution, wait handles, and validation for no polling-like behavior.")]
internal class Test_DedicatedThread
{
  private const int ThreadJoinTimeout = 5000;
  private const int WaitTime = 1000;
  private const int ItemWorkMs = WaitTime / 10;

  private DedicatedThread dedicatedThread;
  private ManualResetEventSlim resetEvent;

  [SetUp]
  private void CreateThread()
  {
    dedicatedThread = ThreadManager.CreateNew();
    resetEvent = new ManualResetEventSlim(false);
  }

  [TearDown]
  private void DisposeThread()
  {
    if (dedicatedThread != null && ThreadManager.GetThread(dedicatedThread.id) == dedicatedThread)
    {
      ThreadManager.ReleaseAndJoin(dedicatedThread);
    }
    dedicatedThread = null;
    resetEvent?.Dispose();
    resetEvent = null;
  }

  [Test]
  private void Dispatcher()
  {
    // No signal should be received, it should've already entered a blocked state while waiting 
    // for an item to enqueue.
    Assert.IsTrue(dedicatedThread.IsBlocked);

    // NOTE - Yes this may seem a little dubious, but we're using the wait handle to run this test
    // synchronously specifically so we can verify that this thread is processing items correctly.
    // That means signaling the thread to resume execution, but then wait for us to finish testing.
    AsyncLongOperationAction pollingOp = AsyncPool<AsyncLongOperationAction>.Get();
    pollingOp.OnValidate += () => !resetEvent.WaitHandle.SafeWaitHandle.IsClosed;
    pollingOp.OnInvoke += () => SleepThread(ItemWorkMs, resetEvent: resetEvent);
    dedicatedThread.Enqueue(pollingOp);

    Expect.IsTrue(resetEvent.Wait(TimeSpan.FromMilliseconds(WaitTime)),
      "Wait handle expired before thread could unblock.");
    resetEvent.Reset();

    Assert.AreEqual(dedicatedThread.QueueCount, 0);
    Expect.IsTrue(dedicatedThread.IsBlocked);
  }

  [Test]
  private void Suspend()
  {
    // Suspend will finish executing queue and block new items from being enqueued whilst still
    // keeping the thread alive for future work after being unsuspended.
    EnqueueWorkItems(dedicatedThread, resetEvent);
    Assert.IsTrue(dedicatedThread.QueueCount > 0);
    Assert.IsTrue(dedicatedThread.IsBlocked);
    dedicatedThread.Suspend();
    Expect.AreEqual(dedicatedThread.QueueCount, 0);
    Assert.IsTrue(dedicatedThread.IsBlocked);
    Assert.IsTrue(dedicatedThread.IsSuspended);
    Expect.Throws<InvalidOperationException>(() => dedicatedThread.Enqueue(null));
    dedicatedThread.Unsuspend();
    Assert.IsTrue(SpinWait.SpinUntil(() => dedicatedThread.IsBlocked, WaitTime),
      "Thread did not become idle after unsuspending.");

    Expect.AreEqual(dedicatedThread.QueueCount, 0);
    Assert.IsFalse(dedicatedThread.IsSuspended);
    // Does nothing since we've already unsuspended the thread.
    dedicatedThread.Unsuspend();
    ThreadManager.ReleaseAndJoin(dedicatedThread);
    Assert.IsTrue(dedicatedThread.IsTerminated);
    Expect.Throws<InvalidOperationException>(dedicatedThread.Unsuspend);
  }

  [Test]
  private void WaitIfSuspending()
  {
    Task suspension = null;
    VerifyWaitForTransition(() =>
    {
      suspension = Task.Run(dedicatedThread.Suspend);
      Assert.IsTrue(SpinWait.SpinUntil(
        () => dedicatedThread.State == DedicatedThread.ThreadState.Suspending, WaitTime),
        "Thread did not start suspending.");
    }, dedicatedThread.WaitIfSuspending, DedicatedThread.ThreadState.Suspended);

    Assert.IsTrue(suspension.Wait(ThreadJoinTimeout), "Suspend did not return.");
    Expect.IsTrue(Task.Run(dedicatedThread.WaitIfSuspending).Wait(WaitTime),
      "Wait should return when the thread is already suspended.");
    dedicatedThread.Unsuspend();
  }

  [Test]
  private void WaitIfTerminating()
  {
    VerifyWaitForTransition(dedicatedThread.Stop, dedicatedThread.WaitIfTerminating,
      DedicatedThread.ThreadState.Terminated);

    Expect.IsFalse(dedicatedThread.thread.IsAlive, "Wait should join the dedicated thread.");
    Expect.IsTrue(Task.Run(dedicatedThread.WaitIfTerminating).Wait(WaitTime),
      "Wait should return when the thread is already terminated.");
  }

  [Test, ExecutionPriority(Priority.BelowNormal)]
  private void StopGracefully()
  {
    // Should never start suspended or work will never be dispatched
    Assert.IsFalse(dedicatedThread.IsSuspended);
    EnqueueWorkItems(dedicatedThread, resetEvent: resetEvent);
    Expect.IsTrue(dedicatedThread.QueueCount > 0);
    Assert.IsTrue(dedicatedThread.IsBlocked);

    // Stop will send an event to the wait handle to resume so that it may exit
    dedicatedThread.Stop();
    // Allow WaitTime limit for each item in queue, but it should take nowhere near this long.
    Expect.IsTrue(dedicatedThread.thread.Join(TimeSpan.FromMilliseconds(ThreadJoinTimeout)),
      "WaitHandle Stop Gracefully");
    resetEvent.Reset();

    Expect.AreEqual(dedicatedThread.QueueCount, 0, "Stop Gracefully Queue Empty");
    Expect.IsTrue(dedicatedThread.IsTerminated, "Stop Gracefully Terminated");
  }

  [Test, ExecutionPriority(Priority.Last)]
  private void StopImmediately()
  {
    Assert.IsNotNull(dedicatedThread);
    EnqueueWorkItems(dedicatedThread, resetEvent: resetEvent);
    Expect.IsTrue(dedicatedThread.QueueCount > 0);
    Assert.IsTrue(dedicatedThread.IsBlocked);

    // Stop will send an event to the wait handle to resume so that it may exit
    dedicatedThread.StopImmediately();
    Expect.IsTrue(dedicatedThread.thread.Join(TimeSpan.FromMilliseconds(ThreadJoinTimeout)),
      "WaitHandle Stop Immediately");
    resetEvent.Reset();

    Expect.IsTrue(dedicatedThread.QueueCount > 0, "Stop Immediately Queue Not Empty");
    Expect.IsTrue(dedicatedThread.IsTerminated, "Stop Immediately Terminated");
  }

  [Test]
  private void ReleaseAll()
  {
    const int SharedThreadId = 99;

    _ = ThreadManager.CreateNew();
    _ = ThreadManager.GetOrCreateShared(SharedThreadId);
    _ = ThreadManager.GetOrCreateShared(SharedThreadId);
    DedicatedThread suspendedThread = ThreadManager.GetOrCreateShared(SharedThreadId);
    suspendedThread.Suspend();
    Assert.IsTrue(suspendedThread.IsSuspended);

    // Threads have been registered in thread manager.
    Expect.IsFalse(ThreadManager.AllThreadsTerminated, "Threads created.");

    // Validate all threads terminate and Thread::Join wait handles don't time out.
    ThreadManager.ReleaseAll();
    Expect.IsTrue(ThreadManager.AllThreadsTerminated, "Threads terminated.");
  }

  private void VerifyWaitForTransition(Action startTransition, Action waitForTransition,
    DedicatedThread.ThreadState expectedState)
  {
    Assert.IsTrue(Task.Run(waitForTransition).Wait(WaitTime),
      "Wait should return before a transition is requested.");

    TaskCompletionSource<bool> workStarted = new();
    TaskCompletionSource<bool> releaseWork = new();
    AsyncLongOperationAction workOp = AsyncPool<AsyncLongOperationAction>.Get();
    workOp.OnInvoke += () =>
    {
      workStarted.SetResult(true);
      releaseWork.Task.GetAwaiter().GetResult();
    };
    dedicatedThread.Enqueue(workOp);

    Task<DedicatedThread.ThreadState> wait = new(() =>
    {
      waitForTransition();
      return dedicatedThread.State;
    });
    Thread waiter = new(wait.RunSynchronously) { IsBackground = true };
    try
    {
      Assert.IsTrue(workStarted.Task.Wait(WaitTime), "Thread did not start processing work.");
      startTransition();
      waiter.Start();
      // Keep the action in progress until the caller blocks or returns early.
      Expect.IsTrue(SpinWait.SpinUntil(() => !waiter.IsAlive ||
        (waiter.ThreadState & ThreadState.WaitSleepJoin) != 0, WaitTime),
        "Caller did not start waiting for the transition.");
      Expect.IsTrue(waiter.IsAlive, "Wait returned before the action finished.");
    }
    finally
    {
      releaseWork.SetResult(true);
    }

    Assert.IsTrue(waiter.Join(ThreadJoinTimeout), "Wait did not return after the action finished.");
    Expect.AreEqual(expectedState, wait.GetAwaiter().GetResult());
  }

  private static void EnqueueWorkItems(DedicatedThread thread, ManualResetEventSlim resetEvent)
  {
    AsyncLongOperationAction workOp;
    for (int i = 0; i < 3; i++)
    {
      workOp = AsyncPool<AsyncLongOperationAction>.Get();
      workOp.OnInvoke += () => SleepThread(ItemWorkMs);
      thread.EnqueueSilently(workOp);
    }

    // Set wait handle in the last one so we can resume test execution
    workOp = AsyncPool<AsyncLongOperationAction>.Get();
    workOp.OnInvoke += () => SleepThread(ItemWorkMs, resetEvent: resetEvent);
    thread.EnqueueSilently(workOp);
  }

  private static void SleepThread(int waitTime, ManualResetEventSlim resetEvent = null)
  {
    // Simulate work so we can validate that consumer thread has unblocked
    Thread.Sleep(waitTime);
    resetEvent?.Set();
  }
}
