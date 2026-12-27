using NUnit.Framework;
using UnityEngine;

/// <summary>LevelRoomView: a room's ways out, and the longest line across it.</summary>
public class LevelRoomViewTests
{
    private const float Thick = 0.3f;

    private AiFloor _ai;
    private AiScene _scene;

    [SetUp]
    public void SetUp()
    {
        _ai = new AiFloor(60f);
        _scene = new AiScene { Grid = _ai.Floor.Grid, Ruby = _ai.Ruby(-28f, -28f) };
        _scene.Enemies.Add(_ai.Officer(28f, 28f, 0f));
    }

    [TearDown]
    public void TearDown() => _ai.Dispose();

    // An 8 m square room at the centre. Its east side, at x = 4, is left to the test.
    private Room Square()
    {
        _ai.Floor.Wall(0f, 4f, 8f + Thick, Thick);
        _ai.Floor.Wall(0f, -4f, 8f + Thick, Thick);
        _ai.Floor.Wall(-4f, 0f, Thick, 8f + Thick);
        return Add(0f, 0f, 8f, 8f);
    }

    // A 24 by 4 m room at the centre, walled all round.
    private Room Long()
    {
        _ai.Floor.Wall(0f, 2f, 24f + Thick, Thick);
        _ai.Floor.Wall(0f, -2f, 24f + Thick, Thick);
        _ai.Floor.Wall(12f, 0f, Thick, 4f);
        _ai.Floor.Wall(-12f, 0f, Thick, 4f);
        return Add(0f, 0f, 24f, 4f);
    }

    private Room Add(float x, float z, float sizeX, float sizeZ)
    {
        Room room = _ai.Floor.AddRoom(x, z, sizeX, sizeZ);
        _scene.Rooms.Add(room);
        return room;
    }

    // The wall at x = 4 from one z to another.
    private void East(float from, float to) => _ai.Floor.Wall(4f, (from + to) * 0.5f, Thick, to - from);

    private LevelRoomView Of(Room room)
    {
        _ai.Floor.Bake();
        return LevelRoomView.Of(room, _scene);
    }

    private void IsNear(float x, float z, Vector3 at) => Assert.Less(VelocityUtil.FlatDistance(_ai.Floor.At(x, z), at), 1f, $"{at - TestFloor.Origin}");

    [Test]
    public void OneDoorway_IsOneWayOut()
    {
        Room room = Square();
        Add(8f, 0f, 8f, 8f);
        East(-4f, 1f);
        East(2.5f, 4f);
        LevelRoomView view = Of(room);
        Assert.AreEqual(1, view.WaysOut.Count);
        IsNear(4f, 1.75f, view.WaysOut[0]);
        Assert.IsTrue(view.IsDeadEnd);
    }

    [Test]
    public void TwoDoorwaysInOneWall_AreTwo()
    {
        Room room = Square();
        Add(8f, 0f, 8f, 8f);
        East(-4f, -3f);
        East(-1.5f, 1.5f);
        East(3f, 4f);
        LevelRoomView view = Of(room);
        Assert.AreEqual(2, view.WaysOut.Count);
        Assert.IsFalse(view.IsDeadEnd);
    }

    [Test]
    public void AnOpenSide_IsOneWayOut()
    {
        Room room = Square();
        Add(8f, 0f, 8f, 8f);
        LevelRoomView view = Of(room);
        Assert.AreEqual(1, view.WaysOut.Count);
        IsNear(4f, 0f, view.WaysOut[0]);
    }

    [Test]
    public void ADoorwayToNoRoom_IsNoWayOut()
    {
        Room room = Square();
        East(-4f, 1f);
        East(2.5f, 4f);
        LevelRoomView view = Of(room);
        Assert.IsTrue(_ai.Floor.IsWalkableAt(4f, 1.75f), "the doorway is open");
        Assert.IsEmpty(view.WaysOut);
    }

    [Test]
    public void ADoorwayToFloorInNoRoom_CountsWhenAnotherRoomIsPastIt()
    {
        Room room = Square();
        Add(12f, 0f, 8f, 8f);
        East(-4f, 1f);
        East(2.5f, 4f);
        LevelRoomView view = Of(room);
        Assert.AreEqual(1, view.WaysOut.Count);
        IsNear(4f, 1.75f, view.WaysOut[0]);
    }

    [Test]
    public void ADoorwayToAClosedPocket_IsNoWayOut()
    {
        Room room = Square();
        Add(12f, 0f, 8f, 8f);
        East(-4f, 1f);
        East(2.5f, 4f);
        _ai.Floor.Wall(6f, 4f, 4f + Thick, Thick);
        _ai.Floor.Wall(6f, -4f, 4f + Thick, Thick);
        _ai.Floor.Wall(8f, 0f, Thick, 8f + Thick);
        Assert.IsEmpty(Of(room).WaysOut);
    }

    [Test]
    public void Find_LeavesOutTheRoomTheOthersSitUnder()
    {
        // The builder lays one over the whole level, so every doorway would lead into it. Over a lone room it is the same size.
        Room level = _ai.Floor.AddRoom(0f, 0f, 8f, 8f), room = _ai.Floor.AddRoom(0f, 0f, 8f, 8f);
        CollectionAssert.AreEquivalent(new[] { level, room }, AiScene.Find().Rooms, "neither sits under the other");
        room.transform.SetParent(level.transform);
        CollectionAssert.AreEqual(new[] { room }, AiScene.Find().Rooms);
    }

    [Test]
    public void ACrateInTheDoorway_StillCounts()
    {
        Room room = Square();
        Add(8f, 0f, 8f, 8f);
        East(-4f, 1f);
        East(2.5f, 4f);
        _ai.Floor.Prop(4f, 1.75f, 1.4f, 1.4f, 200f);
        Assert.AreEqual(1, Of(room).WaysOut.Count);
    }

    [Test]
    public void LongRoom_ShowsItsLongestView()
    {
        LevelRoomView view = Of(Long());
        Assert.IsNotNull(view.LongView);
        Assert.Greater(view.LongView.Value.Metres, 22f);
        Assert.Less(view.LongView.Value.Metres, 24.4f);
    }

    [Test]
    public void LongRoom_WithAWallAcross_ShowsNone()
    {
        Room room = Long();
        _ai.Floor.Wall(0f, 0f, Thick, 4f);
        Assert.IsNull(Of(room).LongView, "each half is under View Range");
    }

    [Test]
    public void LongRoom_WithLowCoverAtOneEnd_IsSeenFromBehindIt()
    {
        // Ruby behind it is hidden from the far end, but an enemy behind it looks over it.
        Room room = Long();
        _ai.Floor.Block(9f, 0f, Thick, 4f, 0f, 1.25f);
        LevelRoomView view = Of(room);
        Assert.IsNotNull(view.LongView);
        Assert.Greater(view.LongView.Value.Metres, 22f);
        Assert.Greater(view.LongView.Value.From.x, _ai.Floor.At(9f, 0f).x);
    }

    [Test]
    public void SmallRoom_ShowsNone()
    {
        Room room = Add(0f, 0f, 6f, 6f);
        Assert.IsNull(Of(room).LongView);
    }

    [Test]
    public void WithoutRuby_WaysOutAreStillCounted()
    {
        Object.DestroyImmediate(_scene.Ruby.gameObject);
        _scene.Ruby = null;
        Room room = Add(0f, 0f, 24f, 4f);
        Add(20f, 0f, 16f, 4f);
        LevelRoomView view = Of(room);
        Assert.AreEqual(1, view.WaysOut.Count);
        Assert.IsNull(view.LongView, "there is no height to look at");
    }
}
