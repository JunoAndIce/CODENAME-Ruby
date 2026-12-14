using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The grid, the flood and A* on small built floors: what the enemies' reach, firing spots and routes rest on. Each test
/// builds its own floor (TestFloor) far from the open level and closes it after.
/// </summary>
public class PathingTests
{
    private TestFloor _floor;

    [SetUp]
    public void SetUp() => _floor = new TestFloor();

    [TearDown]
    public void TearDown() => _floor.Dispose();

    [Test]
    public void OpenFloorIsWalkable()
    {
        _floor.Bake();
        Assert.IsTrue(_floor.IsWalkableAt(0f, 0f));
        Assert.IsTrue(_floor.IsWalkableAt(-8f, 7f));
    }

    [Test]
    public void WallBlocksTheCellsUnderIt()
    {
        _floor.Wall(0f, 0f, 1f, 20f);
        _floor.Bake();
        Assert.IsFalse(_floor.IsWalkableAt(0f, 3f), "a cell inside the wall");
        Assert.IsTrue(_floor.IsWalkableAt(2f, 3f), "a cell two metres off it");
    }

    [Test]
    public void FlatDistanceIgnoresHeight()
    {
        Assert.AreEqual(5f, PathGrid.FlatDistance(new Vector3(0f, 0f, 0f), new Vector3(3f, 10f, 4f)), 1e-4f);
    }

    [Test]
    public void FloodMeasuresPathLengthOnOpenFloor()
    {
        _floor.Bake();
        var field = new FlowField(_floor.Grid, PropRule.Careful);
        field.Flood(_floor.At(-5f, 0f));
        Assert.IsTrue(field.TryGetDistance(_floor.At(5f, 0f), out float metres));
        Assert.AreEqual(10f, metres, _floor.Grid.CellSize);
    }

    [Test]
    public void FloodGoesRoundAWall()
    {
        // A wall across the floor with a gap at the top: the way from one side to the other runs up to the gap and back.
        _floor.Wall(0f, -2f, 1f, 16f);
        _floor.Bake();
        var field = new FlowField(_floor.Grid, PropRule.Careful);
        field.Flood(_floor.At(-3f, -5f));
        Assert.IsTrue(field.TryGetDistance(_floor.At(3f, -5f), out float metres));
        Assert.Greater(metres, 20f, "straight across is 6 m; round by the gap is over 20");
    }

    [Test]
    public void FloodDoesNotReachSealedGround()
    {
        // A closed room: walls on all four sides of a 4 m square.
        _floor.Wall(0f, 2.5f, 6f, 1f);
        _floor.Wall(0f, -2.5f, 6f, 1f);
        _floor.Wall(2.5f, 0f, 1f, 6f);
        _floor.Wall(-2.5f, 0f, 1f, 6f);
        _floor.Bake();
        var field = new FlowField(_floor.Grid, PropRule.Careful);
        field.Flood(_floor.At(-7f, -7f));
        Assert.IsTrue(field.HasGoal);
        Assert.IsFalse(field.TryGetDistance(_floor.At(0f, 0f), out _), "the room's middle is cut off");
    }

    [Test]
    public void FloodSnapsAGoalInAThinWallToGroundBeside()
    {
        _floor.Wall(0f, 0f, 0.5f, 20f);
        _floor.Bake();
        var field = new FlowField(_floor.Grid, PropRule.Careful);
        field.Flood(_floor.At(0f, 0f));
        Assert.IsTrue(field.HasGoal);
        Assert.IsTrue(field.TryGetDistance(_floor.At(2f, 0f), out _));
    }

    [Test]
    public void FloodHasNoGoalDeepInsideABlock()
    {
        // Fight.PocketReach warns on this rather than reading every officer as cut off.
        _floor.Wall(0f, 0f, 6f, 6f);
        _floor.Bake();
        var field = new FlowField(_floor.Grid, PropRule.Forceful);
        field.Flood(_floor.At(0f, 0f));
        Assert.IsFalse(field.HasGoal);
        Assert.IsFalse(field.TryGetDistance(_floor.At(6f, 6f), out _));
    }

    [Test]
    public void PathfinderRoutesRoundAWallOnWalkableCells()
    {
        _floor.Wall(0f, -2f, 1f, 16f);
        _floor.Bake();
        var finder = new GridPathfinder(_floor.Grid);
        var path = new List<Vector3>();
        var clearances = new List<int>();
        Assert.IsTrue(_floor.Grid.WorldToCell(_floor.At(3f, -5f), out Vector2Int goal));

        Vector3 from = _floor.At(-3f, -5f);
        Assert.IsTrue(finder.FindPath(from, goal, PropRule.Careful, path, clearances));
        // The corners leave out the start: the first leg runs from it.
        float length = 0f;
        Vector3 last = from;
        for (int i = 0; i < path.Count; i++)
        {
            Assert.IsTrue(_floor.Grid.WorldToCell(path[i], out Vector2Int cell) && _floor.Grid.IsWalkable(cell), $"corner {i} at {path[i]} is on walkable ground");
            length += PathGrid.FlatDistance(last, path[i]);
            last = path[i];
        }
        Assert.Greater(length, 20f, "the route goes round by the gap");
    }

    [Test]
    public void PathfinderFindsNoWayIntoASealedRoom()
    {
        _floor.Wall(0f, 2.5f, 6f, 1f);
        _floor.Wall(0f, -2.5f, 6f, 1f);
        _floor.Wall(2.5f, 0f, 1f, 6f);
        _floor.Wall(-2.5f, 0f, 1f, 6f);
        _floor.Bake();
        var finder = new GridPathfinder(_floor.Grid);
        Assert.IsTrue(_floor.Grid.WorldToCell(_floor.At(0f, 0f), out Vector2Int goal));
        Assert.IsFalse(finder.FindPath(_floor.At(-7f, -7f), goal, PropRule.Careful, new List<Vector3>(), new List<int>()));
    }
}
