using System;
using System.Collections;
using System.Collections.Generic;
using CoreLib.Collections;
using JetBrains.Annotations;
using UnityEngine.Assertions;
using Verse;

namespace SmashTools.Collections;

[PublicAPI]
public sealed class DefList<T, D> : IEnumerable<T>, IDisposable
  where D : Def
{
  private int version;
  private T[] array;

  private T defaultValue;
  private Func<D, T> factory;
  private Action<T> onRemoval;
  private Action<IDefIndex<D>> onIndexerRemoval;

  private bool disposed;

  public DefList()
  {
    Init();
  }

  public DefList(T defaultValue)
  {
    this.defaultValue = defaultValue;
    Init();
  }

  public DefList(Func<D, T> factory, T defaultValue = default)
  {
    this.factory = factory;
    Init();
  }

  public DefList(Func<D, T> factory, Action<T> onRemoval, T defaultValue = default) :
    this(factory, defaultValue)
  {
    this.onRemoval = onRemoval;
  }

  public DefList(Func<D, T> factory, Action<IDefIndex<D>> onIndexerRemoval, T defaultValue = default) :
    this(factory, defaultValue)
  {
    this.onIndexerRemoval = onIndexerRemoval;
  }

  public int Length { get; private set; }

  public int Capacity => array.Length;

  public ReadOnlyArray<T> ReadOnly => new(array, 0, Length);

  public ref T this[int index]
  {
    get
    {
      if (index < 0 || index >= Capacity)
        throw new IndexOutOfRangeException();

      return ref array[index];
    }
  }

  public ref T this[IDefIndex<D> indexer] => ref this[indexer.DefIndex];

  internal void OnIndexerAdded(IDefIndex<D> indexer)
  {
    this[indexer.DefIndex] = factory != null ? 
      factory.Invoke(indexer.Def) : 
      defaultValue;
  }

  internal void OnIndexerRemoved(IDefIndex<D> indexer)
  {
    version++;
    int index = indexer.DefIndex;
    T item = array[index];
    try
    {
      onRemoval?.Invoke(item);
      onIndexerRemoval?.Invoke(indexer);
    }
    finally
    {
      array[index] = default;
      --Length;
    }
  }

  private void Init()
  {
    Length = DefIndexManager.Count<D>();
    array = new T[Length];
    InitializeToDefault(0, Length);
    DefIndexManager.Register(this);
  }

  internal void OnResize(int newSize)
  {
    Assert.IsTrue(newSize >= Length);
    version++;
    int oldSize = Length;
    Length = newSize;
    if (Capacity < newSize)
    {
      Array.Resize(ref array, ChunkSize(newSize));
    }
    InitializeToDefault(oldSize, newSize);
  }

  internal void OnSwap(int a, int b)
  {
    version++;
    (array[a], array[b]) = (array[b], array[a]);
  }

  private static int ChunkSize(int capacity)
  {
    const int ChunkSize = 16;
    return (capacity + ChunkSize - 1) / ChunkSize * ChunkSize;
  }

  public void Populate(IEnumerable<IDefIndex<D>> indexers)
  {
    Assert.IsNotNull(factory);
    foreach (IDefIndex<D> indexer in indexers)
    {
      this[indexer.DefIndex] = factory(indexer.Def);
    }
  }

  private void InitializeToDefault(int start, int end)
  {
    for (int i = start; i < end; i++)
    {
      array[i] = defaultValue;
    }
  }

  public void Dispose()
  {
    if (disposed)
      return;

    version++;
    disposed = true;

    if (typeof(T).HasInterface(typeof(IDisposable)))
    {
      for (int i = 0; i < array.Length; i++)
      {
        IDisposable disposable = array[i] as IDisposable;
        try
        {
          disposable?.Dispose();
        }
        catch (Exception ex)
        {
          Log.Error($"Exception thrown disposing item in DefList at index {i}.\n{ex}");
        }
      }
    }
    DefIndexManager.Deregister(this);
  }

  public Enumerator GetEnumerator()
  {
    return new Enumerator(this);
  }

  IEnumerator<T> IEnumerable<T>.GetEnumerator()
  {
    return GetEnumerator();
  }

  IEnumerator IEnumerable.GetEnumerator()
  {
    return GetEnumerator();
  }

  public struct Enumerator : IEnumerator<T>
  {
    private readonly DefList<T, D> list;
    private readonly int version;

    private int index;

    internal Enumerator(DefList<T, D> list)
    {
      this.list = list;
      version = list.version;
    }

    private void ThrowIfMismatchedVersion()
    {
      if (version != list.version)
      {
        throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
      }
    }

    public void Dispose()
    {
    }

    public bool MoveNext()
    {
      ThrowIfMismatchedVersion();
      if ((uint)index < (uint)list.Length)
      {
        Current = list.array[index];
        index++;
        return true;
      }

      Current = default;
      index = -1;
      return false;
    }

    public T Current { get; private set; }

    object IEnumerator.Current
    {
      get
      {
        return index > 0 ?
          Current :
          throw new InvalidOperationException("Current is unassigned until the enumerator has moved next once.");
      }
    }

    void IEnumerator.Reset()
    {
      ThrowIfMismatchedVersion();
      index = 0;
      Current = default;
    }
  }
}
