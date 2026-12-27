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
        Assert.IsTrue(LevelEdits.AddWall(_plan, false, 10, 8, 10, out why), why);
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
}
