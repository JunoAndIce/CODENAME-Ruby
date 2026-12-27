using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>Pieces: a selection turned, mirrored, stamped back into a plan and kept as an asset.</summary>
public class LevelPieceTests
{
    private const string TempFolder = "Assets/__LevelPieceTest";
    private const string TempName = "__Test Piece";

    private LevelPlan _plan;
    private string _folder;

    [SetUp]
    public void SetUp()
    {
        _plan = ScriptableObject.CreateInstance<LevelPlan>();
        _folder = LevelPieces.Folder;
        LevelPieces.Folder = TempFolder;
    }

    [TearDown]
    public void TearDown()
    {
        LevelStamping.Piece = null;
        LevelPieces.Folder = _folder;
        AssetDatabase.DeleteAsset(TempFolder);
        Undo.ClearUndo(_plan);
        Object.DestroyImmediate(_plan);
    }

    private LevelRoom Room(int x, int z, int w, int h, string name = "Lockers")
    {
        Assert.IsTrue(LevelEdits.AddRoom(_plan, new RectInt(x, z, w, h), name, out LevelRoom room, out string why), why);
        return room;
    }

    private static void Clear(LevelPlan plan)
    {
        plan.Rooms.Clear();
        plan.Walls.Clear();
        plan.Paints.Clear();
        plan.Openings.Clear();
        plan.Items.Clear();
        plan.Enemies.Clear();
    }

    // An L-shaped room at (4, 8), 12 by 8 ticks, with a glass south wall holding a doorway, a partition, a mirrored item
    // and an enemy who walks a route.
    private LevelClipboard Sample()
    {
        LevelRoom room = Room(4, 8, 12, 4);
        Assert.IsTrue(LevelEdits.AddRect(_plan, room, new RectInt(4, 12, 6, 4), out string why), why);
        LevelEdits.PaintWall(_plan, true, 8, 4, 16, WallKind.Glass);
        Assert.IsTrue(LevelEdits.AddOpening(_plan, true, 8, 6, 14, OpeningKind.Doorway, out _, out why), why);
        Assert.IsTrue(LevelEdits.AddWall(_plan, false, 15, 8, 10, out why), why);
        LevelEdits.AddItem(_plan, "crate", new Vector2(1.5f, 2.25f), 90f, mirror: true);
        _plan.Enemies.Add(new LevelEnemy
        {
            Id = _plan.NextId(), Position = new Vector2(2f, 3.5f), Yaw = 90f, Gun = "smg", Route = { new Vector2(1.5f, 2.5f), new Vector2(3.5f, 2.5f) },
        });
        LevelClipboard clip = LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList());
        Clear(_plan);
        Undo.ClearUndo(_plan);
        return clip;
    }

    private static string Text(LevelClipboard clip)
    {
        static string At(Vector2 v) => $"({v.x:0.000}, {v.y:0.000})";
        static string Yaw(float yaw) => Mathf.Repeat(yaw, 360f).ToString("0.0");
        var lines = new List<string> { $"size {clip.Size} at {clip.Anchor}" };
        lines.AddRange(clip.Rooms.Select(r => $"room {r.Name} {string.Join(" ", r.Rects.Select(q => q.ToString()).OrderBy(q => q))}"));
        lines.AddRange(clip.Walls.Select(w => $"wall {w.AlongX} {w.At} {w.From} {w.To}"));
        lines.AddRange(clip.Paints.Select(p => $"paint {p.X} {p.Z} {p.AlongX} {p.Kind}").OrderBy(s => s));
        lines.AddRange(clip.Openings.Select(o => $"opening {o.AlongX} {o.At} {o.From} {o.To} {o.Kind}"));
        lines.AddRange(clip.Items.Select(i => $"item {i.CatalogId} {At(i.Position)} {Yaw(i.Yaw)} {i.Mirror}"));
        lines.AddRange(clip.Enemies.Select(e => $"enemy {At(e.Position)} {Yaw(e.Yaw)} {e.Gun} {string.Join(" ", e.Route.Select(At))}"));
        return string.Join("\n", lines);
    }

    // ---- Turning and mirroring

    [Test]
    public void Turned_FourTimes_IsTheOriginal()
    {
        LevelClipboard clip = Sample(), turned = clip;
        for (int i = 0; i < 4; i++) turned = LevelEdits.Turned(turned);
        Assert.AreEqual(Text(clip), Text(turned));
    }

    [Test]
    public void Turned_Once_SwapsSizeAndTurnsWhatItHolds()
    {
        LevelClipboard clip = Sample(), turned = LevelEdits.Turned(clip);
        Assert.AreEqual(new Vector2Int(12, 8), clip.Size);
        Assert.AreEqual(new Vector2Int(8, 12), turned.Size);
        Assert.AreEqual(clip.Anchor, turned.Anchor);
        Assert.AreEqual(180f, turned.Items[0].Yaw);
        Assert.AreEqual(180f, turned.Enemies[0].Yaw);
        LevelOpening door = turned.Openings[0];
        Assert.IsFalse(door.AlongX);
        for (int i = door.From; i < door.To; i++)
            Assert.IsTrue(turned.Paints.Any(p => !p.AlongX && p.X == door.At && p.Z == i && p.Kind == WallKind.Glass), $"no glass at {i}");
        // The low corner stays where it was, and everything is up and right of it.
        Assert.AreEqual(turned.Anchor, new Vector2Int(turned.Rooms[0].Rects.Min(r => r.xMin), turned.Rooms[0].Rects.Min(r => r.yMin)));
    }

    [Test]
    public void Mirrored_Twice_IsTheOriginal()
    {
        LevelClipboard clip = Sample(), once = LevelEdits.Mirrored(clip);
        Assert.AreNotEqual(Text(clip), Text(once));
        Assert.AreEqual(clip.Anchor, once.Anchor);
        Assert.IsFalse(once.Items[0].Mirror);
        Assert.AreEqual(Text(clip), Text(LevelEdits.Mirrored(once)));
    }

    [Test]
    public void Turned_LeavesItsSourceAlone()
    {
        LevelClipboard clip = Sample();
        string before = Text(clip);
        LevelEdits.Turned(clip);
        LevelEdits.Mirrored(clip);
        Assert.AreEqual(before, Text(clip));
    }

    // ---- What fits

    [Test]
    public void Fits_OverARoom_NamesIt()
    {
        LevelClipboard clip = Sample();
        Room(0, 0, 8, 8, "Lobby");
        int before = _plan.Revision;
        Assert.IsFalse(LevelEdits.Fits(_plan, clip, new Vector2Int(6, 6), out string why));
        StringAssert.Contains("Lobby", why);
        Assert.IsTrue(LevelEdits.Fits(_plan, clip, new Vector2Int(8, 0), out why), why);
        Assert.AreEqual(before, _plan.Revision);
    }

    // The clipboard's doorway runs from tick 2 to 10 of its south wall.
    private void DoorBelow(int from, int to)
    {
        Room(0, 0, 24, 8, "Hall");
        Assert.IsTrue(LevelEdits.AddOpening(_plan, true, 8, from, to, OpeningKind.Doorway, out _, out string why), why);
    }

    [Test]
    public void Fits_ADoorPartlyOverADoor_Refuses()
    {
        LevelClipboard clip = Sample();
        DoorBelow(4, 12);
        Assert.IsFalse(LevelEdits.Fits(_plan, clip, new Vector2Int(0, 8), out string why));
        StringAssert.Contains("opening there already", why);
    }

    [Test]
    public void Paste_ADoorWhereTheSameDoorIs_KeepsOne()
    {
        LevelClipboard clip = Sample();
        clip.Paints.Clear();
        DoorBelow(2, 10);
        Assert.IsNotEmpty(LevelEdits.Paste(_plan, clip, new Vector2Int(0, 8), out string why));
        Assert.IsNull(why);
        Assert.AreEqual(1, _plan.Openings.Count);
    }

    [Test]
    public void Fits_KindsThatWouldSplitADoorThatIsThere_Refuses()
    {
        LevelClipboard clip = Sample();
        clip.Openings.Clear();
        DoorBelow(8, 16);   // the glass would cover ticks 0 to 12 of the wall it is in
        Assert.IsFalse(LevelEdits.Fits(_plan, clip, new Vector2Int(0, 8), out string why));
        StringAssert.Contains("one kind", why);
    }

    [Test]
    public void Fits_ADoorOfAnotherKindInTheSamePlace_NamesTheOneThatIsThere()
    {
        LevelClipboard clip = Sample();
        clip.Paints.Clear();
        clip.Openings[0].Kind = OpeningKind.Locked;
        DoorBelow(2, 10);
        Assert.IsFalse(LevelEdits.Fits(_plan, clip, new Vector2Int(0, 8), out string why));
        StringAssert.Contains("locked doorway", why);
        StringAssert.Contains("a doorway there", why);
    }

    // The builder cuts a gap only in one stretch of wall, and a stretch ends where the room behind it does.
    [TestCase(false)]
    [TestCase(true)]
    public void Stamp_AHoleWhereTheRoomBehindTheWallEnds_IsRefused(bool anotherRoomFollows)
    {
        LevelClipboard clip = Hole();
        Room(0, 0, 40, 8, "Hall");
        Room(0, 8, 20, 8, "Store");
        if (anotherRoomFollows) Room(20, 8, 20, 8, "Cells");
        Piece(clip);
        Assert.IsEmpty(LevelStamping.Stamp(_plan, new Vector2(5f, 2f), out string why));
        StringAssert.Contains("behind", why);
        foreach (float x in new[] { 2.5f, 7.5f })
        {
            Assert.IsNotEmpty(LevelStamping.Stamp(_plan, new Vector2(x, 2f), out why), why);
            LevelOpening hole = _plan.Openings.Last();
            Assert.IsTrue(LevelGeometry.Runs(_plan).Any(run => run.AlongX && run.At == hole.At && run.From <= hole.From && run.To >= hole.To), $"no gap at {x}");
        }
    }

    [Test]
    public void Fits_ARoomThatWouldEndInsideADoorThatIsThere_Refuses()
    {
        LevelClipboard clip = Plain();   // 16 ticks wide
        DoorBelow(8, 16);
        Assert.IsFalse(LevelEdits.Fits(_plan, clip, new Vector2Int(-4, 8), out string why));
        StringAssert.Contains("(3, 2)", why);
        Assert.IsTrue(LevelEdits.Fits(_plan, clip, new Vector2Int(0, 8), out why), why);
    }

    [Test]
    public void Fits_ARoomWhoseDoorWouldRunPastItsNeighbour_Refuses()
    {
        LevelClipboard clip = Sample();   // its doorway is ticks 2 to 10
        Room(0, 0, 6, 8, "Closet");
        Assert.IsFalse(LevelEdits.Fits(_plan, clip, new Vector2Int(0, 8), out string why));
        StringAssert.Contains("behind", why);
    }

    // A level that has a broken doorway somewhere must still take a stamp.
    [Test]
    public void Fits_WithADoorThatWasBrokenAlready_StillFits()
    {
        LevelClipboard clip = Plain();
        Room(0, 0, 40, 8, "Hall");
        Room(0, 8, 20, 8, "Store");
        _plan.Openings.Add(new LevelOpening { Id = _plan.NextId(), AlongX = true, At = 8, From = 16, To = 24 });
        Assert.IsTrue(LevelEdits.Fits(_plan, clip, new Vector2Int(60, 0), out string why), why);
    }

    [Test]
    public void Fits_AnOpeningWithNoWallToGoIn_Refuses()
    {
        LevelClipboard clip = Hole();
        clip.Walls.Clear();
        Assert.IsFalse(LevelEdits.Fits(_plan, clip, Vector2Int.zero, out string why));
        StringAssert.Contains("no wall", why);
    }

    // 2 m of wall along X that is all blast hole.
    private LevelClipboard Hole()
    {
        Assert.IsTrue(LevelEdits.AddWall(_plan, true, 0, 0, 8, out string why), why);
        Assert.IsTrue(LevelEdits.AddOpening(_plan, true, 0, 0, 8, OpeningKind.BlastHole, out _, out why), why);
        LevelClipboard clip = LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList());
        Clear(_plan);
        return clip;
    }

    [Test]
    public void Paste_ThatDoesNotFit_ChangesNothing()
    {
        LevelClipboard clip = Sample();
        Room(0, 0, 8, 8, "Lobby");
        int before = _plan.Revision;
        Assert.IsEmpty(LevelEdits.Paste(_plan, clip, new Vector2Int(6, 6), out string why));
        Assert.IsNotNull(why);
        Assert.AreEqual(before, _plan.Revision);
        Assert.AreEqual((1, 0, 0, 0), (_plan.Rooms.Count, _plan.Openings.Count, _plan.Items.Count, _plan.Enemies.Count));
    }

    // ---- Stamping

    private LevelClipboard GlassWall(int length)
    {
        Assert.IsTrue(LevelEdits.DrawWall(_plan, true, 0, 0, length, WallKind.Glass, out string why), why);
        LevelClipboard clip = LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList());
        Clear(_plan);
        return clip;
    }

    [Test]
    public void Paste_AWallWhereOneStands_AddsNoSecondWall()
    {
        LevelClipboard clip = GlassWall(8);
        Room(0, 0, 24, 8, "Hall");
        LevelEdits.Paste(_plan, clip, new Vector2Int(4, 8), out string why);
        Assert.IsNull(why);
        Assert.AreEqual(0, _plan.Walls.Count);
        CollectionAssert.AreEquivalent(Enumerable.Range(4, 8), _plan.Paints.Where(p => p.AlongX && p.Z == 8).Select(p => p.X));
    }

    [Test]
    public void Paste_ARoomWhoseNameIsTaken_NumbersIt()
    {
        LevelClipboard clip = Sample();
        for (int i = 0; i < 3; i++) LevelEdits.Paste(_plan, clip, new Vector2Int(i * 20, 0), out _);
        CollectionAssert.AreEqual(new[] { "Lockers", "Lockers 2", "Lockers 3" }, _plan.Rooms.Select(r => r.Name));
    }

    [Test]
    public void Paste_ACopyOfANumberedRoom_TakesTheNextNumber()
    {
        LevelClipboard clip = Sample();
        clip.Rooms[0].Name = "Cell 2";
        LevelEdits.Paste(_plan, clip, Vector2Int.zero, out _);
        LevelEdits.Paste(_plan, clip, new Vector2Int(20, 0), out _);
        Assert.AreEqual("Cell 3", _plan.Rooms[1].Name);
    }

    [Test]
    public void Paste_ThenUndo_GivesBackTheWallKinds()
    {
        LevelClipboard clip = Sample();
        Room(0, 0, 24, 8, "Hall");
        LevelEdits.PaintWall(_plan, true, 8, 0, 24, WallKind.Bars);
        LevelEdits.Paste(_plan, clip, new Vector2Int(0, 8), out string why);
        Assert.IsNull(why);
        Assert.IsTrue(_plan.Paints.Any(p => p.Kind == WallKind.Glass));
        Undo.PerformUndo();
        Assert.AreEqual((1, 0, 0, 0, 0), (_plan.Rooms.Count, _plan.Walls.Count, _plan.Openings.Count, _plan.Items.Count, _plan.Enemies.Count));
        Assert.AreEqual(24, _plan.Paints.Count);
        Assert.IsTrue(_plan.Paints.All(p => p.Kind == WallKind.Bars));
    }

    // ---- Saving

    [Test]
    public void Save_ThenLoad_KeepsEverything()
    {
        LevelClipboard clip = Sample();
        LevelPiece piece = LevelPieces.Save(TempName, LevelPieces.Yours, clip, false, out string why);
        Assert.IsNotNull(piece, why);
        Assert.IsNull(why);
        string path = AssetDatabase.GetAssetPath(piece);
        Resources.UnloadAsset(piece);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        piece = LevelPieces.Find(TempName);
        Assert.AreEqual(LevelPieces.Yours, piece.Category);
        Assert.AreEqual(Text(clip), Text(piece.Content));
        CollectionAssert.Contains(LevelPieces.All(), piece);
    }

    [Test]
    public void Save_ATakenName_NeedsReplace()
    {
        LevelClipboard clip = Sample(), other = GlassWall(8);
        string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(LevelPieces.Save(TempName, LevelPieces.Yours, clip, false, out _)));
        Assert.IsNull(LevelPieces.Save(TempName.ToUpperInvariant(), LevelPieces.Yours, other, false, out string why));
        StringAssert.Contains(TempName, why);
        Assert.AreEqual(1, LevelPieces.Find(TempName).Content.Rooms.Count);
        LevelPiece piece = LevelPieces.Save(TempName, LevelPieces.Yours, other, true, out why);
        Assert.IsNotNull(piece, why);
        Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(piece)));
        Assert.AreEqual((0, 1), (piece.Content.Rooms.Count, piece.Content.Walls.Count));
    }

    [TestCase("")]
    [TestCase("  ")]
    [TestCase("a/b")]
    [TestCase("a:b")]
    [TestCase(".hidden")]
    public void Save_AnUnusableName_Refuses(string name)
    {
        Assert.IsNull(LevelPieces.Save(name, LevelPieces.Yours, Sample(), false, out string why));
        Assert.IsNotEmpty(why);
    }

    // Stamped on a wall that was there, a wall piece leaves only what it added selected: its hole and its crate.
    [Test]
    public void Save_OverAWallPieceWithNoWall_RefusesAndKeepsIt()
    {
        LevelClipboard clip = WallPiece();
        Assert.IsNotNull(LevelPieces.Save(TempName, LevelPieces.Damage, clip, false, out string why), why);
        LevelEdits.AddItem(_plan, "crate", Vector2.one, 0f);
        LevelClipboard bare = LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList());
        Assert.IsNull(LevelPieces.Save(TempName, LevelPieces.Yours, bare, true, out why));
        StringAssert.Contains("wall", why);
        Assert.AreEqual(1, LevelPieces.Find(TempName).Content.Walls.Count);
        // Another shape of wall, or a whole room, is a choice and not a loss.
        Assert.IsNotNull(LevelPieces.Save(TempName, LevelPieces.Yours, Plain(), true, out why), why);
    }

    [Test]
    public void Save_AnOpeningWithoutItsWall_Refuses()
    {
        LevelClipboard clip = Hole();
        clip.Walls.Clear();
        Assert.IsNull(LevelPieces.Save(TempName, LevelPieces.Yours, clip, false, out string why));
        StringAssert.Contains("blast hole", why);
        StringAssert.Contains("wall", why);
    }

    [Test]
    public void Save_Nothing_Refuses()
    {
        Assert.IsNull(LevelPieces.Save(TempName, LevelPieces.Yours, new LevelClipboard(), false, out string why));
        Assert.IsNotEmpty(why);
    }

    [Test]
    public void Save_WithAMarker_SaysItWasLeftOut()
    {
        Room(0, 0, 8, 8);
        LevelEdits.SetMarker(_plan, MarkerKind.Exit, Vector2.one, 0f);
        LevelClipboard clip = LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList());
        Assert.IsNotNull(LevelPieces.Save(TempName, LevelPieces.Yours, clip, false, out string why));
        StringAssert.Contains("arker", why);
    }

    [Test]
    public void Save_OverAPiece_LeavesItsStampsAlone()
    {
        LevelPiece piece = LevelPieces.Save(TempName, LevelPieces.Yours, Sample(), false, out _);
        LevelEdits.Paste(_plan, piece.Content, Vector2Int.zero, out _);
        string before = EditorJsonUtility.ToJson(_plan);
        // Taking the stamp's own room apart must not reach back into the piece either.
        LevelPieces.Save(TempName, LevelPieces.Yours, new LevelClipboard { Rooms = { new LevelRoom { Name = "Other", Rects = { new RectInt(0, 0, 4, 4) } } } }, true, out _);
        Assert.AreEqual(before, EditorJsonUtility.ToJson(_plan));
        _plan.Rooms[0].Rects.Clear();
        Assert.AreEqual(1, LevelPieces.Find(TempName).Content.Rooms[0].Rects.Count);
    }

    // ---- Where a stamp goes

    private LevelPiece Piece(LevelClipboard clip)
    {
        var piece = ScriptableObject.CreateInstance<LevelPiece>();
        piece.Content = clip;
        LevelStamping.Piece = piece;
        return piece;
    }

    // An empty 4 m by 6 m room.
    private LevelClipboard Plain()
    {
        Room(0, 0, 16, 24);
        LevelClipboard clip = LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList());
        Clear(_plan);
        return clip;
    }

    // 3 m of wall along X with a crate on its north side.
    private LevelClipboard WallPiece()
    {
        Assert.IsTrue(LevelEdits.AddWall(_plan, true, 40, 4, 16, out string why), why);
        LevelEdits.PaintWall(_plan, true, 40, 4, 16, WallKind.Glass);
        LevelEdits.AddItem(_plan, "crate", new Vector2(2.5f, 10.75f), 0f);
        LevelClipboard clip = LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList());
        Clear(_plan);
        return clip;
    }

    // Where the wall and the crate of a placed wall piece come to, in the plan.
    private static (LevelWall wall, Vector2 crate) Landed((LevelClipboard clip, Vector2Int at) placed)
    {
        LevelPlan plan = ScriptableObject.CreateInstance<LevelPlan>();
        LevelEdits.Paste(plan, placed.clip, placed.at, out string why);
        Assert.IsNull(why);
        (LevelWall, Vector2) landed = (plan.Walls[0], plan.Items[0].Position);
        Undo.ClearUndo(plan);
        Object.DestroyImmediate(plan);
        return landed;
    }

    [Test]
    public void Placed_PutsTheMiddleUnderTheCursor_OnTheHalfMetre()
    {
        Piece(Plain());
        Assert.AreEqual(new Vector2Int(32, 28), LevelStamping.Placed(_plan, new Vector2(10.1f, 10.2f)).atTicks);
    }

    [Test]
    public void Placed_TurnedOnce_UsesTheTurnedSize()
    {
        Piece(Plain());
        LevelStamping.Turn();
        (LevelClipboard clip, Vector2Int at) = LevelStamping.Placed(_plan, new Vector2(10.1f, 10.2f));
        Assert.AreEqual(new Vector2Int(24, 16), clip.Size);
        Assert.AreEqual(new Vector2Int(28, 32), at);
    }

    // A picture hung just past the wall's line makes the piece a tick wider on that side.
    [Test]
    public void Placed_WithSomethingJustOutsideItsWall_StillPutsTheRoomOnTheHalfMetre([Values(0, 1, 2, 3)] int turns)
    {
        Room(0, 0, 16, 24);
        LevelEdits.AddItem(_plan, "crate", new Vector2(-0.1f, 2f), 0f);
        LevelClipboard clip = LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList());
        Clear(_plan);
        Piece(clip);
        for (int i = 0; i < turns; i++) LevelStamping.Turn();
        LevelStamping.Stamp(_plan, new Vector2(10.1f, 10.2f), out string why);
        Assert.IsNull(why);
        RectInt room = _plan.Rooms[0].Rects[0];
        Assert.AreEqual((0, 0), (room.xMin & 1, room.yMin & 1), $"at {room}");
    }

    [Test]
    public void Turn_OfAMirroredPiece_StillTurnsClockwise()
    {
        LevelClipboard clip = Sample();
        Piece(clip);
        LevelStamping.Mirror();
        LevelStamping.Turn();
        Assert.AreEqual(Text(LevelEdits.Turned(LevelEdits.Mirrored(clip))), Text(LevelStamping.Placed(_plan, Vector2.zero).clip));
    }

    [Test]
    public void Mirror_OfATurnedPiece_FlipsItLeftToRight()
    {
        LevelClipboard clip = Sample();
        Piece(clip);
        LevelStamping.Turn();
        LevelStamping.Mirror();
        Assert.AreEqual(Text(LevelEdits.Mirrored(LevelEdits.Turned(clip))), Text(LevelStamping.Placed(_plan, Vector2.zero).clip));
    }

    [Test]
    public void Placed_AWallPieceNearAWall_LiesOnIt()
    {
        LevelClipboard clip = WallPiece();
        Room(0, 0, 40, 40);
        Piece(clip);
        // 0.8 m inside the west wall.
        LevelWall wall = Landed(LevelStamping.Placed(_plan, new Vector2(0.8f, 5.1f))).wall;
        Assert.IsFalse(wall.AlongX);
        Assert.AreEqual((0, 14, 26), (wall.At, wall.From, wall.To));
    }

    [Test]
    public void Turn_OnAWall_SwapsThePiecesSides()
    {
        LevelClipboard clip = WallPiece();
        Room(0, 0, 40, 40);
        Piece(clip);
        Vector2 cursor = new(0.8f, 5.1f);
        float before = Landed(LevelStamping.Placed(_plan, cursor)).crate.x;
        LevelStamping.Turn();
        (LevelWall wall, Vector2 crate) = Landed(LevelStamping.Placed(_plan, cursor));
        Assert.IsFalse(wall.AlongX);
        Assert.AreEqual(0, wall.At);
        Assert.AreEqual(-before, crate.x, 1e-3f);
    }

    [Test]
    public void Placed_AWallPieceFarFromAnyWall_StaysAtTheCursor()
    {
        LevelClipboard clip = WallPiece();
        Room(0, 0, 40, 40);
        Piece(clip);
        (LevelClipboard placed, Vector2Int at) = LevelStamping.Placed(_plan, new Vector2(3f, 5f));
        Assert.IsTrue(placed.Walls[0].AlongX);
        Assert.AreEqual(LevelStamping.Corner(placed.Size, new Vector2(3f, 5f)), at);
    }

    [Test]
    public void Placed_AWallPiecePastAWallsEnd_StaysWithinTheWall()
    {
        LevelClipboard clip = WallPiece();
        Room(0, 0, 40, 40);
        Piece(clip);
        LevelWall wall = Landed(LevelStamping.Placed(_plan, new Vector2(0.5f, 8.9f))).wall;
        Assert.AreEqual((0, 28, 40), (wall.At, wall.From, wall.To));
    }

    [Test]
    public void Placed_OnAWallPartlyGlass_TakesTheWholeWallForItsLength()
    {
        LevelClipboard clip = WallPiece();
        Room(0, 0, 40, 40);
        LevelEdits.PaintWall(_plan, false, 0, 16, 20, WallKind.Frosted);
        Piece(clip);
        // The frosted stretch alone is shorter than the piece.
        LevelWall wall = Landed(LevelStamping.Placed(_plan, new Vector2(0.5f, 4.5f))).wall;
        Assert.AreEqual((0, 12, 24), (wall.At, wall.From, wall.To));
        Assert.IsTrue(LevelStamping.Fits(_plan, new Vector2(0.5f, 4.5f), out string why), why);
    }

    [Test]
    public void Stamp_OfAWallPieceLongerThanTheWall_IsRefusedWithBothLengths()
    {
        LevelClipboard clip = WallPiece();
        Assert.IsTrue(LevelEdits.AddWall(_plan, false, 0, 0, 8, out string why), why);
        Piece(clip);
        Assert.IsFalse(LevelStamping.Fits(_plan, new Vector2(0.5f, 1f), out why));
        StringAssert.Contains("3 m", why);
        StringAssert.Contains("2 m", why);
        Assert.IsEmpty(LevelStamping.Stamp(_plan, new Vector2(0.5f, 1f), out why));
        StringAssert.Contains("3 m", why);
        Assert.AreEqual(1, _plan.Walls.Count);
    }

    [Test]
    public void IsWallPiece_OnlyWithoutRoomsAndOnOneLine()
    {
        Assert.IsTrue(LevelStamping.IsWallPiece(WallPiece()));
        Assert.IsFalse(LevelStamping.IsWallPiece(Plain()));
        Assert.IsTrue(LevelEdits.AddWall(_plan, true, 0, 0, 8, out _) && LevelEdits.AddWall(_plan, false, 0, 0, 8, out _));
        Assert.IsFalse(LevelStamping.IsWallPiece(LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList())), "a corner");
        LevelEdits.AddItem(_plan, "crate", Vector2.zero, 0f);
        Assert.IsFalse(LevelStamping.IsWallPiece(LevelEdits.Copy(_plan, new[] { new LevelRef(LevelElement.Item, _plan.Items[0].Id) })), "a crate alone");
    }

    [Test]
    public void Stamp_MatchesTheGhost([Values(0, 1, 2, 3)] int turns, [Values] bool mirrored)
    {
        Piece(Sample());
        if (mirrored) LevelStamping.Mirror();
        for (int i = 0; i < turns; i++) LevelStamping.Turn();
        Vector2 cursor = new(20.3f, 14.6f);
        (LevelClipboard ghost, Vector2Int at) = LevelStamping.Placed(_plan, cursor);
        List<LevelRef> made = LevelStamping.Stamp(_plan, cursor, out string why);
        Assert.IsNull(why);
        LevelClipboard stamped = LevelEdits.Copy(_plan, made);
        Assert.AreEqual(at, stamped.Anchor);
        string there = Text(LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList()));
        Assert.AreEqual(there, Text(stamped), "all of it is in what was made");

        // The ghost put down on an empty plan by hand.
        Clear(_plan);
        LevelEdits.Paste(_plan, ghost, at, out _);
        Assert.AreEqual(there, Text(LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList())));
    }

    [Test]
    public void Showing_RightAfterAStamp_WaitsForTheCursorToMoveOn()
    {
        Piece(Sample());
        Vector2 cursor = new(20.3f, 14.6f);
        Assert.IsTrue(LevelStamping.Showing(_plan, cursor));
        LevelStamping.Stamp(_plan, cursor, out _);
        Assert.IsFalse(LevelStamping.Showing(_plan, cursor), "the ghost would call what was just made in the way");
        Assert.IsFalse(LevelStamping.Fits(_plan, cursor, out _), "a second click there is still refused");

        Assert.IsTrue(LevelStamping.Showing(_plan, cursor + Vector2.right), "moved on");
        LevelStamping.Turn();
        Assert.IsTrue(LevelStamping.Showing(_plan, cursor), "turned to go in another way");
    }

    [Test]
    public void Showing_AfterTheStampIsUndone_ShowsTheGhostAgain()
    {
        Piece(Sample());
        Vector2 cursor = new(20.3f, 14.6f);
        LevelStamping.Stamp(_plan, cursor, out _);
        Undo.PerformUndo();
        Assert.IsTrue(LevelStamping.Showing(_plan, cursor));
    }

    [Test]
    public void Showing_AfterAnUndoAndAnotherEdit_ShowsTheGhostAgain()
    {
        Piece(Sample());
        Vector2 cursor = new(20.3f, 14.6f);
        LevelStamping.Stamp(_plan, cursor, out _);
        int stamped = _plan.Revision;
        Undo.PerformUndo();
        // What the level tool does on every undo.
        LevelStamping.Forget();
        Room(200, 200, 8, 8);
        _plan.Revision = stamped;
        Assert.IsTrue(LevelStamping.Showing(_plan, cursor));
    }

    [Test]
    public void Placed_OnAWallThatRunsTheOtherWay_KeepsTheTurnedPiece()
    {
        LevelClipboard clip = WallPiece();
        Room(0, 0, 40, 40);
        Piece(clip);
        Vector2 byTheWestWall = new(0.8f, 5.1f);
        LevelClipboard first = LevelStamping.Placed(_plan, byTheWestWall).clip;
        Assert.AreSame(first, LevelStamping.Placed(_plan, byTheWestWall).clip, "made anew on every repaint");
    }

    [Test]
    public void Stamp_WithNoPieceChosen_SaysToPickOne()
    {
        LevelStamping.Piece = null;
        Assert.IsEmpty(LevelStamping.Stamp(_plan, Vector2.zero, out string why));
        Assert.AreEqual("Pick a piece in the Level panel first.", why);
    }

    [Test]
    public void Piece_ChosenAnew_StartsUnturned()
    {
        LevelClipboard clip = Plain();
        Piece(clip);
        LevelStamping.Turn();
        Piece(clip);
        Assert.AreEqual(clip.Size, LevelStamping.Placed(_plan, Vector2.zero).clip.Size);
    }

    [Test]
    public void Placed_AfterThePieceIsSavedOver_IsTheNewContent()
    {
        LevelPiece piece = Piece(Plain());
        LevelStamping.Placed(_plan, Vector2.zero);
        piece.Content = Sample();
        Assert.AreEqual(piece.Content.Size, LevelStamping.Placed(_plan, Vector2.zero).clip.Size);
    }

    // ---- How a piece is drawn

    [Test]
    public void Strokes_ShowWallKindsOpeningsAndItems()
    {
        List<LevelDrawing.Stroke> strokes = LevelDrawing.Strokes(Sample(), null);
        // The glass south wall, 3 m, with a 2 m doorway in it.
        Assert.IsTrue(strokes.Any(s => s.Colour == LevelDrawing.ColourOf(WallKind.Glass) && s.From == Vector2.zero && s.To == new Vector2(3f, 0f)));
        Assert.IsTrue(strokes.Any(s => s.Colour == LevelDrawing.DoorGreen && s.From == new Vector2(0.5f, 0f) && s.To == new Vector2(2.5f, 0f)));
        // Room edges have no colour of their own.
        Assert.IsTrue(strokes.Any(s => s.Colour == null && s.From == Vector2.zero && s.To == new Vector2(0f, 2f)));
    }

    [Test]
    public void Strokes_OfAnItemTheCatalogLost_AreItsOutline()
    {
        LevelEdits.AddItem(_plan, "gone for good", new Vector2(5f, 5f), 0f);
        LevelClipboard clip = LevelEdits.Copy(_plan, LevelGeometry.Everything(_plan).ToList());
        List<LevelDrawing.Stroke> strokes = LevelDrawing.Strokes(clip, null);
        Assert.AreEqual(4, strokes.Count);
        Assert.IsTrue(strokes.All(s => Vector2.Distance(s.From, s.To) > 0.1f));
    }
}
