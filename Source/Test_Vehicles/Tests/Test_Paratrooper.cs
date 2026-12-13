using System.Collections;
using DevTools.Testing;
using RimWorld;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestDescription("Paratrooper landing cell selection and recovery after a failed drop.")]
internal sealed class Test_Paratrooper : IMapGeneration
{
  private Map map;
  private IntVec3 dropCenter;
  private Pawn pawn;
  private IAirDroppable paratrooper;

  MapGenerationSettings IMapGeneration.MapGenerationSettings { get; } = new();

  [SetUp]
  private void SetUp()
  {
    map = Find.CurrentMap;
    Assert.AreEqual(Faction.OfPlayer, map.ParentFaction);
    dropCenter = map.Center;
    pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
    paratrooper = new Paratrooper(pawn) { TimeToEnter = 1 /* ms */ };
  }

  [TearDown]
  private void TearDown()
  {
    if (pawn != null)
    {
      if (pawn.holdingOwner?.Owner is AirdropSkyfaller { Destroyed: false } skyfaller)
      {
        skyfaller.Destroy();
      }
      if (Find.WorldPawns.Contains(pawn))
      {
        Find.WorldPawns.RemovePawn(pawn);
      }
      if (!pawn.Destroyed && !pawn.Discarded)
      {
        pawn.Destroy();
      }
      pawn = null;
    }
  }

  [Test]
  [TestDescription("TryDropAt succeeds in an open drop zone.")]
  private void DropInOpenZone()
  {
    SetDropZoneRoof(null);

    Expect.IsTrue(paratrooper.TryDropAt(map, dropCenter, angle: 0f));
  }

  [Test]
  [TestDescription("A friendly paratrooper uses the open cell beside a roofed drop target.")]
  private void DropBesideRoof()
  {
    SetDropZoneRoof(RoofDefOf.RoofConstructed);
    IntVec3 openCell = dropCenter + IntVec3.East;
    map.roofGrid.SetRoof(openCell, null);

    Assert.IsTrue(paratrooper.TryDropAt(map, dropCenter, angle: 0f));

    AirdropSkyfaller skyfaller = pawn.holdingOwner?.Owner as AirdropSkyfaller;
    Expect.AreEqual(openCell, skyfaller?.Position ?? IntVec3.Invalid);
  }

  [Test]
  [TestDescription("TryDropAt fails when every cell within DropRadii has a roof the paratrooper cannot punch through.")]
  private void RejectFullyRoofedZone()
  {
    SetDropZoneRoof(RoofDefOf.RoofConstructed);

    Expect.IsFalse(paratrooper.TryDropAt(map, dropCenter, angle: 0f));
  }

  [Test]
  [TestDescription("TryDropAt rejects a hostile raider when every cell within DropRadii has a constructed roof.")]
  private void RejectHostileRaiderInFullyRoofedZone()
  {
    Faction hostileFaction = new() { def = new FactionDef { isPlayer = false } };
    try
    {
      hostileFaction.SetRelation(new FactionRelation
      {
        other = map.ParentFaction,
        kind = FactionRelationKind.Hostile
      });
      pawn.SetFactionDirect(hostileFaction);
      Assert.IsTrue(pawn.Faction.HostileTo(map.ParentFaction));
      DebugHelper.DestroyArea(CellRect.CenteredOn(dropCenter, 1), map, TerrainDefOf.Concrete);
      map.fogGrid.ClearAllFog();
      SetDropZoneRoof(RoofDefOf.RoofConstructed);

      Expect.IsFalse(paratrooper.TryDropAt(map, dropCenter, angle: 0f));
    }
    finally
    {
      pawn.SetFactionDirect(Faction.OfPlayer);
      hostileFaction.RemoveAllRelations();
    }
  }

  [Test]
  [TestDescription("OnFailureToDrop brings the paratrooper in at a reachable map edge.")]
  private IEnumerator EnterAtMapEdge()
  {
    using ScopeEntity colonist = new(SpawnColonyPawn());
    map.fogGrid.ClearAllFog();

    paratrooper.OnFailureToDrop(map, dropCenter);
    yield return null;

    Expect.IsTrue(pawn.Spawned && pawn.Position.OnEdge(map));
  }

  [Test]
  [TestDescription("OnFailureToDrop passes the paratrooper to the world when all edge cells are fogged.")]
  private IEnumerator PassToWorldWithoutEdgeCell()
  {
    using ScopeEntity colonist = new(SpawnColonyPawn());
    foreach (IntVec3 cell in CellRect.WholeMap(map).EdgeCells)
    {
      map.fogGrid.Refog(CellRect.SingleCell(cell));
    }

    paratrooper.OnFailureToDrop(map, dropCenter);
    yield return null;

    Expect.IsTrue(Find.WorldPawns.Contains(pawn));
  }

  private void SetDropZoneRoof(RoofDef roof)
  {
    foreach (IntVec3 cell in CellRect.CenteredOn(dropCenter, paratrooper.DropRadii))
    {
      map.roofGrid.SetRoof(cell, roof);
    }
  }

  private Thing SpawnColonyPawn()
  {
    Pawn colonist = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
    return GenSpawn.Spawn(colonist, dropCenter, map);
  }
}
