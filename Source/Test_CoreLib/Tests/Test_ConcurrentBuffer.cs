using System;
using System.Threading;
using System.Threading.Tasks;
using CoreLib.Collections.Concurrent;
using DevTools.Testing;

namespace CoreLib.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Collections, TestCategoryNames.Multithreading)]
[TestDescription("Fixed-capacity buffer for concurrent additions.")]
internal class Test_ConcurrentBuffer
{
  [Test]
  private void Constructor()
  {
    ConcurrentBuffer<int> buffer = new(3);

    Expect.AreEqual(0, buffer.Count);
    Expect.AreEqual(3, buffer.Capacity);
  }

  [Test]
  private void AddAtCapacity()
  {
    ConcurrentBuffer<int> buffer = new(1);

    Expect.IsFalse(buffer.IsReadOnly);
    buffer.Add(10);
    Expect.AreEqual(1, buffer.Count);
    Expect.Throws<IndexOutOfRangeException>(() => buffer.Add(20));
    Expect.AreEqual(1, buffer.Count);
    Expect.IsTrue(buffer.Contains(10));
  }

  [Test]
  private void Contains()
  {
    ConcurrentBuffer<int> buffer = new(2)
    {
      10
    };
    Expect.IsTrue(buffer.Contains(10));
    Expect.IsFalse(buffer.Contains(20));
  }

  [Test]
  private void CopyTo()
  {
    ConcurrentBuffer<int> buffer = new(3)
    {
      10,
      20
    };
    int[] copy = [-1, -1, -1, -1, -1];

    buffer.CopyTo(copy, 1);

    Expect.AreEqual(-1, copy[0]);
    Expect.AreEqual(10, copy[1]);
    Expect.AreEqual(20, copy[2]);
    Expect.AreEqual(0, copy[3]);
    Expect.AreEqual(-1, copy[4]);
  }

  [Test]
  private void Remove()
  {
    ConcurrentBuffer<int> buffer = new(2)
    {
      10,
      10
    };

    Expect.IsFalse(buffer.Remove(20));
    Expect.IsTrue(buffer.Remove(10));
    Expect.IsTrue(buffer.Contains(10));
    Expect.IsTrue(buffer.Remove(10));
    Expect.IsFalse(buffer.Contains(10));
    Expect.IsFalse(buffer.Remove(10));
    Expect.AreEqual(2, buffer.Count);
  }

  [Test]
  private void TryAddAtCapacity()
  {
    ConcurrentBuffer<int> buffer = new(2);

    Expect.IsTrue(buffer.TryAdd(10));
    Expect.IsTrue(buffer.TryAdd(20));
    Expect.AreEqual(2, buffer.Count);
    Expect.IsFalse(buffer.TryAdd(30));
    Expect.AreEqual(2, buffer.Count);
  }

  [Test]
  private void ZeroCapacity()
  {
    ConcurrentBuffer<int> buffer = new(0);

    Expect.AreEqual(0, buffer.Capacity);
    Expect.IsFalse(buffer.TryAdd(10));
    Expect.AreEqual(0, buffer.Count);
  }

  [Test]
  private void ClearAndReuse()
  {
    ConcurrentBuffer<int> buffer = new(2);
    buffer.TryAdd(10);
    buffer.TryAdd(20);

    buffer.Clear();

    Expect.AreEqual(0, buffer.Count);
    Expect.IsTrue(buffer.TryAdd(30));
    Expect.AreEqual(1, buffer.Count);
  }

  [Test]
  private void Enumerator()
  {
    ConcurrentBuffer<int> buffer = new(2);
    buffer.TryAdd(10);
    buffer.TryAdd(20);

    using var enumerator = buffer.GetEnumerator();
    Expect.IsTrue(enumerator.MoveNext());
    Expect.AreEqual(10, enumerator.Current);
    Expect.IsTrue(enumerator.MoveNext());
    Expect.AreEqual(20, enumerator.Current);
    Expect.IsFalse(enumerator.MoveNext());
  }

  [Test]
  private void EnumeratorInvalidatesByChange()
  {
    ConcurrentBuffer<int> buffer = new(2);
    buffer.TryAdd(10);
    using var enumerator = buffer.GetEnumerator();
    buffer.TryAdd(20);
    Expect.Throws<InvalidOperationException>(() => enumerator.MoveNext());
  }

  [Test]
  private void ConcurrentAdds()
  {
    const int Capacity = 128;
    const int Attempts = Capacity * 2;
    ConcurrentBuffer<int> buffer = new(Capacity);
    int added = 0;

    Parallel.For(0, Attempts, i =>
    {
      if (buffer.TryAdd(i))
      {
        Interlocked.Increment(ref added);
      }
    });

    Expect.AreEqual(Capacity, added);
    Expect.AreEqual(Capacity, buffer.Count);
    if (buffer.Count != Capacity)
      return;

    bool[] seen = new bool[Attempts];
    int enumerated = 0;
    foreach (int value in buffer)
    {
      Expect.IsTrue((uint)value < Attempts);
      if ((uint)value >= Attempts)
        continue;

      Expect.IsFalse(seen[value]);
      seen[value] = true;
      enumerated++;
    }
    Expect.AreEqual(Capacity, enumerated);
  }
}
