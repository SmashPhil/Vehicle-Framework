using System.Collections.Generic;
using JetBrains.Annotations;
using SmashTools.Collections;

namespace Vehicles;

public sealed class StatCache
{
  private readonly VehiclePawn vehicle;

  private readonly DefList<float, VehicleStatDef> cachedValues;
  private readonly DefList<bool, VehicleStatDef> dirty;

  public StatCache(VehiclePawn vehicle)
  {
    this.vehicle = vehicle;
    cachedValues = new DefList<float, VehicleStatDef>();
    dirty = new DefList<bool, VehicleStatDef>(true);
  }

  public bool IsDirty(VehicleStatDef statDef)
  {
    return dirty[statDef.DefIndex];
  }

  public float this[VehicleStatDef statDef]
  {
    get
    {
      if (dirty[statDef.DefIndex])
      {
        RecacheFor(statDef);
      }
      return cachedValues[statDef.DefIndex];
    }
  }

  public void MarkDirty(VehicleStatDef statDef)
  {
    dirty[statDef.DefIndex] = true;
  }

  /// <summary>
  /// Mark all stats dirty, will recache on next fetch
  /// </summary>
  public void Reset()
  {
    for (int i = 0; i < dirty.Length; i++)
    {
      dirty[i] = true;
    }
  }

  private void RecacheFor(VehicleStatDef statDef)
  {
    cachedValues[statDef.DefIndex] = statDef.Worker.GetValue(vehicle);
    dirty[statDef.DefIndex] = false;
  }

  [PublicAPI]
  public class EventLister
  {
    public VehicleStatDef statDef;
    public List<VehicleEventDef> eventDefs;
  }
}