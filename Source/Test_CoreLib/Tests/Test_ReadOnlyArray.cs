using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using CoreLib.Collections;
using DevTools.Benchmarking;
using DevTools.Testing;

namespace CoreLib.Tests;

[TestFixture(TestType.MainMenu)]
[TestDescription("Struct wrapper object for read-only access to array.")]
[TestCategory(TestCategoryNames.Performance, TestCategoryNames.Collections)]
internal class Test_ReadOnlyArray
{
  [Test, ExecutionPriority(Priority.First)]
  public void Length()
  {
    int[] array = [1, 2, 3];
    ReadOnlyArray<int> view = new(array);
    Expect.AreEqual(array.Length, view.Length);
  }

  [Test]
  public void ReadIndexer()
  {
    int[] array = [1, 2, 3];
    ReadOnlyArray<int> view = new(array);
    Expect.AreEqual(array[0], view[0]);
    Expect.AreEqual(array[1], view[1]);
    Expect.AreEqual(array[2], view[2]);
  }

  [TestCase(0, 2)]
  [TestCase(2, 2)]
  [TestCase(3, 2)]
  public void SliceLength(int start, int length)
  {
    int[] array = [1, 2, 3, 4, 5];
    ReadOnlyArray<int> view = new(array, start, length);

    Expect.AreEqual(length, view.Length);
  }

  [TestCase(0, 0)]
  [TestCase(0, 1)]
  [TestCase(2, 0)]
  [TestCase(2, 1)]
  [TestCase(3, 0)]
  [TestCase(3, 1)]
  public void SliceIndexerIsRelativeToStart(int start, int index)
  {
    int[] array = [1, 2, 3, 4, 5];
    ReadOnlyArray<int> view = new(array, start, length: 2);

    Expect.AreEqual(array[start + index], view[index]);
  }

  [TestCase(0)]
  [TestCase(2)]
  [TestCase(3)]
  public void SliceIndexerRejectsNegativeIndex(int start)
  {
    ReadOnlyArray<int> view = new([1, 2, 3, 4, 5], start, length: 2);

    Expect.Throws<IndexOutOfRangeException>(() => _ = view[-1]);
  }

  [TestCase(0, 2)]
  [TestCase(2, 2)]
  [TestCase(3, 2)]
  public void SliceIndexerRejectsIndexAtLength(int start, int length)
  {
    ReadOnlyArray<int> view = new([1, 2, 3, 4, 5], start, length);

    Expect.Throws<IndexOutOfRangeException>(() => _ = view[length]);
  }

  [TestCase(0, 0)]
  [TestCase(3, 1)]
  [TestCase(3, 3)]
  public void EmptySliceLength(int arrayLength, int start)
  {
    ReadOnlyArray<int> view = new(new int[arrayLength], start, length: 0);

    Expect.AreEqual(0, view.Length);
  }

  [TestCase(0, 0)]
  [TestCase(3, 1)]
  [TestCase(3, 3)]
  public void EmptySliceEnumeratorHasNoElements(int arrayLength, int start)
  {
    ReadOnlyArray<int> view = new(new int[arrayLength], start, length: 0);
    using ReadOnlyArray<int>.Enumerator enumerator = view.GetEnumerator();

    Expect.IsFalse(enumerator.MoveNext());
  }

  [TestCase(0, 0)]
  [TestCase(3, 1)]
  [TestCase(3, 3)]
  public void EmptySliceIndexerRejectsZero(int arrayLength, int start)
  {
    ReadOnlyArray<int> view = new(new int[arrayLength], start, length: 0);

    Expect.Throws<IndexOutOfRangeException>(() => _ = view[0]);
  }

  [Test]
  public void SliceConstructorRejectsNegativeStart()
  {
    int[] array = [1, 2, 3];

    Expect.Throws<ArgumentOutOfRangeException>(() => _ = new ReadOnlyArray<int>(array, start: -1, length: 1));
  }

  [Test]
  public void SliceConstructorRejectsNegativeLength()
  {
    int[] array = [1, 2, 3];

    Expect.Throws<ArgumentOutOfRangeException>(() => _ = new ReadOnlyArray<int>(array, start: 0, length: -1));
  }

  [Test]
  public void SliceConstructorRejectsStartPastArrayEnd()
  {
    int[] array = [1, 2, 3];

    Expect.Throws<ArgumentOutOfRangeException>(() => _ = new ReadOnlyArray<int>(array, start: 4, length: 0));
  }

  [Test]
  public void SliceConstructorRejectsLengthPastArrayEnd()
  {
    int[] array = [1, 2, 3];

    Expect.Throws<ArgumentOutOfRangeException>(() => _ = new ReadOnlyArray<int>(array, start: 2, length: 2));
  }

  [Test]
  public void Enumerate()
  {
    int[] array = [1, 2, 3];
    ReadOnlyArray<int> view = new(array);

    int index = 0;
    foreach (int item in view)
    {
      Expect.AreEqual(array[index++], item);
    }

    Expect.AreEqual(array.Length, index);
  }

  [Test]
  public void GenericInterfaceEnumerate()
  {
    int[] array = [1, 2, 3];
    IEnumerable<int> view = new ReadOnlyArray<int>(array);

    int index = 0;
    foreach (int item in view)
    {
      Expect.AreEqual(array[index++], item);
    }
    Expect.AreEqual(array.Length, index);
  }

  [Test]
  public void NonGenericInterfaceEnumerate()
  {
    int[] array = [1, 2, 3];
    IEnumerable view = new ReadOnlyArray<int>(array);

    int index = 0;
    foreach (object item in view)
    {
      Expect.AreEqual(array[index++], item);
    }
    Expect.AreEqual(array.Length, index);
  }

  [Test]
  public void EnumerateSlice()
  {
    ReadOnlyArray<int> view = new([1, 2, 3, 4, 5], start: 2, length: 2);
    List<int> items = [];

    foreach (int item in view)
    {
      items.Add(item);
    }

    Expect.IsTrue(items.SequenceEqual([3, 4]));
  }

  [Test]
  public void GenericInterfaceEnumerateSlice()
  {
    IEnumerable<int> view = new ReadOnlyArray<int>([1, 2, 3, 4, 5], start: 2, length: 2);

    Expect.IsTrue(view.SequenceEqual([3, 4]));
  }

  [Test]
  public void NonGenericInterfaceEnumerateSlice()
  {
    IEnumerable view = new ReadOnlyArray<int>([1, 2, 3, 4, 5], start: 2, length: 2);
    List<int> items = [];

    foreach (int item in view)
    {
      items.Add(item);
    }

    Expect.IsTrue(items.SequenceEqual([3, 4]));
  }

  [Test]
  public void SliceEnumeratorResetReturnsToStart()
  {
    ReadOnlyArray<int> view = new([1, 2, 3, 4, 5], start: 2, length: 2);
    using ReadOnlyArray<int>.Enumerator enumerator = view.GetEnumerator();
    enumerator.MoveNext();
    enumerator.MoveNext();

    enumerator.Reset();

    Expect.IsTrue(enumerator.MoveNext());
    Expect.AreEqual(3, enumerator.Current);
  }

  [Test]
  public void NonAllocatingEnumerator()
  {
    int[] array = [1, 2, 3];
    ReadOnlyArray<int> view = new(array);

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
}
