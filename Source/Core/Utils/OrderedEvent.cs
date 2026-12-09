using System;
using System.Collections.Generic;
using CoreLib.Performance;
using JetBrains.Annotations;

namespace CoreLib;

[PublicAPI]
public sealed class OrderedEvent
{
  public const ushort First = ushort.MaxValue;
  public const ushort Last = ushort.MinValue;

  private readonly OrderedHandlers<Action> handlers = new();

  public void Invoke()
  {
    using var snapshot = handlers.Snapshot;
    foreach (var entry in snapshot)
    {
      entry.handler();
    }
  }

  public void InvokeReverse()
  {
    using var snapshot = handlers.Snapshot;
    for (int i = snapshot.Count - 1; i >= 0; i--)
    {
      snapshot.items[i].handler();
    }
  }

  public void Subscribe(Action ev, ushort priority = Last)
  {
    handlers.Subscribe(ev, priority);
  }

  public void Unsubscribe(Action ev)
  {
    handlers.Unsubscribe(ev);
  }

  public void operator +=(Action ev)
  {
    Subscribe(ev);
  }

  public void operator -=(Action ev)
  {
    Unsubscribe(ev);
  }
}

[PublicAPI]
public sealed class OrderedEvent<T> where T : allows ref struct
{
  private readonly OrderedHandlers<Action<T>> handlers = new();

  public void Invoke(T obj)
  {
    using var snapshot = handlers.Snapshot;
    foreach (var entry in snapshot)
    {
      entry.handler(obj);
    }
  }

  public void InvokeReverse(T obj)
  {
    using var snapshot = handlers.Snapshot;
    for (int i = snapshot.Count - 1; i >= 0; i--)
    {
      snapshot.items[i].handler(obj);
    }
  }

  public void Subscribe(Action<T> ev, ushort priority = OrderedEvent.Last)
  {
    handlers.Subscribe(ev, priority);
  }

  public void Unsubscribe(Action<T> ev)
  {
    handlers.Unsubscribe(ev);
  }

  public void operator +=(Action<T> ev)
  {
    Subscribe(ev);
  }

  public void operator -=(Action<T> ev)
  {
    Unsubscribe(ev);
  }
}

[PublicAPI]
public sealed class OrderedEvent<T1, T2>
  where T1 : allows ref struct
  where T2 : allows ref struct
{
  private readonly OrderedHandlers<Action<T1, T2>> handlers = new();

  public void Invoke(T1 arg1, T2 arg2)
  {
    using var snapshot = handlers.Snapshot;
    foreach (var entry in snapshot)
    {
      entry.handler(arg1, arg2);
    }
  }

  public void InvokeReverse(T1 arg1, T2 arg2)
  {
    using var snapshot = handlers.Snapshot;
    for (int i = snapshot.Count - 1; i >= 0; i--)
    {
      snapshot.items[i].handler(arg1, arg2);
    }
  }

  public void Subscribe(Action<T1, T2> ev, ushort priority = OrderedEvent.Last)
  {
    handlers.Subscribe(ev, priority);
  }

  public void Unsubscribe(Action<T1, T2> ev)
  {
    handlers.Unsubscribe(ev);
  }

  public void operator +=(Action<T1, T2> ev)
  {
    Subscribe(ev);
  }

  public void operator -=(Action<T1, T2> ev)
  {
    Unsubscribe(ev);
  }
}

internal sealed class OrderedHandlers<TDelegate> where TDelegate : Delegate
{
  private readonly object syncObject = new();
  private readonly List<EventData> entries = [];

  internal ListSnapshot<EventData> Snapshot
  {
    get
    {
      lock (syncObject)
      {
        return new ListSnapshot<EventData>(entries);
      }
    }
  }

  internal void Subscribe(TDelegate handler, ushort priority)
  {
    if (handler is null)
      return;

    Delegate[] added = handler.GetInvocationList();
    lock (syncObject)
    {
      int index = 0;
      while (index < entries.Count && entries[index].priority >= priority)
      {
        index++;
      }

      foreach (Delegate entry in added)
      {
        entries.Insert(index, new EventData((TDelegate)entry, priority));
        index++;
      }
    }
  }

  internal void Unsubscribe(TDelegate handler)
  {
    if (handler is null)
      return;

    Delegate[] removed = handler.GetInvocationList();
    lock (syncObject)
    {
      for (int index = entries.Count - removed.Length; index >= 0; index--)
      {
        if (!MatchesAt(index, removed))
          continue;

        entries.RemoveRange(index, removed.Length);
        return;
      }
    }
  }

  private bool MatchesAt(int index, Delegate[] handlers)
  {
    for (int i = 0; i < handlers.Length; i++)
    {
      if (!entries[index + i].handler.Equals(handlers[i]))
        return false;
    }

    return true;
  }

  internal readonly struct EventData(TDelegate handler, ushort priority)
  {
    public readonly TDelegate handler = handler;
    public readonly ushort priority = priority;
  }
}
