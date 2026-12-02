using Unity.Collections;
using Unity.Jobs;

namespace Vehicles.World;

internal struct ComputeWinterCostsJob : IJobFor
{
  public required int ticksAbs;
  public required NativeArray<float> winter;

  public void Execute(int index)
  {
    // As long as we capture and pass TicksAbs before the job is scheduled, winter grid calcs
    // can be done asynchronously.
    winter[index] = WinterPathingHelper.GetWinterPercent(index, ticksAbs: ticksAbs);
  }
}
