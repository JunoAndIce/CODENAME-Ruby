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
    public void SpotInACorridorStopsAtTheRoomsDoorway()
    {
        var area = new SearchArea(floor.At(0f, -5f), 6f, leafRoomAt);
        Assert.That(area.Rooms, Is.Empty);
        Assert.That(area.HasGround, Is.True);
        Assert.That(area.Ground.Any(p => room.Contains(p)), Is.False, "the flood didn't go through the door");
        Assert.That(area.Contains(floor.At(0f, -1f)), Is.False, "inside the room, though within the circle");
        Assert.That(area.Contains(floor.At(0f, -8f)), Is.True);
    }

    [Test]
    public void SpotOffEveryGridHasNoGroundAndContainsNothing()
    {
        var area = new SearchArea(new Vector3(-9000f, 0f, -9000f), 6f, leafRoomAt);
        Assert.That(area.HasGround, Is.False);
        Assert.That(area.Contains(new Vector3(-9000f, 0f, -9000f)), Is.False);
    }
}
