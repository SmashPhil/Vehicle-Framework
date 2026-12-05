using DevTools.Testing;
using SmashTools;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles.Tests;

[TestFixture(TestType.Playing)]
[TestCategory(TestCategoryNames.Pathing)]
[TestDescription("Vehicle room identity, grid membership, and aggregated region properties.")]
internal sealed class Test_VehicleRoom : RegionTestFixture
{
  [Test]
  [TestDescription("A newly constructed room has no members.")]
  private void ConstructorStartsEmpty()
  {
    Expect.IsEmpty(new VehicleRoom(Context.Def).Regions);
  }

  [Test]
  [TestDescription("MakeNew assigns a distinct ID to each room.")]
  private void MakeNewAssignsDistinctIds()
  {
    VehicleRoom first = MakeRoom();
    VehicleRoom second = MakeRoom();

    Expect.AreNotEqual(first.Id, second.Id);
  }

  [Test]
  [TestDescription("A room created for a pathing manager exposes that manager.")]
  private void MakeNewRemembersPathingManager()
  {
    Expect.ReferencesAreEqual<IPathingManager>(Context, MakeRoom().PathingManager);
  }

  [Test]
  [TestDescription("A room belongs to its pathing manager's map.")]
  private void MakeNewUsesPathingMap()
  {
    Expect.ReferencesAreEqual(Context.Map, MakeRoom().Map);
  }

  [Test]
  [TestDescription("An empty room has no region type.")]
  private void RegionTypeIsNoneWithoutMembers()
  {
    Expect.AreEqual(RegionType.None, MakeRoom().RegionType);
  }

  [Test]
  [TestDescription("An occupied room reports the type of its member region.")]
  private void RegionTypeComesFromMember()
  {
    VehicleRoom room = MakeRoom();
    room.AddRegion(new VehicleRegion { type = RegionType.Normal });

    Expect.AreEqual(RegionType.Normal, room.RegionType);
  }

  [Test]
  [TestDescription("Adding a region increments the room's region count.")]
  private void AddRegionIncreasesRegionCount()
  {
    VehicleRoom room = MakeRoom();
    room.AddRegion(new VehicleRegion());

    Expect.AreEqual(1, room.RegionCount);
  }

  [Test]
  [TestDescription("Adding the first region registers its room with the grid.")]
  private void FirstRegionRegistersRoom()
  {
    VehicleRoom room = MakeRoom();
    room.AddRegion(new VehicleRegion());

    Expect.IsTrue(Context.Grid.allRooms.Contains(room));
  }

  [Test]
  [TestDescription("Adding the same region twice leaves the room with one member.")]
  [ErrorsAllowed("Tried to add the same region twice to Room")]
  private void AddRegionRejectsDuplicate()
  {
    VehicleRoom room = MakeRoom();
    VehicleRegion member = Context.NewRegion(Context.Cell);
    room.AddRegion(member);

    room.AddRegion(member);

    Expect.AreEqual(1, room.RegionCount);
  }

  [Test]
  [TestDescription("Removing a member removes its entry from the room's region set.")]
  private void RemoveRegionDropsMember()
  {
    VehicleRoom room = MakeRoom();
    VehicleRegion removed = new();
    room.AddRegion(removed);
    room.AddRegion(new VehicleRegion());

    room.RemoveRegion(removed);

    Expect.IsFalse(room.Regions.Contains(removed));
  }

  [Test]
  [TestDescription("Removing the last member unregisters the room from its map grid.")]
  private void LastRegionUnregistersRoom()
  {
    Map map = Context.Map;
    if (DefDatabase<VehicleDef>.AllDefsListForReading is not { Count: > 0 } vehicleDefs)
    {
      Test.Skip("Room unregistration uses the live map grid and requires a loaded vehicle definition.");
      return;
    }
    VehicleDef def = vehicleDefs[0];
    VehiclePathingSystem pathing = map.GetCachedMapComponent<VehiclePathingSystem>();
    VehicleRegionGrid grid = pathing[def].VehicleRegionGridManager[RegionGridType.Normal];
    VehicleRoom room = VehicleRoom.MakeNew(pathing, def, RegionGridType.Normal);
    VehicleRegion member = new();
    room.AddRegion(member);
    try
    {
      room.RemoveRegion(member);

      Expect.IsFalse(grid.allRooms.Contains(room));
    }
    finally
    {
      grid.allRooms.Remove(room);
    }
  }

  [Test]
  [TestDescription("Removing the last member unregisters a room from the pathing manager that registered it.")]
  private void LastRegionUnregistersRoomFromItsPathingManager()
  {
    VehicleRoom room = MakeRoom();
    VehicleRegion member = new();
    room.AddRegion(member);

    room.RemoveRegion(member);

    Expect.IsFalse(Context.Grid.allRooms.Contains(room));
  }

  [Test]
  [TestDescription("A room touches the map edge when it contains an edge region.")]
  private void TouchesMapEdgeWithEdgeMember()
  {
    VehicleRoom room = MakeRoom();
    room.AddRegion(new VehicleRegion { touchesMapEdge = true });

    Expect.IsTrue(room.TouchesMapEdge);
  }

  [Test]
  [TestDescription("Removing the only edge region clears edge contact for the room.")]
  private void RemoveRegionUpdatesEdgeContact()
  {
    VehicleRoom room = MakeRoom();
    VehicleRegion edge = new() { touchesMapEdge = true };
    room.AddRegion(edge);
    room.AddRegion(new VehicleRegion());

    room.RemoveRegion(edge);

    Expect.IsFalse(room.TouchesMapEdge);
  }

  [Test]
  [TestDescription("CellCount totals the cells in every member region.")]
  private void CellCountSumsMembers()
  {
    VehicleRoom room = MakeRoom();
    room.AddRegion(Context.NewRegion(Context.Cell));
    room.AddRegion(Context.NewRegion(Context.Cell + IntVec3.North));

    Expect.AreEqual(2, room.CellCount);
  }

  [Test]
  [TestDescription("Adding a member invalidates a previously cached cell count.")]
  private void AddRegionInvalidatesCellCount()
  {
    VehicleRoom room = MakeRoom();
    Assert.AreEqual(0, room.CellCount);

    room.AddRegion(Context.NewRegion(Context.Cell));

    Expect.AreEqual(1, room.CellCount);
  }

  [Test]
  [TestDescription("Removing a member invalidates a previously cached cell count.")]
  private void RemoveRegionInvalidatesCellCount()
  {
    VehicleRoom room = MakeRoom();
    VehicleRegion removed = Context.NewRegion(Context.Cell);
    room.AddRegion(removed);
    room.AddRegion(Context.NewRegion(Context.Cell + IntVec3.North));
    Assert.AreEqual(2, room.CellCount);

    room.RemoveRegion(removed);

    Expect.AreEqual(1, room.CellCount);
  }

  [Test]
  [TestDescription("Drawing an empty room is safe when room debugging is enabled.")]
  private void DebugDrawEmptyRoom()
  {
    VehicleRoom room = MakeRoom();

    Expect.DoesNotThrow(() => room.DebugDraw(DebugRegionType.Rooms));
  }

  [Test]
  [TestDescription("A room's hash combines its identity and vehicle definition.")]
  private void GetHashCodeUsesRoomIdentityAndDef()
  {
    VehicleRoom room = new(Context.Def) { Id = 17 };

    Expect.AreEqual(Gen.HashCombineInt(room.Id, Context.Def.GetHashCode()), room.GetHashCode());
  }

  private VehicleRoom MakeRoom() => VehicleRoom.MakeNew(Context, Context.Def, RegionGridType.Normal);
}
