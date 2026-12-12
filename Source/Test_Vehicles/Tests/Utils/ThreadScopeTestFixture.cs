using System.Collections.Generic;
using CoreLib.Performance;
using DevTools.Testing;
using RimWorld;
using RimWorld.Planet;
using SmashTools;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

internal abstract class ThreadScopeTestFixture
{
  private readonly Dictionary<DedicatedThread, bool> initialSuspension = [];
  private MapParent additionalMapParent;

  protected Map TestMap { get; private set; }

  [SetUp]
  protected void SaveThreadStates()
  {
    TestMap = Find.CurrentMap;
    Assert.IsNotNull(TestMap);
    foreach (Map map in Find.Maps)
    {
      VehiclePathingSystem pathing = map.GetCachedMapComponent<VehiclePathingSystem>();
      Assert.IsTrue(pathing.ThreadAlive);
      initialSuspension.TryAdd(pathing.dedicatedThread, pathing.dedicatedThread.IsSuspended);
    }
  }

  [TearDown]
  protected void RestoreThreadStates()
  {
    try
    {
      if (additionalMapParent?.Map is { Disposed: false } map)
      {
        if (Find.CurrentMap == map)
        {
          Current.Game.CurrentMap = TestMap;
        }
        Current.Game.DeinitAndRemoveMap(map, false);
      }

      if (additionalMapParent is { Destroyed: false })
      {
        additionalMapParent.Destroy();
      }
    }
    finally
    {
      additionalMapParent = null;
      foreach ((DedicatedThread worker, bool suspended) in initialSuspension)
      {
        if (suspended)
        {
          worker.Suspend();
        }
        else
        {
          worker.Unsuspend();
        }
      }
      initialSuspension.Clear();
    }
  }

  protected Map GenerateSecondMap()
  {
    using GenStepWarningDisabler warnings = new();
    PlanetTile tile = TestUtils.FindValidTile(PlanetLayerDefOf.Surface, Faction.OfPlayer);
    Assert.IsTrue(tile.Valid);
    additionalMapParent = (MapParent)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.Camp);
    additionalMapParent.Tile = tile;
    additionalMapParent.SetFaction(Faction.OfPlayer);
    Find.WorldObjects.Add(additionalMapParent);
    Map map = MapGenerator.GenerateMap(new IntVec3(50, 1, 50), additionalMapParent,
      additionalMapParent.MapGeneratorDef);
    Assert.IsTrue(Find.Maps.Contains(map));
    Assert.AreNotEqual(TestMap, map);
    return map;
  }

  protected static void GetWorker(Map map, out DedicatedThread worker)
  {
    VehiclePathingSystem pathing = map.GetCachedMapComponent<VehiclePathingSystem>();
    Assert.IsTrue(pathing.ThreadAlive, "The map's dedicated thread must be alive.");
    worker = pathing.dedicatedThread;
  }
}
