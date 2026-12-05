using System;
using JetBrains.Annotations;

namespace CoreLib.Collections.Concurrent;

[PublicAPI]
public sealed class DoubleBuffer<T> : IDisposable
{
  private T a;
  private T b;

  private volatile bool front;

  public DoubleBuffer([NotNull] T a, [NotNull] T b)
  {
    this.a = a;
    this.b = b;
  }

  /// <summary>
  /// Objects in buffer have been disposed.
  /// </summary>
  public bool Disposed { get; private set; }

  /// <summary>
  /// Get current read target without swapping
  /// </summary>
  public T Read => front ? a : b;

  /// <summary>
  /// Get the current write target without swapping
  /// </summary>
  public ref T Write
  {
    get
    {
      if (front)
        return ref b;

      return ref a;
    }
  }

  public void Dispose()
  {
    if (Disposed)
      return;

    Disposed = true;
    (a as IDisposable)?.Dispose();
    (b as IDisposable)?.Dispose();
  }

  /// <summary>
  /// Swap buffers
  /// </summary>
  public void Swap()
  {
    front = !front;
  }
}
