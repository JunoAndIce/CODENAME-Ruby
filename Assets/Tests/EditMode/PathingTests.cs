using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// What the original game's enemies ask of the grid beyond walking: floods measured from a point (reach, hearing, firing
/// spots), ground collected and resolved inside an area (searches), and whether one point reaches another. Each test
/// builds its own floor (TestFloor) far from the open level and closes it after.
/// </summary>
public class PathingTests
{
    private TestFloor _floor;

    [SetUp]
    public void SetUp() => _floor = new TestFloor();

    [TearDown]
    public void TearDown() => _floor.Dispose();

    private FlowField FloodAt(float x, float z, PropRule rule)
    {
        var field = new FlowField(_floor.Grid, rule, null);
        field.Flood(_floor.At(x, z), _floor.Grid.MaxFlowDistance);
        return field;
    }

    // A closed room: walls on all four sides of a 4 m square round the floor's centre.
    private void SealedRoom()
    {
        _floor.Wall(0f, 2.5f, 6f, 1f);
        _floor.Wall(0f, -2.5f, 6f, 1f);
        _floor.Wall(2.5f, 0f, 1f, 6f);
        _floor.Wall(-2.5f, 0f, 1f, 6f);
    }

    [Test]
    public void FlatDistanceIgnoresHeight()
    {
        Assert.AreEqual(5f, VelocityUtil.FlatDistance(new Vector3(0f, 0f, 0f), new Vector3(3f, 10f, 4f)), 1e-4f);
    }

    [Test]
    public void FloodMeasuresPathLengthOnOpenFloor()
    {
        _floor.Bake();
        Assert.IsTrue(FloodAt(-5f, 0f, PropRule.Careful).TryGetDistance(_floor.At(5f, 0f), out float metres));
        Assert.AreEqual(10f, metres, _floor.Grid.CellSize);
    }

    [Test]
    public void FloodGoesRoundAWall()
    {
        // A wall across the floor with a gap at the top: the way from one side to the other runs up to the gap and back.
        _floor.Wall(0f, -2f, 1f, 16f);
        _floor.Bake();
        Assert.IsTrue(FloodAt(-3f, -5f, PropRule.Careful).TryGetDistance(_floor.At(3f, -5f), out float metres));
        Assert.Greater(metres, 20f, "straight across is 6 m; round by the gap is over 20");
    }

    [Test]
    public void FloodDoesNotReachSealedGround()
    {
        SealedRoom();
        _floor.Bake();
        FlowField field = FloodAt(-7f, -7f, PropRule.Careful);
        Assert.IsTrue(field.HasGoal);
        Assert.IsFalse(field.TryGetDistance(_floor.At(0f, 0f), out _), "the room's middle is cut off");
    }

    [Test]
    public void FloodSnapsAGoalInAThinWallToGroundBeside()
    {
        _floor.Wall(0f, 0f, 0.25f, 20f);
        _floor.Bake();
        FlowField field = FloodAt(0f, 0f, PropRule.Careful);
        Assert.IsTrue(field.HasGoal);
        Assert.IsTrue(field.TryGetDistance(_floor.At(2f, 0f), out _));
    }

    [Test]
    public void FloodHasNoGoalDeepInsideABlock()
    {
        // Fight.PocketReach warns on this rather than reading every enemy as cut off.
        _floor.Wall(0f, 0f, 6f, 6f);
        _floor.Bake();
        FlowField field = FloodAt(0f, 0f, PropRule.Forceful);
        Assert.IsFalse(field.HasGoal);
        Assert.IsFalse(field.TryGetDistance(_floor.At(6f, 6f), out _));
    }

    [Test]
    public void EveryFloodBumpsTheGeneration()
    {
        _floor.Bake();
        FlowField field = _floor.Grid.FloodFrom(_floor.At(0f, 0f), 10f);
        int first = field.Generation;
        Assert.AreSame(field, _floor.Grid.FloodFrom(_floor.At(1f, 0f), 10f), "FloodFrom hands back the grid's one scratch field");
        Assert.AreNotEqual(first, field.Generation, "a holder tells by the generation that someone flooded since");
    }

    [Test]
    public void FloodFromStopsAtItsBound()
    {
        _floor.Bake();
        FlowField field = _floor.Grid.FloodFrom(_floor.At(-6f, 0f), 5f);
        Assert.IsTrue(field.TryGetDistance(_floor.At(-2f, 0f), out _));
        Assert.IsFalse(field.TryGetDistance(_floor.At(4f, 0f), out _), "10 m away is past a 5 m bound");
    }

    [Test]
    public void CollectReachedGivesEachPointItsMetres()
    {
        _floor.Bake();
        FlowField field = _floor.Grid.FloodFrom(_floor.At(0f, 0f), 2f);
        var points = new List<Vector3> { Vector3.zero };
        var metres = new List<float> { 99f };
        field.CollectReached(points, metres);
        Assert.Greater(points.Count, 1);
        Assert.AreEqual(points.Count, metres.Count, "one distance per point, and both lists cleared first");
        for (int i = 0; i < points.Count; i++) Assert.LessOrEqual(metres[i], 2f + _floor.Grid.CellSize);
    }

    [Test]
    public void CollectGroundNeverCrossesAWall()
    {
        _floor.Wall(0f, 0f, 1f, 20f);
        _floor.Bake();
        var points = new List<Vector3>();
        GridArea circle = GridArea.Circle(_floor.At(-2f, 0f), 4f);
        Assert.IsTrue(_floor.Grid.CollectGround(_floor.At(-2f, 0f), 1f, circle.Contains, PropRule.Careful, points));
        Assert.Greater(points.Count, 4);
        foreach (Vector3 point in points)
            Assert.Less(point.x, TestFloor.Origin.x, "a point past the wall came through it");
    }

    [Test]
    public void CollectGroundRefusesAStartInAWall()
    {
        _floor.Wall(0f, 0f, 2f, 2f);
        _floor.Bake();
        var points = new List<Vector3> { Vector3.zero };
        Assert.IsFalse(_floor.Grid.CollectGround(_floor.At(0f, 0f), 1f, _ => true, PropRule.Careful, points));
        Assert.AreEqual(0, points.Count);
    }

    [Test]
    public void ResolveAreaStandsOnTheWalkersSideOfABlockedCentre()
    {
        _floor.Wall(0f, 0f, 1f, 1f);
        _floor.Bake();
        GridArea area = GridArea.Circle(_floor.At(0f, 0f), 2f);
        Assert.IsTrue(_floor.Grid.ResolveArea(area, _floor.At(-6f, 0f), PropRule.Careful, out _, out Vector3 spot));
        Assert.Less(spot.x, TestFloor.Origin.x, "the walker comes from the west, so the spot is on the west side");
        Assert.IsTrue(area.Contains(spot));
    }

    [Test]
    public void ReachesOnlyGroundJoinedToTheStart()
    {
        SealedRoom();
        _floor.Bake();
        Assert.IsTrue(_floor.Grid.Reaches(_floor.At(-7f, -7f), _floor.At(7f, 7f), PropRule.Careful));
        Assert.IsFalse(_floor.Grid.Reaches(_floor.At(-7f, -7f), _floor.At(0f, 0f), PropRule.Careful));
    }
}
