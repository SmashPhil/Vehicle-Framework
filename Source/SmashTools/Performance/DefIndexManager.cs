using System;
using System.Collections.Generic;
using JetBrains.Annotations;
using SmashTools.Collections;
using UnityEngine.Assertions;
using CoreLib;
using Verse;

namespace SmashTools;

[PublicAPI, StaticConstructorOnStartup]
public static class DefIndexManager
{
  static DefIndexManager()
  {
    foreach (Type type in typeof(Def).AllSubclassesNonAbstract())
    {
      try
      {
        if (type.HasInterface(typeof(IDefIndex<>)))
        {
          GenGeneric.InvokeStaticGenericMethod(typeof(DefIndexManager), type, "InitFromDefDatabase");
        }
      }
      catch (Exception ex)
      {
        Log.Error($"Exception thrown applying def index to {type}.\n{ex}");
      }
    }
  }

  private static void InitFromDefDatabase<T>() where T : Def
  {
    Assert.IsFalse(Indexer<T>.initialized, $"Double initializing DefIndexManager<{typeof(T)}>");
    foreach (T def in DefDatabase<T>.AllDefsListForReading)
    {
      IDefIndex<T> indexer = def as IDefIndex<T>;
      Assert.IsNotNull(indexer);
      Indexer<T>.AssignIndex(indexer);
    }
    Indexer<T>.initialized = true;
  }

  public static void Allocate<T>(int count) where T : Def
  {
    int nextMax = Count<T>() + count;
    if (nextMax >= ushort.MaxValue)
      throw new InvalidOperationException($"Cannot allocate beyond the allowed def count {ushort.MaxValue}");

    Indexer<T>.Resize(nextMax);
  }

  public static void Add<D>(IDefIndex<D> indexer) where D : Def
  {
    Allocate<D>(1);
    Indexer<D>.Add(indexer);
  }

  public static void AddRange<T>(List<IDefIndex<T>> indexers) where T : Def
  {
    Allocate<T>(indexers.Count);
    foreach (IDefIndex<T> indexer in indexers)
    {
      Indexer<T>.Add(indexer);
    }
  }

  public static void Remove<T>(IDefIndex<T> indexer) where T : Def
  {
    if (indexer.DefIndex == -1)
      return;

    Indexer<T>.Remove(indexer);
  }

  public static int Count<T>() where T : Def
  {
    return Indexer<T>.nextIndex;
  }

  internal static void Register<T, D>([NotNull] DefList<T, D> array)
    where D : Def
  {
    Indexer<D>.OnDefAdded += array.OnIndexerAdded;
    Indexer<D>.OnIndexCountResized += array.OnResize;
    Indexer<D>.OnIndexerRemoved += array.OnIndexerRemoved;
    Indexer<D>.OnIndicesSwapped += array.OnSwap;
  }

  internal static void Deregister<T, D>([NotNull] DefList<T, D> array)
    where D : Def
  {
    Indexer<D>.OnDefAdded -= array.OnIndexerAdded;
    Indexer<D>.OnIndexCountResized -= array.OnResize;
    Indexer<D>.OnIndexerRemoved -= array.OnIndexerRemoved;
    Indexer<D>.OnIndicesSwapped -= array.OnSwap;
  }

  private static class Indexer<D> where D : Def
  {
    // ReSharper disable StaticMemberInGenericType
    internal static int nextIndex;
    private static readonly List<IDefIndex<D>> indexers = [];
    internal static bool initialized;

    internal static OrderedEvent<IDefIndex<D>> OnDefAdded = new();
    internal static OrderedEvent<int> OnIndexCountResized = new();
    internal static OrderedEvent<IDefIndex<D>> OnIndexerRemoved = new();
    internal static OrderedEvent<int, int> OnIndicesSwapped = new();

    internal static void AssignIndex(IDefIndex<D> indexer)
    {
      int index = nextIndex++;
      indexer.DefIndex = index;
      indexers.Add(indexer);
      Assert.AreEqual(index, indexers.IndexOf(indexer));
    }

    internal static void Add(IDefIndex<D> indexer)
    {
      AssignIndex(indexer);
      OnDefAdded.Invoke(indexer);
    }

    internal static void Resize(int size)
    {
      indexers.Capacity = size;
      OnIndexCountResized.Invoke(size);
    }

    internal static void Remove(IDefIndex<D> indexer)
    {
      int index = indexer.DefIndex;
      if ((uint)index >= (uint)indexers.Count ||
          !ReferenceEquals(indexers[index], indexer))
      {
        throw new InvalidOperationException("Removing an indexer that is not registered.");
      }
      if (nextIndex <= 0)
      {
        nextIndex = 0;
        throw new InvalidOperationException("Removing indexer when index count is already 0.");
      }

      try
      {
        // Add invokes subscribers in ascending order, while removal needs to invoke in descending order
        // to guarantee resources are released ahead of any dependencies.
        OnIndexerRemoved.InvokeReverse(indexer);
      }
      finally
      {
        int last = --nextIndex;
        if (index != last)
        {
          OnIndicesSwapped.Invoke(index, last);
          (indexers[index], indexers[last]) = (indexers[last], indexers[index]);
          indexers[last].DefIndex = last;
          indexers[index].DefIndex = index;
        }
        indexers.RemoveAt(last);
        indexer.DefIndex = -1;
      }
    }
  }
}
