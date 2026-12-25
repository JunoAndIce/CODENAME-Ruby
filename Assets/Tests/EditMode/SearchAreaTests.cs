using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The one-spot search area (spec 2026-12-16-searches-without-jobs, "What a room search covers"): a spot in a room holding
/// no rooms searches that room whole and nothing outside it; anywhere else, the ground round the spot, stopping at the
/// doorways of rooms, so a shot in a corridor doesn't send its hearers through every office along it.
/// </summary>
public class SearchAreaTests
{
    private TestFloor floor;
    private Room room;
    private Func<Vector3, Room> leafRoomAt;

    [SetUp]
    public void SetUp()
    {
        floor = new TestFloor(size: 30f);
        room = floor.RoomWithCorridor();
        leafRoomAt = p => room.Contains(p) && PathGrid.At(p) == floor.Grid ? room : null;
    }

    [TearDown]
    public void TearDown() => floor.Dispose();

    [Test]
    public void SpotInARoomMarksThatRoomWhole()
    {
        var area = new SearchArea(floor.At(2f, 2f), 6f, leafRoomAt);
        Assert.That(area.Rooms, Is.EqualTo(new[] { room }));
        Assert.That(area.HasGround, Is.True);
        Assert.That(area.Ground.All(p => room.Contains(p)), Is.True, "nothing outside the room");
        Assert.That(area.Ground.Any(p => VelocityUtil.FlatDistance(p, floor.At(-2.5f, -2.5f)) < 1.5f), Is.True, "its far corner");
        Assert.That(area.Contains(floor.At(-2.5f, 2.5f)), Is.True);
        Assert.That(area.Contains(floor.At(0f, -6f)), Is.False, "the corridor");
    }

    [Test]
    public void SpotInACorridorTakesInARoomWhoseDoorIsNear()
    {
        var area = new SearchArea(floor.At(0f, -5f), 6f, leafRoomAt);
        Assert.That(area.Rooms, Is.EqualTo(new[] { room }));
        Assert.That(area.HasGround, Is.True);
        Assert.That(area.Ground.Any(p => VelocityUtil.FlatDistance(p, floor.At(2.5f, 2.5f)) < 1.5f), Is.True, "the room's far corner, past the circle");
        Assert.That(area.Contains(floor.At(2.5f, 2.5f)), Is.True);
        Assert.That(area.RoomOf(floor.At(2.5f, 2.5f)), Is.SameAs(room));
        Assert.That(area.Contains(floor.At(0f, -8f)), Is.True, "the corridor");
        Assert.That(area.RoomOf(floor.At(0f, -8f)), Is.Null, "the corridor is open ground");
    }

    [Test]
    public void SpotInACorridorLeavesARoomWhoseDoorIsFar()
    {
        var area = new SearchArea(floor.At(0f, -10f), 6f, leafRoomAt);
        Assert.That(area.Rooms, Is.Empty);
        Assert.That(area.HasGround, Is.True);
        Assert.That(area.Ground.Any(p => room.Contains(p)), Is.False, "the flood didn't go through the door");
        Assert.That(area.Contains(floor.At(0f, -1f)), Is.False, "inside the room");
    }

    [Test]
    public void SpotOffEveryGridHasNoGroundAndContainsNothing()
    {
        var area = new SearchArea(new Vector3(-9000f, 0f, -9000f), 6f, leafRoomAt);
        Assert.That(area.HasGround, Is.False);
        Assert.That(area.Contains(new Vector3(-9000f, 0f, -9000f)), Is.False);
    }
}

/// <summary>
/// An area holds only ground its flood reached (spec 2026-12-16-searches-without-jobs, "Sharing by place"): a spot in a
/// parallel corridor, within the circle but behind a wall, is somewhere else, so a search there isn't handed to a record
/// whose searchers would clear the wrong corridor.
/// </summary>
public class SearchAreaAcrossWallTests
{
    private TestFloor floor;

    [SetUp]
    public void SetUp()
    {
        floor = new TestFloor(size: 30f);
        floor.Wall(0f, 0f, 0.3f, 20f);
        floor.Bake();
    }

    [TearDown]
    public void TearDown() => floor.Dispose();

    [Test]
    public void PointBehindAWallWithinTheCircleIsNotContained()
    {
        var area = new SearchArea(floor.At(-2f, 0f), 6f, _ => null);
        Assert.That(area.Contains(floor.At(-2f, 4f)), Is.True, "the spot's own corridor");
        Assert.That(area.Contains(floor.At(2f, 0f)), Is.False, "the corridor behind the wall");
        Assert.That(area.Contains(floor.At(0.4f, 0f)), Is.False, "hugging the far side of the wall");
    }
}
