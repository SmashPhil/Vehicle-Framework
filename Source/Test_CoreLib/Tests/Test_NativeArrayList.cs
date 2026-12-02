using System;
using CoreLib.Collections;
using DevTools.Testing;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine.Assertions;

namespace CoreLib.Tests;

[TestFixture(TestType.MainMenu)]
[TestCategory(TestCategoryNames.Collections, TestCategoryNames.Multithreading)]
[TestDescription("Stores pointers to equally sized native arrays or bit arrays while the caller retains ownership.")]
internal class Test_NativeArrayList
{
  [TestCase(0)]
  [TestCase(4)]
  public void PackArrayList(int length)
  {
    using NativeArray<int> first = new(length, Allocator.TempJob);
    using NativeArray<int> second = new(length, Allocator.TempJob);
    using NativeArrayList<int> list =
      NativeArrayList<int>.PackArrayList([first.AsReadOnly(), second.AsReadOnly()], Allocator.TempJob);

    Assert.IsTrue(list.IsCreated);
    Assert.AreEqual(expected: 2, actual: list.Size);
    Assert.AreEqual(expected: length, actual: list.Length);
  }

  [Test]
  public void NullArrayListThrows()
  {
    Expect.Throws<ArgumentNullException>(() =>
    {
      using var list = NativeArrayList<int>.PackArrayList(null, Allocator.TempJob);
    });
  }

  [Test]
  public void EmptyArrayListThrows()
  {
    Expect.Throws<ArgumentException>(() =>
    {
      using var list = NativeArrayList<int>.PackArrayList([], Allocator.TempJob);
    });
  }

  [Test]
  public void MismatchedLengthsThrow()
  {
    using NativeArray<int> first = new(3, Allocator.TempJob);
    using NativeArray<int> second = new(4, Allocator.TempJob);
    Expect.Throws<ArgumentException>(() =>
    {
      using var list =
        NativeArrayList<int>.PackArrayList([first.AsReadOnly(), second.AsReadOnly()], Allocator.TempJob);
    });
  }

  [Test]
  public unsafe void IndexerArrayBlock()
  {
    using NativeArray<int> first = new(2, Allocator.TempJob);
    using NativeArray<int> second = new(2, Allocator.TempJob);
    using NativeArrayList<int> list =
      NativeArrayList<int>.PackArrayList([first.AsReadOnly(), second.AsReadOnly()], Allocator.TempJob);

    Assert.IsTrue(list[0] == first.GetUnsafeReadOnlyPtr());
    Assert.IsTrue(list[1] == second.GetUnsafeReadOnlyPtr());
  }

  [Test]
  public void IndexerArrayItem()
  {
    using NativeArray<int> first = new([1, 2], Allocator.TempJob);
    using NativeArray<int> second = new([3, 4], Allocator.TempJob);
    using NativeArrayList<int> list =
      NativeArrayList<int>.PackArrayList([first.AsReadOnly(), second.AsReadOnly()], Allocator.TempJob);

    for (int index = 0; index < first.Length; index++)
    {
      Assert.AreEqual(expected: first[index], actual: list[0, index]);
      Assert.AreEqual(expected: second[index], actual: list[1, index]);
    }
  }

  [Test]
  public unsafe void PackBitArrayList()
  {
    const int Length = 65;
    using NativeBitArraySlim first = new(Length, Allocator.TempJob);
    using NativeBitArraySlim second = new(Length, Allocator.TempJob);
    NativeBitArraySlim.ReadOnly firstBits = first.AsReadOnly();
    NativeBitArraySlim.ReadOnly secondBits = second.AsReadOnly();
    using NativeArrayList<ulong> list =
      NativeArrayList<ulong>.PackBitArrayList([firstBits, secondBits], Allocator.TempJob);

    Assert.IsTrue(list.IsCreated);
    Assert.AreEqual(expected: 2, actual: list.Size);
    Assert.AreEqual(expected: Length, actual: list.Length);
    Assert.IsTrue(list[0] == firstBits.GetUnsafeReadOnlyPtr());
    Assert.IsTrue(list[1] == secondBits.GetUnsafeReadOnlyPtr());
  }

  [Test]
  public void IndexerBitArrayWord()
  {
    using NativeBitArraySlim source = new(65, Allocator.TempJob);
    using NativeArrayList<ulong> list =
      NativeArrayList<ulong>.PackBitArrayList([source.AsReadOnly()], Allocator.TempJob);

    source.Set(64, true);
    Assert.AreEqual(expected: 1UL, actual: list[0, 1]);
  }

  [Test]
  public void NullBitArrayListThrows()
  {
    Expect.Throws<ArgumentNullException>(() =>
    {
      using var list = NativeArrayList<ulong>.PackBitArrayList(null, Allocator.TempJob);
    });
  }

  [Test]
  public void EmptyBitArrayListThrows()
  {
    Expect.Throws<ArgumentException>(() =>
    {
      using var list = NativeArrayList<ulong>.PackBitArrayList([], Allocator.TempJob);
    });
  }

  [Test]
  public void Dispose()
  {
    using NativeArray<int> source = new(1, Allocator.TempJob);
    NativeArrayList<int> list = NativeArrayList<int>.PackArrayList([source.AsReadOnly()], Allocator.TempJob);
    list.Dispose();
    Assert.IsFalse(list.IsCreated);
  }

  [Test]
  public void DisposeKeepsSourceAlive()
  {
    using NativeArray<int> source = new([7], Allocator.TempJob);
    NativeArrayList<int> list = NativeArrayList<int>.PackArrayList([source.AsReadOnly()], Allocator.TempJob);
    list.Dispose();
    Assert.AreEqual(expected: 7, actual: source[0]);
  }

  [Test]
  public void DisposeDefaultList()
  {
    NativeArrayList<int> list = default;
    Expect.DoesNotThrow(list.Dispose);
  }

  [Test]
  public void DisposeTwice()
  {
    using NativeArray<int> source = new(1, Allocator.TempJob);
    NativeArrayList<int> list = NativeArrayList<int>.PackArrayList([source.AsReadOnly()], Allocator.TempJob);
    list.Dispose();
    Expect.DoesNotThrow(list.Dispose);
  }

  [Test]
  public void DisposeFromJob()
  {
    using NativeArray<int> source = new(1, Allocator.TempJob);
    NativeArrayList<int> list =
      NativeArrayList<int>.PackArrayList([source.AsReadOnly()], Allocator.TempJob);

    JobHandle disposal = list.Dispose(default);
    try
    {
      Assert.IsFalse(list.IsCreated);
    }
    finally
    {
      disposal.Complete();
    }
  }

  [Test]
  public void DisposeFromJobKeepsSourceAlive()
  {
    using NativeArray<int> source = new([7], Allocator.TempJob);
    NativeArrayList<int> list =
      NativeArrayList<int>.PackArrayList([source.AsReadOnly()], Allocator.TempJob);

    list.Dispose(default).Complete();
    Assert.AreEqual(expected: 7, actual: source[0]);
  }

  [Test]
  public void DisposeFromJobSchedules()
  {
    using NativeArray<int> source = new([7], Allocator.TempJob);
    using NativeArray<int> result = new(1, Allocator.TempJob);
    NativeArrayList<int> list =
      NativeArrayList<int>.PackArrayList([source.AsReadOnly()], Allocator.TempJob);

    JobHandle reader = new ReadArrayListJob { list = list, result = result }.Schedule();
    list.Dispose(reader).Complete();
    Assert.AreEqual(expected: 7, actual: result[0]);
  }

  private struct ReadArrayListJob : IJob
  {
    public required NativeArrayList<int> list;
    public required NativeArray<int> result;

    public void Execute()
    {
      result[0] = list[0, 0];
    }
  }
}
