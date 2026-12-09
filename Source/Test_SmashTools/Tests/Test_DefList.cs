using System;
using System.Collections.Generic;
using DevTools.Benchmarking;
using DevTools.Testing;
using SmashTools.Collections;
using UnityEngine.Assertions;
using Verse;

namespace SmashTools.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Utils)]
[TestDescription("Data stored by def index tracks allocations and removals across def lists.")]
internal sealed class Test_DefList
{
  [Test]
  private void DefaultValueInitializesExistingSlots()
  {
    AllocateDef();
    using DefList<int, TestDef> list = new(defaultValue: 42);

    foreach (int value in list)
    {
      Expect.AreEqual(42, value);
    }
  }

  [Test]
  private void DefaultValueInitializesNewSlots()
  {
    TestDef existing = AllocateDef();
    using DefList<int, TestDef> list = new(defaultValue: 42);
    list[existing] = 7;

    TestDef added = AllocateDef();

    Expect.AreEqual(7, list[existing]);
    Expect.AreEqual(42, list[added]);
  }

  [Test]
  private void ReservingSlotsDoesNotInvokeFactory()
  {
    AllocateDef();
    int calls = 0;
    using DefList<int, TestDef> list = new(factory: _ => ++calls);

    DefIndexManager.Allocate<TestDef>(2);

    Expect.AreEqual(0, calls);
  }

  [Test]
  private void AddingDefPopulatesExistingFactoryList()
  {
    TestDef existing = AllocateDef();
    TestDef added = new() { defName = "Added" };
    TestDef received = null;
    using DefList<int, TestDef> list = new(factory: def =>
    {
      received = def;
      return def.defName.Length;
    });
    list[existing] = 7;

    DefIndexManager.Add(added);

    Expect.ReferencesAreEqual(added, received);
    Expect.AreEqual(7, list[existing]);
    Expect.AreEqual(5, list[added]);
  }

  [Test]
  private void BatchAllocationAssignsConsecutiveIndices()
  {
    int start = DefIndexManager.Count<TestDef>();
    TestDef first = new();
    TestDef second = new();
    DefIndexManager.AddRange([first, second]);

    Expect.AreEqual(start, first.DefIndex);
    Expect.AreEqual(start + 1, second.DefIndex);
    Expect.AreEqual(start + 2, DefIndexManager.Count<TestDef>());

    using DefList<int, TestDef> list = new();
    Expect.AreEqual(start + 2, list.Capacity);
    Expect.AreEqual(0, list[first]);
    Expect.AreEqual(0, list[second]);
    list[second] = 2;
    list[start] = 1;
    Expect.AreEqual(1, list[first]);
    Expect.AreEqual(2, list[start + 1]);
  }

  [Test]
  private void IndexOutOfRange()
  {
    int count = DefIndexManager.Count<TestDef>();
    using DefList<int, TestDef> list = new();

    Expect.Throws<IndexOutOfRangeException>(() => _ = list[-1]);
    Expect.Throws<IndexOutOfRangeException>(() => _ = list[count]);
    Expect.Throws<IndexOutOfRangeException>(() => list[-1] = 1);
    Expect.Throws<IndexOutOfRangeException>(() => list[count] = 1);
  }

  [Test]
  private void AllocationResizesExistingLists()
  {
    TestDef existing = AllocateDef();
    using DefList<int, TestDef> first = new();
    using DefList<int, TestDef> second = new();
    first[existing] = 1;
    second[existing] = 10;

    int nextIndex = DefIndexManager.Count<TestDef>();
    TestDef added = AllocateDef();

    Expect.AreEqual(nextIndex, added.DefIndex);
    Expect.AreEqual(nextIndex + 1, DefIndexManager.Count<TestDef>());
    // Amount allocated when capacity is reached won't necessarily be only 1, so just check that the
    // capacity was updated to allow for more insertions.
    Expect.LessThan(nextIndex, first.Capacity);
    Expect.AreEqual(1, first[existing]);
    Expect.AreEqual(0, first[added]);
    Expect.AreEqual(10, second[existing]);
    Expect.AreEqual(0, second[added]);

    first[added] = 2;
    second[added] = 20;
    Expect.AreEqual(2, first[added]);
    Expect.AreEqual(20, second[added]);
  }

  [Test]
  private void ReserveSlotsWithoutAssigningIndices()
  {
    int count = DefIndexManager.Count<TestDef>();
    using DefList<int, TestDef> list = new();

    DefIndexManager.Allocate<TestDef>(2);

    Expect.AreEqual(count, DefIndexManager.Count<TestDef>());
    Expect.LessThanOrEqualTo(count + 2, list.Capacity);
    Expect.AreEqual(0, list[count + 1]);
  }

  [Test]
  private void AllocationAtIndexLimitThrows()
  {
    int count = DefIndexManager.Count<TestDef>();

    Expect.Throws<InvalidOperationException>(
      () => DefIndexManager.Allocate<TestDef>(ushort.MaxValue - count));
    Expect.AreEqual(count, DefIndexManager.Count<TestDef>());
  }

  [Test]
  private void RemovingMiddleDefMovesLastValueIntoVacatedSlot()
  {
    TestDef first = AllocateDef();
    TestDef middle = AllocateDef();
    TestDef last = AllocateDef();
    using DefList<int, TestDef> list = new();
    list[first] = 1;
    list[middle] = 2;
    list[last] = 3;
    int middleIndex = middle.DefIndex;
    int lastIndex = last.DefIndex;

    DefIndexManager.Remove(middle);

    Expect.AreEqual(1, list[first]);
    Expect.AreEqual(3, list[middleIndex]);
    Expect.AreEqual(0, list[lastIndex]);
  }

  [Test]
  private void RemovingLastDefClearsItsSlot()
  {
    TestDef first = AllocateDef();
    TestDef last = AllocateDef();
    using DefList<int, TestDef> list = new();
    list[first] = 10;
    list[last] = 20;
    int lastIndex = last.DefIndex;

    DefIndexManager.Remove(last);

    Expect.AreEqual(10, list[first]);
    Expect.AreEqual(0, list[lastIndex]);
  }

  [Test]
  private void RemovalCallbackCanReadEntry()
  {
    TestDef defToRemove = new();
    TestDef valueDuringRemoval = null;
    DefList<TestDef, TestDef> list = null;
    // ReSharper disable once AccessToModifiedClosure
    using (list = new DefList<TestDef, TestDef>(def => def,
      removedDef => valueDuringRemoval = list![removedDef]))
    {
      DefIndexManager.Add(defToRemove);
      DefIndexManager.Remove(defToRemove);
    }
    Expect.ReferencesAreEqual(defToRemove, valueDuringRemoval);
  }

  [Test]
  private void UnregisteredListStopsReceivingEvents()
  {
    TestDef first = AllocateDef();
    TestDef last = AllocateDef();
    DefList<int, TestDef> list = new();
    try
    {
      list[first] = 1;
      list[last] = 2;
    }
    finally
    {
      list.Dispose();
    }

    int length = list.Length;
    int capacity = list.Capacity;
    DefIndexManager.Remove(first);
    Assert.AreEqual(length, list.Length);
    Assert.AreEqual(capacity, list.Capacity);
    DefIndexManager.Allocate<TestDef>(1);
    Assert.AreEqual(length, list.Length);
    Assert.AreEqual(capacity, list.Capacity);

    TestDef newDef = AllocateDef();
    try
    {
      Assert.AreEqual(length, list.Length);
      Assert.AreEqual(capacity, list.Capacity);
    }
    finally
    {
      DefIndexManager.Remove(newDef);
    }
  }

  [Test]
  private void EnumerationVisitsSlotsInIndexOrder()
  {
    AllocateDef();
    AllocateDef();
    using DefList<int, TestDef> list = new();
    for (int index = 0; index < list.Capacity; index++)
      list[index] = index + 1;

    int expected = 1;
    foreach (int value in list)
      Expect.AreEqual(expected++, value);
    Expect.AreEqual(list.Capacity + 1, expected);
  }

  [Test]
  private void EnumerationRestartsAfterReset()
  {
    AllocateDef();
    using DefList<int, TestDef> list = new();
    list[0] = 1;
    using IEnumerator<int> enumerator = ((IEnumerable<int>)list).GetEnumerator();

    Assert.IsTrue(enumerator.MoveNext());
    Expect.AreEqual(1, enumerator.Current);
    enumerator.Reset();
    Expect.IsTrue(enumerator.MoveNext());
    Expect.AreEqual(1, enumerator.Current);
  }

  [Test]
  private void ResizeInvalidatesEnumerator()
  {
    using DefList<int, TestDef> list = new();
    using var enumerator = list.GetEnumerator();

    AllocateDef();

    Expect.Throws<InvalidOperationException>(() => enumerator.MoveNext());
  }

  [Test]
  public void NonAllocatingEnumerator()
  {
    int[] array = [1, 2, 3];
    using DefList<int, TestDef> view = new();
    foreach (int item in array)
    {
      view[AllocateDef()] = item;
    }

    // Warmup JIT since it allocates on first pass
    foreach (int item in view)
    {
      DeadCodeHelper.Consume(item);
    }

    long bytes = GC.GetAllocatedBytesForCurrentThread();
    foreach (int item in view)
    {
      // JIT keeps eliminating this loop in release builds
      DeadCodeHelper.Consume(item);
    }
    Expect.AreEqual(expected: bytes, GC.GetAllocatedBytesForCurrentThread());
  }

  private static TestDef AllocateDef()
  {
    TestDef def = new();
    DefIndexManager.Add(def);
    return def;
  }

  private sealed class TestDef : Def, IDefIndex<TestDef>
  {
    public int DefIndex { get; set; } = -1;

    public TestDef Def => this;
  }
}
