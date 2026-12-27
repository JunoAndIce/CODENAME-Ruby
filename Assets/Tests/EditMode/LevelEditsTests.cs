using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>Editing a level plan: each edit is one undo step, says why when it refuses, and marks what must be rebuilt.</summary>
public class LevelEditsTests
{
    private LevelPlan _plan;

    [SetUp]
    public void SetUp() => _plan = ScriptableObject.CreateInstance<LevelPlan>();

    [TearDown]
    public void TearDown()
    {
        // This plan's steps only: the tests may run in an Editor whose undo history someone still wants.
        Undo.ClearUndo(_plan);
        Object.DestroyImmediate(_plan);
    }

    private LevelRoom Add(int x, int z, int w, int h, string name = "Room")
    {
        Assert.IsTrue(LevelEdits.AddRoom(_plan, new RectInt(x, z, w, h), name, out LevelRoom room, out string why), why);
        return room;
    }

    private static LevelRef[] Refs(params LevelRef[] refs) => refs;
    private static LevelRef Ref(LevelRoom room) => new(LevelElement.Room, room.Id);
    private static LevelRef Ref(LevelItem item) => new(LevelElement.Item, item.Id);
    private static LevelRef Ref(LevelEnemy enemy) => new(LevelElement.Enemy, enemy.Id);

    private IEnumerable<int> GlassAlongX(int z) =>
        _plan.Paints.Where(p => p.AlongX && p.Z == z && p.Kind == WallKind.Glass).Select(p => p.X).OrderBy(x => x);

    [Test]
    public void AddRoom_RaisesRevisionAndMarksShell_UndoTakesItBack()
    {
        _plan.Dirty = LevelGroups.None;
        int before = _plan.Revision;
        Add(0, 0, 8, 8, "Lobby");
        Assert.AreEqual(before + 1, _plan.Revision);
        Assert.AreEqual(LevelGroups.Shell, _plan.Dirty);
        Undo.PerformUndo();
        Assert.AreEqual(0, _plan.Rooms.Count);
        Assert.AreEqual(before, _plan.Revision);
    }

    [Test]
    public void TwoEdits_AreTwoUndoSteps()
    {
        Add(0, 0, 8, 8);
        Add(8, 0, 8, 8);
        Undo.PerformUndo();
        Assert.AreEqual(1, _plan.Rooms.Count);
    }

    [Test]
    public void AddRoom_OverAnother_IsRefusedNamingIt()
    {
        Add(0, 0, 8, 8, "Lobby");
        int before = _plan.Revision;
        Assert.IsFalse(LevelEdits.AddRoom(_plan, new RectInt(4, 4, 8, 8), "B", out _, out string why));
        StringAssert.Contains("Lobby", why);
        Assert.AreEqual(before, _plan.Revision);
    }

    [Test]
    public void AddRect_NotTouchingTheRoom_IsRefused()
    {
        LevelRoom room = Add(0, 0, 8, 8);
        Assert.IsFalse(LevelEdits.AddRect(_plan, room, new RectInt(12, 0, 4, 4), out _));
        Assert.IsTrue(LevelEdits.AddRect(_plan, room, new RectInt(8, 0, 4, 4), out string why), why);
        Assert.AreEqual(2, room.Rects.Count);
    }

    [Test]
    public void CutRect_FromTheMiddleOfASide_LeavesTheRestOfTheFloor()
    {
        LevelRoom room = Add(0, 0, 12, 8);
        Assert.IsTrue(LevelEdits.CutRect(_plan, room, new RectInt(4, 0, 4, 4), out string why), why);
        Assert.AreEqual(12 * 8 - 16, room.Rects.Sum(r => r.width * r.height));
        Assert.IsNull(LevelGeometry.RoomAt(_plan, new Vector2(1.5f, 0.5f)));
        Assert.AreSame(room, LevelGeometry.RoomAt(_plan, new Vector2(1.5f, 1.5f)));
    }

    [Test]
    public void CutRect_OfTheWholeRoom_IsRefused()
    {
        LevelRoom room = Add(0, 0, 8, 8);
        Assert.IsFalse(LevelEdits.CutRect(_plan, room, new RectInt(-1, -1, 12, 12), out string why));
        StringAssert.Contains("delete", why.ToLowerInvariant());
        Assert.AreEqual(1, room.Rects.Count);
    }

    [Test]
    public void PaintWall_PaintsOnlyWhereThereIsWall_SolidTakesItOff()
    {
        Add(0, 0, 16, 16);
        LevelEdits.PaintWall(_plan, true, 0, 12, 20, WallKind.Glass);
        CollectionAssert.AreEqual(new[] { 12, 13, 14, 15 }, GlassAlongX(0));
        LevelEdits.PaintWall(_plan, true, 0, 12, 14, WallKind.Solid);
        CollectionAssert.AreEqual(new[] { 14, 15 }, GlassAlongX(0));
        Assert.AreEqual(2, _plan.Paints.Count);
    }

    [Test]
    public void AddWall_WhereThereIsWallAlready_IsRefused()
    {
        Add(0, 0, 16, 16);
        Assert.IsFalse(LevelEdits.AddWall(_plan, true, 0, 4, 8, out _));
        Assert.IsTrue(LevelEdits.AddWall(_plan, true, 8, 8, 4, out string why), why);
        Assert.AreEqual((4, 8), (_plan.Walls[0].From, _plan.Walls[0].To), "drawn backwards, it still runs forwards");
    }

    [Test]
    public void AddOpening_NarrowerThanOneAndAHalfMetres_IsRefused()
    {
        Add(0, 0, 16, 16);
        Assert.IsFalse(LevelEdits.AddOpening(_plan, true, 0, 4, 9, OpeningKind.Doorway, out _, out string why));
        StringAssert.Contains("1.5 m", why);
    }

    [Test]
    public void AddOpening_MustLieInOneRunThatIsntOpen()
    {
        Add(0, 0, 32, 16);
        LevelEdits.PaintWall(_plan, true, 0, 16, 24, WallKind.Open);
        Assert.IsTrue(LevelEdits.AddOpening(_plan, true, 0, 2, 10, OpeningKind.Doorway, out _, out string why), why);
        Assert.IsFalse(LevelEdits.AddOpening(_plan, true, 0, 12, 20, OpeningKind.Doorway, out _, out _), "across two runs");
        Assert.IsFalse(LevelEdits.AddOpening(_plan, true, 0, 16, 24, OpeningKind.Doorway, out _, out _), "on an open run");
        Assert.IsFalse(LevelEdits.AddOpening(_plan, true, 4, 2, 10, OpeningKind.Doorway, out _, out _), "off every wall");
        Assert.IsFalse(LevelEdits.AddOpening(_plan, true, 0, 6, 14, OpeningKind.Doorway, out _, out _), "over another opening");
        Assert.AreEqual(1, _plan.Openings.Count);
    }

    [Test]
    public void SetMarker_ASecondOfItsKind_MovesTheFirst()
    {
        LevelEdits.SetMarker(_plan, MarkerKind.Start, new Vector2(1f, 1f), 0f);
        LevelEdits.SetMarker(_plan, MarkerKind.Start, new Vector2(3f, 2f), 90f);
        Assert.AreEqual(1, _plan.Markers.Count);
        Assert.AreEqual(new Vector2(3f, 2f), _plan.Markers[0].Position);
        Assert.AreEqual(90f, _plan.Markers[0].Yaw);
    }

    [Test]
    public void Move_RoomCarriesItsPaintsAndOpenings()
    {
        LevelRoom room = Add(0, 0, 20, 16);
        LevelEdits.PaintWall(_plan, true, 0, 4, 8, WallKind.Glass);
        Assert.IsTrue(LevelEdits.AddOpening(_plan, true, 0, 10, 16, OpeningKind.Doorway, out LevelOpening door, out string why), why);
        Assert.IsTrue(LevelEdits.Move(_plan, Refs(Ref(room)), new Vector2Int(4, 0), new Vector2(1f, 0f), out why), why);
        CollectionAssert.AreEqual(new[] { 8, 9, 10, 11 }, GlassAlongX(0));
        Assert.AreEqual((0, 14, 20), (door.At, door.From, door.To));
    }

    [Test]
    public void Move_AwayFromASharedGlassWall_LeavesTheNeighboursGlass()
    {
        LevelRoom left = Add(0, 0, 8, 8);
        Add(8, 0, 8, 8);
        LevelEdits.PaintWall(_plan, false, 8, 0, 8, WallKind.Glass);
        Assert.IsTrue(LevelEdits.Move(_plan, Refs(Ref(left)), new Vector2Int(-4, 0), new Vector2(-1f, 0f), out string why), why);
        Assert.AreEqual(8, _plan.Paints.Count(p => !p.AlongX && p.X == 8), "the neighbour's own wall");
        Assert.AreEqual(8, _plan.Paints.Count(p => !p.AlongX && p.X == 4), "the wall that moved");
    }

    [Test]
    public void Move_ARoomOntoAnother_IsRefusedNamingIt()
    {
        LevelRoom a = Add(0, 0, 8, 8, "A");
        Add(8, 0, 8, 8, "Cells");
        Assert.IsFalse(LevelEdits.Move(_plan, Refs(Ref(a)), new Vector2Int(2, 0), new Vector2(0.5f, 0f), out string why));
        StringAssert.Contains("Cells", why);
        Assert.AreEqual(new RectInt(0, 0, 8, 8), a.Rects[0]);
    }

    [Test]
    public void Move_EnemyTakesItsRouteAlong()
    {
        LevelEnemy enemy = LevelEdits.AddEnemy(_plan, EnemyKind.Officer, new Vector2(1f, 1f), 0f);
        enemy.Route.Add(new Vector2(4f, 1f));
        LevelEdits.Move(_plan, Refs(Ref(enemy)), default, new Vector2(0.3f, 0f), out _);
        Assert.AreEqual(1.3f, enemy.Position.x, 1e-4f);
        Assert.AreEqual(4.3f, enemy.Route[0].x, 1e-4f);
    }

    [Test]
    public void Turn_RoomItemAndRoute_TurnAboutTheSnappedCentre()
    {
        LevelRoom room = Add(0, 0, 8, 4);
        LevelItem item = LevelEdits.AddItem(_plan, "crate", new Vector2(0.5f, 0.5f), 0f);
        LevelEnemy enemy = LevelEdits.AddEnemy(_plan, EnemyKind.Officer, new Vector2(1f, 1f), 0f);
        enemy.Route.Add(new Vector2(1f, 0.5f));
        enemy.Route.Add(new Vector2(2f, 0.5f));
        Assert.IsTrue(LevelEdits.Turn(_plan, Refs(Ref(room), Ref(item), Ref(enemy)), out string why), why);
        // Clockwise seen from above, about tick (4, 2), which is (1, 0.5) m.
        Assert.AreEqual(new RectInt(2, -2, 4, 8), room.Rects[0]);
        Assert.AreEqual(90f, item.Yaw);
        Assert.AreEqual(new Vector2(1f, 1f), item.Position, "west of the centre goes north of it");
        Assert.AreEqual(new Vector2(1f, 0.5f), enemy.Route[0]);
        Assert.AreEqual(new Vector2(1f, -0.5f), enemy.Route[1], "east goes south");
    }

    [TestCase(0, 0, 8, 6)]
    [TestCase(0, 0, 6, 6)]
    [TestCase(3, 0, 5, 8)]
    [TestCase(2, 5, 7, 4)]
    public void Turn_FourTimes_ComesBackWhereItStarted(int x, int z, int w, int h)
    {
        LevelRoom room = Add(x, z, w, h);
        for (int i = 0; i < 4; i++) Assert.IsTrue(LevelEdits.Turn(_plan, Refs(Ref(room)), out string why), why);
        Assert.AreEqual(new RectInt(x, z, w, h), room.Rects[0]);
    }

    [Test]
    public void Turn_AnItemAlone_TurnsWhereItStands()
    {
        LevelItem item = LevelEdits.AddItem(_plan, "crate", new Vector2(1.37f, 0.2f), 0f);
        LevelEdits.Turn(_plan, Refs(Ref(item)), out _);
        Assert.AreEqual(new Vector2(1.37f, 0.2f), item.Position);
        Assert.AreEqual(90f, item.Yaw);
    }

    [Test]
    public void Mirror_FlipsYawAndXAboutTheCentre()
    {
        LevelRoom room = Add(0, 0, 8, 8);
        LevelItem item = LevelEdits.AddItem(_plan, "desk", new Vector2(0.5f, 1f), 30f);
        Assert.IsTrue(LevelEdits.Mirror(_plan, Refs(Ref(room), Ref(item)), out string why), why);
        Assert.AreEqual(new Vector2(1.5f, 1f), item.Position);
        Assert.AreEqual(-30f, item.Yaw);
        Assert.IsTrue(item.Mirror);
        Assert.AreEqual(new RectInt(0, 0, 8, 8), room.Rects[0]);
    }

    [Test]
    public void Delete_RoomLeavesItsItemsAndEnemies_AndTakesItsDoors()
    {
        LevelRoom room = Add(0, 0, 16, 16);
        LevelEdits.AddItem(_plan, "crate", new Vector2(1f, 1f), 0f);
        LevelEdits.AddEnemy(_plan, EnemyKind.Officer, new Vector2(2f, 2f), 0f);
        LevelEdits.PaintWall(_plan, true, 0, 0, 4, WallKind.Glass);
        LevelEdits.AddOpening(_plan, true, 0, 6, 14, OpeningKind.Doorway, out _, out _);
        Assert.IsTrue(LevelEdits.Delete(_plan, Refs(Ref(room)), out string why), why);
        Assert.AreEqual((0, 1, 1), (_plan.Rooms.Count, _plan.Items.Count, _plan.Enemies.Count));
        Assert.AreEqual((0, 0), (_plan.Paints.Count, _plan.Openings.Count), "its walls are gone, and the doors and glass in them");
    }

    [Test]
    public void Delete_AnOpening_LeavesTheWallWhole_UndoBringsItBack()
    {
        Add(0, 0, 16, 16);
        Assert.IsTrue(LevelEdits.AddOpening(_plan, true, 0, 6, 14, OpeningKind.Doorway, out LevelOpening door, out string why), why);
        int walls = LevelGeometry.Segments(_plan).Count;
        Assert.IsTrue(LevelEdits.Delete(_plan, Refs(new LevelRef(LevelElement.Opening, door.Id)), out why), why);
        Assert.AreEqual((0, walls), (_plan.Openings.Count, LevelGeometry.Segments(_plan).Count));
        Undo.PerformUndo();
        Assert.AreEqual(1, _plan.Openings.Count);
    }

    [Test]
    public void Delete_StartMarker_IsRefused()
    {
        LevelEdits.SetMarker(_plan, MarkerKind.Start, Vector2.zero, 0f);
        Assert.IsFalse(LevelEdits.Delete(_plan, Refs(new LevelRef(LevelElement.Marker, _plan.Markers[0].Id)), out string why));
        StringAssert.Contains("start", why.ToLowerInvariant());
        Assert.AreEqual(1, _plan.Markers.Count);
    }

    [Test]
    public void Duplicate_ARoomOverItself_IsRefusedNamingIt()
    {
        LevelRoom room = Add(0, 0, 8, 8, "Lobby");
        Assert.IsEmpty(LevelEdits.Duplicate(_plan, Refs(Ref(room)), out string why));
        StringAssert.Contains("Lobby", why);
        Assert.AreEqual(1, _plan.Rooms.Count);
    }

    [Test]
    public void Duplicate_AnItem_GivesANewOneTwoTicksOver()
    {
        LevelItem item = LevelEdits.AddItem(_plan, "crate", new Vector2(1.1f, 2f), 45f);
        List<LevelRef> made = LevelEdits.Duplicate(_plan, Refs(Ref(item)), out string why);
        Assert.IsNull(why);
        Assert.AreEqual(1, made.Count);
        Assert.AreNotEqual(item.Id, made[0].Id);
        LevelItem copy = _plan.Items.Single(i => i.Id == made[0].Id);
        Assert.AreEqual(1.6f, copy.Position.x, 1e-4f);
        Assert.AreEqual(2.5f, copy.Position.y, 1e-4f);
        Assert.AreEqual(45f, copy.Yaw);
    }

    [Test]
    public void Paste_ARoom_BringsItsGlassAndDoors()
    {
        LevelRoom room = Add(0, 0, 16, 8);
        LevelEdits.PaintWall(_plan, true, 0, 0, 4, WallKind.Glass);
        LevelEdits.AddOpening(_plan, true, 0, 6, 14, OpeningKind.Doorway, out _, out _);
        LevelClipboard clip = LevelEdits.Copy(_plan, Refs(Ref(room)));
        room.Name = "Changed after the copy";
        LevelEdits.Paste(_plan, clip, new Vector2Int(20, 0), out string why);
        Assert.IsNull(why);
        Assert.AreEqual("Room", _plan.Rooms[1].Name);
        Assert.AreEqual(new RectInt(20, 0, 16, 8), _plan.Rooms[1].Rects[0]);
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 20, 21, 22, 23 }, GlassAlongX(0));
        Assert.AreEqual((26, 34), (_plan.Openings[1].From, _plan.Openings[1].To));
    }

    [Test]
    public void Paste_AMarker_SaysThereIsOnlyOne()
    {
        LevelEdits.SetMarker(_plan, MarkerKind.Exit, Vector2.zero, 0f);
        Assert.IsEmpty(LevelEdits.Duplicate(_plan, Refs(new LevelRef(LevelElement.Marker, _plan.Markers[0].Id)), out string why));
        Assert.IsNotNull(why);
        Assert.AreEqual(1, _plan.Markers.Count);
    }
}
