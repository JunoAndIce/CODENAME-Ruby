using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>The level plan's geometry: outlines, wall runs, room lookup and snapping, all in quarter-metre ticks.</summary>
public class LevelGeometryTests
{
    private readonly List<LevelPlan> _plans = new();

    private LevelPlan Plan(params LevelRoom[] rooms)
    {
        LevelPlan plan = ScriptableObject.CreateInstance<LevelPlan>();
        _plans.Add(plan);
        foreach (LevelRoom room in rooms)
        {
            room.Id = plan.NextId();
            plan.Rooms.Add(room);
        }
        return plan;
    }

    private static LevelRoom Room(int x, int z, int w, int h) => new() { Name = $"Room {x},{z}", Rects = { new RectInt(x, z, w, h) } };

    [TearDown]
    public void DestroyPlans()
    {
        foreach (LevelPlan plan in _plans) Object.DestroyImmediate(plan);
        _plans.Clear();
    }

    [Test]
    public void Segments_TwoRoomsSharingAnEdge_ShareOneWall()
    {
        // 32 + 32 outline segments, 8 of them shared.
        LevelPlan plan = Plan(Room(0, 0, 8, 8), Room(8, 0, 8, 8));
        Assert.AreEqual(56, LevelGeometry.Segments(plan).Count);
    }

    [Test]
    public void Segments_TwoRectsOfOneRoom_HaveNoWallBetweenThem()
    {
        LevelRoom l = Room(0, 0, 8, 4);
        l.Rects.Add(new RectInt(0, 4, 4, 4));
        // The L's outline: 8 + 4 + 4 + 4 + 4 + 8.
        Assert.AreEqual(32, LevelGeometry.Segments(Plan(l)).Count);
    }

    [Test]
    public void Segments_FreeWallOnARoomsEdge_IsNotCountedTwice()
    {
        LevelPlan plan = Plan(Room(0, 0, 8, 8));
        plan.Walls.Add(new LevelWall { AlongX = true, At = 0, From = 4, To = 12 });
        Assert.AreEqual(36, LevelGeometry.Segments(plan).Count);
    }

    [Test]
    public void Runs_SplitWherePaintChangesKind()
    {
        LevelPlan plan = Plan(Room(0, 0, 16, 8));
        for (int x = 4; x < 8; x++) plan.Paints.Add(new WallPaint { X = x, Z = 0, AlongX = true, Kind = WallKind.Glass });
        List<WallRun> south = LevelGeometry.Runs(plan).Where(r => r.AlongX && r.At == 0).OrderBy(r => r.From).ToList();
        CollectionAssert.AreEqual(new[] { (0, 4, WallKind.Solid), (4, 8, WallKind.Glass), (8, 16, WallKind.Solid) },
            south.Select(r => (r.From, r.To, r.Kind)));
    }

    [Test]
    public void Runs_OuterWall_IsOnTheVoid_SharedWallIsNot()
    {
        LevelPlan plan = Plan(Room(0, 0, 8, 8), Room(8, 0, 8, 8));
        List<WallRun> runs = LevelGeometry.Runs(plan);
        Assert.IsTrue(runs.Single(r => !r.AlongX && r.At == 0).OnVoid);
        Assert.IsFalse(runs.Single(r => !r.AlongX && r.At == 8).OnVoid);
    }

    [Test]
    public void Runs_WallOntoAnOutsideRoom_FacesOutsideButIsNotOnTheVoid()
    {
        LevelRoom street = Room(8, 0, 8, 8);
        street.Outside = true;
        WallRun shared = LevelGeometry.Runs(Plan(Room(0, 0, 8, 8), street)).Single(r => !r.AlongX && r.At == 8);
        Assert.IsTrue(shared.FacesOutside);
        Assert.IsFalse(shared.OnVoid);
    }

    [Test]
    public void RoomAt_FindsTheLShapedRoomInItsSecondRect()
    {
        LevelRoom l = Room(0, 0, 8, 4);
        l.Rects.Add(new RectInt(0, 4, 4, 4));
        LevelPlan plan = Plan(l);
        Assert.AreSame(l, LevelGeometry.RoomAt(plan, new Vector2(0.5f, 1.5f)));
        Assert.IsNull(LevelGeometry.RoomAt(plan, new Vector2(1.5f, 1.5f)), "the notch is outside the room");
    }

    [Test]
    public void Overlaps_NamesTheRoomInTheWay_TouchingIsNotOverlapping()
    {
        LevelPlan plan = Plan(Room(0, 0, 8, 8));
        Assert.IsTrue(LevelGeometry.Overlaps(plan, new RectInt(4, 4, 8, 8), -1, out LevelRoom other));
        Assert.AreSame(plan.Rooms[0], other);
        Assert.IsFalse(LevelGeometry.Overlaps(plan, new RectInt(8, 0, 8, 8), -1, out _));
    }

    [Test]
    public void Bounds_CoverRoomsWallsAndEverythingPlaced()
    {
        LevelPlan plan = Plan(Room(0, 0, 8, 8));
        plan.Walls.Add(new LevelWall { AlongX = false, At = 12, From = 0, To = 4 });
        plan.Enemies.Add(new LevelEnemy { Position = new Vector2(-1.1f, 1f) });
        // The post at -1.1 m lies in tick -5, and the free wall ends the plan at tick 12.
        Assert.AreEqual(new RectInt(-5, 0, 17, 8), LevelGeometry.Bounds(plan));
    }

    [TestCase(1.37f, SnapMode.Half, 1.5f)]
    [TestCase(1.37f, SnapMode.Quarter, 1.25f)]
    [TestCase(1.37f, SnapMode.Free, 1.37f)]
    [TestCase(-1.37f, SnapMode.Half, -1.5f)]
    public void Snap_RoundsToTheMode(float metres, SnapMode mode, float expected)
        => Assert.AreEqual(expected, LevelGeometry.Snap(metres, mode), 1e-4f);
}
