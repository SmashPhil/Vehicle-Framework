using JetBrains.Annotations;
using Unity.Collections;
using Unity.Jobs;

namespace CoreLib.Jobs;

[PublicAPI]
public struct NativeArrayDisposeJob<T> : IJob
{
  public required NativeArray<T> data;

  public void Execute()
  {
    if (data.IsCreated)
    {
      data.Dispose();
    }
  }
}