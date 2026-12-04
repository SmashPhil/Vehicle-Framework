using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using JetBrains.Annotations;

namespace CoreLib.Performance;

/// <summary>
/// Background worker that executes queued actions on a dedicated thread.
/// </summary>
[PublicAPI]
public class DedicatedThread
{
  internal readonly Thread thread;

  /// <summary>
  /// DedicatedThread Identifier tracked by <see cref="ThreadManager"/>.
  /// </summary>
  public readonly int id;

  /// <summary>
  /// Ownership type of the thread.
  /// </summary>
  public readonly ThreadType type;

  private volatile bool shouldTerminate;
  private readonly ManualResetEventSlim workHandle;
  private readonly ManualResetEventSlim suspendHandle;
  private readonly ConcurrentQueue<AsyncAction> queue;

  private readonly object syncObject = new();

  internal DedicatedThread(int id, ThreadType type)
  {
    this.id = id;
    this.type = type;

    workHandle = new ManualResetEventSlim(false);
    suspendHandle = new ManualResetEventSlim(false);
    queue = [];
    thread = new Thread(Execute)
    {
      IsBackground = true,
      Priority = ThreadPriority.BelowNormal,
    };
    State = ThreadState.Running;
    thread.Start();
  }

  /// <summary>
  /// Number of actions currently in the queue.
  /// </summary>
  public int QueueCount => queue.Count;

  /// <summary>
  /// Thread has been suspended and action queue is empty.
  /// </summary>
  public bool IsSuspended => State is ThreadState.Suspended;

  /// <summary>
  /// Thread has been terminated.
  /// </summary>
  public bool IsTerminated => State is ThreadState.Terminated;

  /// <summary>
  /// Thread has been signaled to terminate.
  /// </summary>
  /// <returns>
  /// <see langword="true"/> if thread state is <see cref="ThreadState.Terminated"/> or if either
  /// <see cref="Stop"/> or <see cref="StopImmediately"/> have been invoked.
  /// </returns>
  public bool IsTerminating => shouldTerminate && !IsTerminated;

  /// <summary>
  /// Wait handle is currently unset and thread is waiting for work.
  /// </summary>
  public bool IsBlocked => !workHandle.IsSet;

  /// <summary>
  /// State of the thread worker. <b>Not equivalent to <see cref="System.Threading.ThreadState"/></b>
  /// </summary>
  public ThreadState State { get; private set; }

  /// <summary>
  /// Suspends new actions from being enqueued and blocks after all remaining actions are executed.
  /// </summary>
  /// <remarks>
  /// Execution of the calling thread will be blocked until the action queue is empty.
  /// </remarks>
  /// <exception cref="InvalidOperationException">Attempting to suspend the thread from inside the thread.</exception>
  public void Suspend()
  {
    if (Environment.CurrentManagedThreadId == thread.ManagedThreadId)
      throw new InvalidOperationException("Attempting to suspend thread from inside the thread.");

    lock (syncObject)
    {
      // Suspending is lower priority than everything else including terminating.
      if (State is not ThreadState.Running || shouldTerminate)
        return;

      // Suspending empties the queue before entering a suspended state, however we still have this
      // intermediate state where we can't accept new actions yet the thread is not fully suspended.
      suspendHandle.Reset();
      State = ThreadState.Suspending;
      UnpauseConsumer();
      WaitIfSuspending();
    }
  }

  /// <summary>
  /// Resume execution of the thread and reenable enqueueing actions.
  /// </summary>
  /// <exception cref="InvalidOperationException">Attempting to unsuspend the thread when it is not currently suspended.</exception>
  public void Unsuspend()
  {
    lock (syncObject)
    {
      switch (State)
      {
        case ThreadState.Running:
          return;
        case ThreadState.Suspending:
          throw new InvalidOperationException(
            "Unsuspending a thread which is still spinning up to suspend.");
        case not ThreadState.Suspended:
          throw new InvalidOperationException("Unsuspending a thread which was not suspended.");
      }

      State = ThreadState.Running;
      UnpauseConsumer();
    }
  }

  /// <summary>
  /// Wait for the thread to transition from <see cref="ThreadState.Suspending"/> to <see cref="ThreadState.Suspended"/>,
  /// a gap which can exist while it waits for in-progress work to finish before exiting the work queue and setting
  /// <see cref="State"/> to <see cref="ThreadState.Suspended"/>.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// Attempting to wait for suspension from inside the terminating thread.
  /// </exception>
  public void WaitIfSuspending()
  {
    if (Environment.CurrentManagedThreadId == thread.ManagedThreadId)
      throw new InvalidOperationException("The dedicated thread cannot wait for its own suspension.");

    lock (syncObject)
    {
      if (State != ThreadState.Suspending && State != ThreadState.Suspended)
        return;

      suspendHandle.Wait();
    }
  }

  /// <summary>
  /// Wait for the thread to exit if termination has been requested.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// Attempting to wait for termination from inside the terminating thread.
  /// </exception>
  public void WaitIfTerminating()
  {
    if (Environment.CurrentManagedThreadId == thread.ManagedThreadId)
      throw new InvalidOperationException("Attempting to wait for thread termination from inside the thread.");

    if (!shouldTerminate && !IsTerminated)
      return;

    thread.Join();
  }

  /// <summary>
  /// For Debugging purposes only. Allows reading of action queue with moment-in-time snapshot.
  /// </summary>
  internal void Snapshot(List<AsyncAction> items)
  {
    items.AddRange(queue);
  }

  /// <summary>
  /// Enqueue action to queue for execution and unblock the thread worker.
  /// </summary>
  public void Enqueue(AsyncAction action)
  {
    if (State is ThreadState.Suspending or ThreadState.Suspended)
    {
      throw new InvalidOperationException(
        $"Thread {id} has been enqueued an item while suspended. It will not execute.");
    }

    if (IsTerminating || IsTerminated)
      throw new InvalidOperationException("Trying to enqueue work item when thread has already been stopped.");

    queue.Enqueue(action);
    UnpauseConsumer();
  }

  /// <summary>
  /// Enqueue item to action queue without unblocking thread worker.
  /// </summary>
  /// <remarks>Should not be used outside of debugging contexts.</remarks>
  internal void EnqueueSilently(AsyncAction action)
  {
    queue.Enqueue(action);
  }

  private void UnpauseConsumer()
  {
    if (State is not ThreadState.Terminated)
    {
      workHandle.Set();
    }
  }

  /// <summary>
  /// Thread will finish executing the rest of the queue and then terminate
  /// </summary>
  public void Stop()
  {
    lock (syncObject)
    {
      WaitIfSuspending();
      shouldTerminate = true;
      // Unblock consumer so we can exit the loop and terminate
      UnpauseConsumer();
    }
  }

  /// <summary>
  /// Stops thread execution as soon as possible, discarding any remaining queued actions
  /// </summary>
  public void StopImmediately()
  {
    lock (syncObject)
    {
      if (State is ThreadState.Terminated)
        return;

      WaitIfSuspending();
      State = ThreadState.Stopping;
      shouldTerminate = true;
      // Unblock consumer so we can exit the loop and terminate
      UnpauseConsumer();
    }
  }

  private void Execute()
  {
    try
    {
      do
      {
        workHandle.Wait();
        workHandle.Reset();

        ProcessWorkQueue();

        if (State is ThreadState.Suspending)
        {
          State = ThreadState.Suspended;
          suspendHandle.Set();
        }
      } while (!shouldTerminate);

      // Process work one last time before exiting to catch any stray work items between requested
      // stop and loop exit. An enqueued work item right as the loop exits can get stuck pending.
      ProcessWorkQueue();
    }
    catch (Exception ex)
    {
      Logger.Error($"Exception thrown from thread={thread.ManagedThreadId}.\n{ex}");
    }
    finally
    {
      State = ThreadState.Terminated;
      suspendHandle.Set();
      lock (syncObject)
      {
        workHandle.Dispose();
        suspendHandle.Dispose();
      }
    }
  }

  private void ProcessWorkQueue()
  {
    while (State is not ThreadState.Stopping && queue.TryDequeue(out AsyncAction asyncAction))
    {
      try
      {
        if (asyncAction.IsValid)
          asyncAction.Invoke();
      }
      catch (Exception ex)
      {
        Logger.Error($"Exception thrown while executing {asyncAction} on DedicatedThread " +
                     $"#{id:D3}.\nException={ex}");
        asyncAction.ExceptionThrown(ex);
      }
      finally
      {
        asyncAction.ReturnToPool();
      }
    }
  }

  /// <summary>
  /// Ownership types for a dedicated thread.
  /// </summary>
  public enum ThreadType
  {
    /// <summary>
    /// Thread with a single owner.
    /// </summary>
    Single,

    /// <summary>
    /// Thread that can be shared by multiple owners.
    /// </summary>
    Shared
  }

  /// <summary>
  /// Execution states of the thread worker.
  /// </summary>
  public enum ThreadState
  {
    /// <summary>
    /// Thread worker has yet to enter its execution loop.
    /// </summary>
    Uninitialized,

    /// <summary>
    /// Thread worker accepts and processes queued actions.
    /// </summary>
    Running,

    /// <summary>
    /// Thread worker is finishing queued actions before suspending.
    /// </summary>
    Suspending,

    /// <summary>
    /// Thread worker is suspended and the action queue is empty.
    /// </summary>
    Suspended,

    /// <summary>
    /// Immediate stop has been requested and the worker will skip remaining queued actions.
    /// </summary>
    Stopping,

    /// <summary>
    /// Thread worker has finished processing and is disposing or has disposed its wait handles.
    /// </summary>
    Terminated
  }
}
