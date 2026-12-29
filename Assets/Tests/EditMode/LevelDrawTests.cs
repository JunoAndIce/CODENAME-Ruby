using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>What the drawing modes work out from the mouse, and the edits only they make.</summary>
public class LevelDrawTests
{
    private LevelPlan _plan;

    [SetUp]
    public void SetUp()
    {
        _plan = ScriptableObject.CreateInstance<LevelPlan>();
        // 10 x 5 m, its south-west corner at the origin.
        Assert.IsTrue(LevelEdits.AddRoom(_plan, new RectInt(0, 0, 40, 20), "Lobby", out _, out string why), why);
    }

    [TearDown]
    public void TearDown()
    {
        Undo.ClearUndo(_plan);
        Object.DestroyImmediate(_plan);
    }

    private bool Near(float x, float z, bool? alongX, out WallRun wall) =>
        LevelGeometry.WallNear(LevelGeometry.Runs(_plan), new Vector2(x, z), 0.5f, alongX, out wall);

    [Test]
    public void WallNear_TakesTheNearestWithinReach()
    {
        Assert.IsTrue(Near(5f, 0.3f, null, out WallRun south));
        Assert.IsTrue(south.AlongX);
        Assert.AreEqual(0, south.At);
        Assert.IsTrue(Near(9.8f, 0.3f, null, out WallRun east));
        Assert.IsFalse(east.AlongX);
        Assert.AreEqual(40, east.At);
        Assert.IsFalse(Near(5f, 2.5f, null, out _));
    }

    [Test]
    public void WallNear_AskedForOneDirection_IgnoresTheOther()
    {
        Assert.IsTrue(Near(9.8f, 0.3f, true, out WallRun wall));
        Assert.IsTrue(wall.AlongX);
        Assert.IsFalse(Near(9.8f, 2.5f, true, out _));
    }

    [Test]
    public void WallNear_PastAWallsEnd_CountsTheGap()
    {
        Assert.IsTrue(Near(-0.4f, 0f, true, out _));
        Assert.IsFalse(Near(-0.6f, 0f, true, out _));
    }

    // A click there chooses the doorway rather than being refused for landing on one.
    [Test]
    public void OpeningOn_FindsTheOneUnderThatPartOfTheWall()
    {
        Assert.IsTrue(LevelEdits.AddOpening(_plan, true, 0, 8, 16, OpeningKind.Doorway, out LevelOpening door, out string why), why);
        Assert.IsTrue(Near(3f, 0.3f, true, out WallRun south));
        Assert.AreSame(door, LevelGeometry.OpeningOn(_plan, south, 3f));
        Assert.IsNull(LevelGeometry.OpeningOn(_plan, south, 4.5f), "beside it");
        Assert.IsTrue(Near(3f, 4.8f, true, out WallRun north));
        Assert.IsNull(LevelGeometry.OpeningOn(_plan, north, 3f), "on the wall across the room");
    }

    [Test]
    public void DrawWall_OnOpenFloor_BuildsOneOfThatKind_InOneUndoStep()
    {
        Assert.IsTrue(LevelEdits.DrawWall(_plan, true, 10, 30, 10, WallKind.Glass, out string why), why);
        LevelWall wall = _plan.Walls.Single();
        Assert.AreEqual((10, 10, 30), (wall.At, wall.From, wall.To));
        Assert.AreEqual(WallKind.Glass, LevelGeometry.Runs(_plan).Single(run => run.At == 10).Kind);
        Undo.PerformUndo();
        Assert.AreEqual(0, _plan.Walls.Count);
        Assert.AreEqual(0, _plan.Paints.Count);
    }

    [Test]
    public void DrawWall_AlongAWall_PaintsIt_AndAddsNone()
    {
        Assert.IsTrue(LevelEdits.DrawWall(_plan, true, 0, 4, 12, WallKind.Frosted, out string why), why);
        Assert.AreEqual(0, _plan.Walls.Count);
        Assert.AreEqual(8, _plan.Paints.Count(paint => paint.Kind == WallKind.Frosted));
    }

    [TestCase(WallKind.Solid)]
    [TestCase(WallKind.Glass)]
    public void DrawWall_PastAWallsEnd_PaintsTheWall_AndSaysWhatItLeftOut(WallKind kind)
    {
        Assert.IsTrue(LevelEdits.DrawWall(_plan, true, 0, 32, 52, kind, out string why));
        StringAssert.Contains("3 m", why);
        Assert.AreEqual(0, _plan.Walls.Count);
        Assert.AreEqual(kind == WallKind.Glass ? 8 : 0, _plan.Paints.Count);
    }

    [Test]
    public void DrawWall_OpenWhereThereIsNone_IsRefused()
    {
        int before = _plan.Revision;
        Assert.IsFalse(LevelEdits.DrawWall(_plan, true, 10, 10, 30, WallKind.Open, out string why));
        StringAssert.Contains("no wall there to open", why);
        Assert.AreEqual(before, _plan.Revision);
    }

    [Test]
    public void DrawWall_WithNoLength_IsRefused() =>
        Assert.IsFalse(LevelEdits.DrawWall(_plan, true, 0, 10, 10, WallKind.Glass, out _));

    [Test]
    public void AddItem_Mirrored_KeepsIt() => Assert.IsTrue(LevelEdits.AddItem(_plan, "desk", Vector2.one, 90f, true).Mirror);

    [Test]
    public void RoutePoints_AreAddedAndTakenBackInOrder()
    {
        LevelEnemy enemy = LevelEdits.AddEnemy(_plan, EnemyKind.Officer, Vector2.one, 0f);
        _plan.Dirty = LevelGroups.None;
        LevelEdits.AddRoutePoint(_plan, enemy, new Vector2(2f, 1f));
        LevelEdits.AddRoutePoint(_plan, enemy, new Vector2(3f, 1f));
        Assert.AreEqual(LevelGroups.Enemies, _plan.Dirty);
        Assert.IsTrue(LevelEdits.RemoveLastRoutePoint(_plan, enemy, out _));
        CollectionAssert.AreEqual(new[] { new Vector2(2f, 1f) }, _plan.Enemies.Single().Route);
        Undo.PerformUndo();
        Assert.AreEqual(2, _plan.Enemies.Single().Route.Count);
    }

    [Test]
    public void RemoveLastRoutePoint_FromNone_IsRefused_AndKeepsTheEnemy()
    {
        LevelEnemy enemy = LevelEdits.AddEnemy(_plan, EnemyKind.Officer, Vector2.one, 0f);
        Assert.IsFalse(LevelEdits.RemoveLastRoutePoint(_plan, enemy, out string why));
        StringAssert.Contains("no route", why);
        Assert.AreEqual(1, _plan.Enemies.Count);
    }

    // A tint drawn over the same floor twice would look like another state there.
    [Test]
    public void Apart_CoversTheSameFloor_OnlyOnce()
    {
        var rects = new List<RectInt> { new(0, 0, 40, 20), new(30, 10, 20, 30), new(5, 5, 4, 4), new(0, 15, 60, 10) };
        List<RectInt> apart = LevelDrawing.Apart(rects);
        for (int x = -1; x < 61; x++)
            for (int z = -1; z < 41; z++)
            {
                var cell = new Vector2Int(x, z);
                Assert.AreEqual(rects.Any(rect => rect.Contains(cell)) ? 1 : 0, apart.Count(rect => rect.Contains(cell)), $"{cell}");
            }
    }

    [Test]
    public void EveryState_HasAButton() => Assert.DoesNotThrow(() =>
    {
        foreach (RoomState state in System.Enum.GetValues(typeof(RoomState))) LevelStatePanel.Describe(new LevelRoom { State = state });
    });

    [Test]
    public void NextRoomName_TakesTheFirstNumberFree()
    {
        Assert.AreEqual("Room 1", LevelEdits.NextRoomName(_plan));
        LevelEdits.AddRoom(_plan, new RectInt(0, 20, 8, 8), "Room 1", out _, out _);
        LevelEdits.AddRoom(_plan, new RectInt(8, 20, 8, 8), "Room 3", out _, out _);
        Assert.AreEqual("Room 2", LevelEdits.NextRoomName(_plan));
    }
}
