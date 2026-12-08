using System;
using System.Collections;
using System.Collections.Generic;
using JetBrains.Annotations;

namespace CoreLib.Collections;

[PublicAPI]
public readonly struct ReadOnlyArray<T> : IEnumerable<T>
{
  private readonly T[] array;
  private readonly int start;

  public ReadOnlyArray([NotNull] T[] array)
  {
    this.array = array;
    Length = array.Length;
  }

  public ReadOnlyArray([NotNull] T[] array, int start, int length)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(start, 0);
    ArgumentOutOfRangeException.ThrowIfLessThan(length, 0);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(start, array.Length);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(length, array.Length - start);

    this.array = array;
    this.start = start;
    Length = length;
  }

  public int Length { get; }

  public T this[int index]
  {
    get
    {
      if ((uint)index >= Length)
        throw new IndexOutOfRangeException();

      return array[start + index];
    }
  }

  public Enumerator GetEnumerator()
  {
    return new Enumerator(array, start, Length);
  }

  IEnumerator<T> IEnumerable<T>.GetEnumerator()
  {
    return new Enumerator(array, start, Length);
  }

  IEnumerator IEnumerable.GetEnumerator()
  {
    return new Enumerator(array, start, Length);
  }

  public struct Enumerator : IEnumerator<T>
  {
    private readonly T[] array;
    private readonly int start;
    private readonly int length;

    private int index;

    internal Enumerator(T[] array, int start, int length)
    {
      this.array = array;
      this.start = start;
      this.length = length;

      index = start - 1;
    }

    public T Current => array[index];

    object IEnumerator.Current => Current;

    public bool MoveNext()
    {
      int next = index + 1;
      if (next >= start + length)
        return false;

      // Advance current index only if it's within the array bounds, otherwise Current will throw
      index = next;
      return true;
    }

    public void Reset()
    {
      index = start - 1;
    }

    public void Dispose()
    {
    }
  }
}