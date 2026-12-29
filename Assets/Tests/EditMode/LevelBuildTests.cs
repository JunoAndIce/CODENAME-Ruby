using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>
/// What a plan is built into. Each test builds under a root of its own in the runner's scene, far from the origin as
/// TestFloor does, because edit mode runs every loaded scene in one physics scene.
/// </summary>
public class LevelBuildTests
{
    private const int Far = 20000;   // ticks: 5000 m
    private const float FarM = Far * LevelPlan.Tick;
    private const string TempAsset = "Assets/__LevelEditorTest.asset";
    private const string SomeScene = "Assets/Scenes/SampleScene.unity";

    private readonly List<Object> _made = new();
    private LevelPlan _plan;
    private LevelCatalog _catalog;
    private LevelRoot _root;
    private PathGrid _grid;

    [SetUp]
    public void SetUp()
    {
        _plan = Make(ScriptableObject.CreateInstance<LevelPlan>());
        _catalog = Make(ScriptableObject.CreateInstance<LevelCatalog>());
        _catalog.Entries.Add(new CatalogEntry { Id = "crate", Name = "Medium Crate", Prefab = Prefab("Assets/Prefabs/Crate_Medium.prefab") });
        _catalog.Entries.Add(new CatalogEntry { Id = "photowall", Name = "Photo Wall", Prefab = Prefab("Assets/Prefabs/Level/Photo Wall.prefab") });
        _root = Make(new GameObject("Test Level")).AddComponent<LevelRoot>();
        _grid = Make(new GameObject("Test Level Grid")).AddComponent<PathGrid>();
    }

    [TearDown]
    public void TearDown()
    {
        Undo.ClearUndo(_plan);
        foreach (Object made in _made) if (made != null) Object.DestroyImmediate(made);
        _made.Clear();
        AssetDatabase.DeleteAsset(TempAsset);
    }

    private T Make<T>(T made) where T : Object
    {
        _made.Add(made);
        return made;
    }

    private static GameObject Prefab(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(path);

    private LevelRoom Room(int x, int z, int width, int depth, string name)
    {
        Assert.IsTrue(LevelEdits.AddRoom(_plan, new RectInt(Far + x, Far + z, width, depth), name, out LevelRoom room, out string why), why);
        return room;
    }

    private static Vector2 At(float x, float z) => new(FarM + x, FarM + z);

    private List<LevelProblem> Build(LevelGroups groups = LevelGroups.All) => PoliceStationBuilder.BuildLevel(_plan, _catalog, _root.transform, groups);
    private List<LevelProblem> Rebuild() => LevelRebuild.RebuildInto(_plan, _catalog, _root, _grid, LevelGroups.All);

    private Room[] Rooms() => _root.GetComponentsInChildren<Room>();
    private Transform Child(string path) => _root.transform.Find(path);

    [Test]
    public void Build_RoomsNestUnderTheFloorPlan()
    {
        Room(0, 0, 16, 12, "Lobby");
        Room(16, 0, 8, 12, "Office");
        Build();

        Transform floor = Child("Shell/Floor Plan");
        Assert.That(floor, Is.Not.Null);
        Assert.That(floor.GetComponent<Room>(), Is.Not.Null);
        Assert.That(floor.Cast<Transform>().Select(t => t.name), Is.EqualTo(new[] { "Lobby", "Office" }));
        Assert.That(floor.Find("Lobby").position, Is.EqualTo(new Vector3(FarM + 2f, 0f, FarM + 1.5f)));
        SerializedProperty rects = new SerializedObject(floor.Find("Lobby").GetComponent<Room>()).FindProperty("_rects");
        Assert.That(rects.GetArrayElementAtIndex(0).FindPropertyRelative("Size").vector2Value, Is.EqualTo(new Vector2(4f, 3f)));
    }

    [Test]
    public void Build_LShapedRoom_IsOneRoomWithBothRects()
    {
        LevelRoom room = Room(0, 0, 16, 16, "Corner");
        Assert.IsTrue(LevelEdits.AddRect(_plan, room, new RectInt(Far + 16, Far, 16, 8), out string why), why);
        Build();

        Room built = Rooms().Single(r => r.name == "Corner");
        Assert.That(built.RectCount, Is.EqualTo(2));
        // The line between the two rects (x 4 m, z 0 to 2 m) is the room's own floor.
        Physics.SyncTransforms();
        Assert.IsFalse(WallAt(4f, 1f));
        Assert.IsTrue(WallAt(4f, 3f), "the notch's wall");
    }

    [Test]
    public void Build_GlassIsSeeThrough_FrostedIsNot()
    {
        Room(0, 0, 16, 16, "Lobby");
        LevelEdits.PaintWall(_plan, true, Far, Far, Far + 16, WallKind.Glass);
        LevelEdits.PaintWall(_plan, true, Far + 16, Far, Far + 16, WallKind.Frosted);
        Build();
        Physics.SyncTransforms();

        Assert.That(_root.GetComponentsInChildren<SeeThrough>().Length, Is.EqualTo(1));
        Assert.That(WallsAt(2f, 0f).Single().GetComponent<SeeThrough>(), Is.Not.Null);
        Collider frosted = WallsAt(2f, 4f).Single();
        Assert.That(frosted.GetComponent<SeeThrough>(), Is.Null);
        Assert.That(frosted.GetComponent<Renderer>().sharedMaterial, Is.Not.SameAs(WallsAt(2f, 0f).Single().GetComponent<Renderer>().sharedMaterial),
            "glass that blocks sight must not look like glass that doesn't");
    }

    [Test]
    public void Build_DoorwayLeavesAGap()
    {
        Room(0, 0, 24, 16, "Lobby");
        Assert.IsTrue(LevelEdits.AddOpening(_plan, true, Far, Far + 8, Far + 16, OpeningKind.Doorway, out _, out string why), why);
        Build();
        Physics.SyncTransforms();

        Assert.IsFalse(WallAt(3f, 0f), "the doorway");
        Assert.IsTrue(WallAt(1f, 0f), "the wall beside it");
        Assert.IsTrue(WallAt(5f, 0f), "the wall on the other side");
    }

    [Test]
    public void Build_LockedDoor_StaysWallAndSaysSo()
    {
        Room(0, 0, 24, 16, "Lobby");
        Assert.IsTrue(LevelEdits.AddOpening(_plan, true, Far, Far + 8, Far + 16, OpeningKind.Locked, out _, out string why), why);
        List<LevelProblem> problems = Build();
        Physics.SyncTransforms();

        Assert.IsTrue(WallAt(3f, 0f));
        Assert.That(problems.Any(p => p.Message.Contains("no locked doors yet")));
    }

    [Test]
    public void Build_OpenWallOnTheVoid_GetsAnUnseenEdge()
    {
        Room(0, 0, 16, 16, "Forecourt");
        LevelEdits.PaintWall(_plan, true, Far, Far, Far + 16, WallKind.Open);
        Build();
        Physics.SyncTransforms();

        Collider edge = WallsAt(2f, 0f).Single();
        Assert.That(edge, Is.InstanceOf<BoxCollider>());
        Assert.That(edge.GetComponent<Renderer>(), Is.Null);
    }

    [Test]
    public void Build_HalfWall_IsALowFixture()
    {
        Room(0, 0, 16, 16, "Lobby");
        LevelEdits.PaintWall(_plan, true, Far, Far, Far + 16, WallKind.Half);
        Build();
        Physics.SyncTransforms();

        Collider half = WallsAt(2f, 0f).Single();
        Assert.That(half.bounds.max.y, Is.EqualTo(1.1f).Within(0.01f));
        Assert.That(half.GetComponent<Fixture>(), Is.Not.Null);
    }

    [Test]
    public void Build_ItemsOnly_LeavesTheShellAlone()
    {
        Room(0, 0, 16, 16, "Lobby");
        Build();
        Transform shell = Child("Shell"), items = Child("Items");
        LevelEdits.AddItem(_plan, "crate", At(2f, 2f), 0f);
        Build(LevelGroups.Items);

        Assert.That(Child("Shell"), Is.SameAs(shell));
        Assert.IsTrue(items == null, "the old items are gone");
        Assert.That(Child("Items").childCount, Is.EqualTo(1));
        Assert.That(_root.transform.childCount, Is.EqualTo(4));
    }

    [Test]
    public void Build_Item_StandsOnTheFloorTurnedAndStretched()
    {
        Room(0, 0, 40, 40, "Lobby");
        LevelItem item = LevelEdits.AddItem(_plan, "crate", At(3f, 4f), 90f);
        item.Scale = new Vector3(2f, 1f, 1f);
        item.Mirror = true;
        Build();

        Transform crate = Child("Items/Medium Crate 1");
        Assert.That(crate, Is.Not.Null);
        Bounds bounds = crate.GetComponentInChildren<Renderer>().bounds;
        Assert.That(bounds.min.y, Is.EqualTo(0.01f).Within(0.005f));
        Assert.That(new Vector2(bounds.center.x, bounds.center.z), Is.EqualTo(At(3f, 4f)).Using(Close));
        // Stretched along its own X, which a quarter turn puts along Z.
        Assert.That(bounds.size.z, Is.EqualTo(3f).Within(0.01f));
        Assert.That(bounds.size.x, Is.EqualTo(1.5f).Within(0.01f));
        Assert.That(crate.localScale.x, Is.LessThan(0f));
    }

    [Test]
    public void Build_Decor_KeepsTheHeightItHangsAt()
    {
        Room(0, 0, 40, 40, "Lobby");
        LevelEdits.AddItem(_plan, "photowall", At(3f, 4f), 0f);
        Build();
        Assert.That(Child("Items/Photo Wall 1").GetComponentInChildren<Renderer>().bounds.min.y, Is.EqualTo(1.2f).Within(0.01f));
    }

    [Test]
    public void Stamp_WithARemovedCatalogEntry_IsNamedInProblems()
    {
        Room(0, 0, 24, 24, "Lobby");
        LevelEdits.AddItem(_plan, "gone for good", At(1f, 1f), 0f);
        var piece = Make(ScriptableObject.CreateInstance<LevelPiece>());
        piece.Content = LevelEdits.Copy(_plan, new[] { new LevelRef(LevelElement.Item, _plan.Items[0].Id) });
        _plan.Items.Clear();
        LevelStamping.Piece = piece;
        Assert.AreEqual(1, LevelStamping.Stamp(_plan, At(3f, 3f), out string why).Count, why);
        LevelStamping.Piece = null;
        Assert.IsTrue(Build().Any(problem => problem.Severity == Severity.Error && problem.Message.Contains("gone for good")));
    }

    [Test]
    public void Build_UnknownCatalogId_IsAnErrorNamingIt()
    {
        Room(0, 0, 40, 40, "Lobby");
        LevelEdits.AddItem(_plan, "sofa", new Vector2(FarM + 3f, FarM + 4f), 0f);
        LevelProblem problem = Build().Single(p => p.Severity == Severity.Error);
        Assert.That(problem.Message, Does.Contain("sofa").And.Contain("(5003, 5004)"));
        Assert.That(problem.Where, Is.EqualTo(new Vector3(FarM + 3f, 0f, FarM + 4f)));
    }

    [Test]
    public void Build_EnemyStandsOnTheFloor()
    {
        Room(0, 0, 40, 40, "Lobby");
        LevelEnemy enemy = LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(3f, 4f), 90f);
        enemy.Route.Add(At(3f, 4f));
        enemy.Route.Add(At(6f, 4f));
        Build();
        Physics.SyncTransforms();

        Transform officer = Child("Enemies/Lobby Officer");
        Assert.That(officer, Is.Not.Null);
        Assert.That(officer.GetComponent<CapsuleCollider>().bounds.min.y, Is.EqualTo(0.01f).Within(0.02f));
        Assert.That(officer.eulerAngles.y, Is.EqualTo(90f).Within(0.01f));
        SerializedProperty points = new SerializedObject(officer.GetComponentInChildren<EnemyController>()).FindProperty("_safeRoute._points");
        Assert.That(points.arraySize, Is.EqualTo(2));
    }

    [Test]
    public void Build_ShellOnly_RenamesEnemiesAfterTheirRooms()
    {
        LevelRoom room = Room(0, 0, 40, 40, "Lobby");
        LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(3f, 4f), 0f);
        Build();
        room.Name = "Evidence";
        Build(LevelGroups.Shell);
        Assert.That(Child("Enemies").GetChild(0).name, Is.EqualTo("Evidence Officer"));
    }

    [Test]
    public void Build_WhatTheGameLacks_IsANote()
    {
        Room(0, 0, 40, 40, "Lobby");
        LevelEdits.AddEnemy(_plan, EnemyKind.Rusher, At(3f, 4f), 0f);
        LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(6f, 4f), 0f).Gun = "shotgun";
        LevelEdits.SetMarker(_plan, MarkerKind.Restart, At(8f, 8f), 0f);
        List<LevelProblem> problems = Build();

        Assert.That(problems.Select(p => p.Severity), Is.All.EqualTo(Severity.Note));
        Assert.That(problems.Any(p => p.Message.Contains("no rushers yet")));
        Assert.That(problems.Any(p => p.Message.Contains("shotgun")));
        Assert.That(problems.Any(p => p.Message.Contains("not wired yet")));
    }

    [Test]
    public void Rebuild_LocksWhatItMade()
    {
        Room(0, 0, 16, 16, "Lobby");
        LevelEdits.AddItem(_plan, "crate", At(2f, 2f), 0f);
        LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(3f, 3f), 0f);
        Rebuild();

        Transform[] made = _root.GetComponentsInChildren<Transform>(true).Where(t => t != _root.transform).ToArray();
        Assert.That(made.Length, Is.GreaterThan(4));
        Assert.That(made.Where(t => (t.gameObject.hideFlags & HideFlags.NotEditable) == 0).Select(t => t.name), Is.Empty);
        Assert.That(_root.gameObject.hideFlags, Is.EqualTo(HideFlags.None));
    }

    [Test]
    public void Rebuild_GrowsTheGridToANewFarItem()
    {
        Room(0, 0, 16, 16, "Lobby");
        Rebuild();
        Assert.That(_grid.Size.x, Is.EqualTo(8f));
        LevelEdits.AddItem(_plan, "crate", At(60f, 0f), 0f);
        Rebuild();
        Assert.That(_grid.Size.x, Is.GreaterThanOrEqualTo(64f));
        Assert.That(_grid.transform.position.x, Is.EqualTo(FarM + 30f).Within(0.01f));
    }

    [TestCase(LevelGroups.Items)]
    [TestCase(LevelGroups.Enemies)]
    [TestCase(LevelGroups.Markers)]
    public void Rebuild_OfOneGroup_GrowsTheFloorToWhatStandsFarOff(LevelGroups group)
    {
        Room(0, 0, 16, 16, "Lobby");
        Rebuild();
        if (group == LevelGroups.Items) LevelEdits.AddItem(_plan, "crate", At(60f, 2f), 0f);
        else if (group == LevelGroups.Enemies) LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(60f, 2f), 0f);
        else LevelEdits.SetMarker(_plan, MarkerKind.Exit, At(60f, 2f), 0f);
        LevelRebuild.RebuildInto(_plan, _catalog, _root, _grid, group);
        Physics.SyncTransforms();

        Assert.That(Child("Shell").GetComponentsInChildren<Collider>().Max(c => c.bounds.max.x), Is.GreaterThanOrEqualTo(FarM + 60f), "the floor");
        SerializedProperty rects = new SerializedObject(Child("Shell/Floor Plan").GetComponent<Room>()).FindProperty("_rects");
        Assert.That(rects.GetArrayElementAtIndex(0).FindPropertyRelative("Size").vector2Value.x, Is.EqualTo(60f).Within(0.01f), "the whole floor's room");
    }

    [Test]
    public void Rebuild_OfOneGroup_InsideTheFloor_LeavesTheShell()
    {
        Room(0, 0, 16, 16, "Lobby");
        Rebuild();
        Transform shell = Child("Shell");
        LevelEdits.AddItem(_plan, "crate", At(2f, 2f), 0f);
        LevelRebuild.RebuildInto(_plan, _catalog, _root, _grid, LevelGroups.Items);
        Assert.That(Child("Shell"), Is.SameAs(shell));
    }

    // A scene file keeps the flag on plain objects and drops it on prefab instances, so a reopened level comes back half locked.
    [Test]
    public void Lock_AfterTheFlagsAreLost_LocksEverythingBuiltAgain()
    {
        Room(0, 0, 16, 16, "Lobby");
        LevelEdits.AddItem(_plan, "crate", At(2f, 2f), 0f);
        LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(3f, 3f), 0f);
        Rebuild();
        Transform[] made = _root.GetComponentsInChildren<Transform>(true).Where(t => t != _root.transform).ToArray();
        foreach (Transform t in made) t.gameObject.hideFlags = HideFlags.None;

        LevelRebuild.Lock(_root);
        Assert.That(made.Where(t => !Locked(t.gameObject)).Select(t => t.name), Is.Empty);
        Assert.IsFalse(Locked(_root.gameObject));
    }

    [Test]
    public void Rebuild_LeavesWhatStandsBesideTheGroups()
    {
        Room(0, 0, 16, 16, "Lobby");
        Rebuild();
        GameObject light = Make(new GameObject("Desk Lamp"));
        light.transform.SetParent(_root.transform);
        Rebuild();
        Assert.That(light.transform.parent, Is.SameAs(_root.transform));
        Assert.IsFalse(Locked(light));
    }

    [TestCase("Items")]
    [TestCase("Items/Medium Crate 1")]
    [TestCase("Shell/Floor Plan/Lobby")]
    public void Rebuild_MovesOutWhatWasDroppedInAGroup_AndNamesIt(string onto)
    {
        Room(0, 0, 16, 16, "Lobby");
        LevelEdits.AddItem(_plan, "crate", At(2f, 2f), 0f);
        Rebuild();
        GameObject lamp = Make(new GameObject("Desk Lamp"));
        GameObject crate = Make((GameObject)PrefabUtility.InstantiatePrefab(Prefab("Assets/Prefabs/Crate_Medium.prefab")));
        crate.name = "My Crate";
        Vector3 at = new(FarM + 1f, 2f, FarM + 1f);
        foreach (GameObject dropped in new[] { lamp, crate })
        {
            dropped.transform.SetParent(Child(onto));
            dropped.transform.position = at;
        }
        // A reload in between must not take them for the level's own.
        LevelRebuild.Lock(_root);
        Assert.IsFalse(Locked(lamp) || Locked(crate), "locked by hand-placed's neighbours");

        LogAssert.Expect(LogType.Warning, new Regex("Desk Lamp.*My Crate"));
        Rebuild();
        foreach (GameObject dropped in new[] { lamp, crate })
        {
            Assert.IsTrue(dropped != null, "destroyed with the group");
            Assert.That(dropped.transform.parent, Is.Null);
            Assert.That(dropped.transform.position, Is.EqualTo(at));
        }
        Assert.That(Child("Items").childCount, Is.EqualTo(1));
    }

    // A level saved before the root kept a record of what was built.
    [Test]
    public void Rebuild_WithNoRecordOfWhatWasBuilt_TakesItAllForItsOwn_AndSaysSo()
    {
        Room(0, 0, 16, 16, "Lobby");
        LevelEdits.AddItem(_plan, "crate", At(2f, 2f), 0f);
        Rebuild();
        _root.SetBuilt(_root.BuiltRevision, _root.BuiltArea, new List<Transform>());
        GameObject shell = Child("Shell").gameObject, crate = Child("Items/Medium Crate 1").gameObject;
        shell.hideFlags = crate.hideFlags = HideFlags.None;
        LevelRebuild.Lock(_root);
        Assert.IsTrue(Locked(shell) && Locked(crate), "locked");

        LogAssert.Expect(LogType.Warning, new Regex("no record"));
        LevelRebuild.RebuildInto(_plan, _catalog, _root, _grid, LevelGroups.Items);
        Assert.IsTrue(shell == null && crate == null, "all of it replaced, not moved out");
        Assert.That(_root.transform.childCount, Is.EqualTo(4));
        Rebuild();
        LogAssert.NoUnexpectedReceived();
    }

    [Test]
    public void Rebuild_WithABuildersPrefabMissing_LeavesTheSceneMarkedAsBehind()
    {
        const string table = "Assets/Prefabs/Table.prefab", aside = "Assets/Prefabs/__TableMovedByATest.prefab";
        Room(0, 0, 16, 16, "Lobby");
        Rebuild();
        int built = _root.BuiltRevision;
        LevelEdits.AddItem(_plan, "crate", At(2f, 2f), 0f);
        Assert.That(AssetDatabase.MoveAsset(table, aside), Is.Empty);
        try
        {
            LogAssert.Expect(LogType.Error, new Regex("a prefab is missing"));
            List<LevelProblem> problems = LevelRebuild.RebuildInto(_plan, _catalog, _root, _grid, LevelGroups.Items);
            Assert.That(problems.Any(p => p.Severity == Severity.Error && p.Message.Contains("nothing was rebuilt")));
            Assert.That(_root.BuiltRevision, Is.EqualTo(built));
            Assert.That(_plan.Dirty, Is.EqualTo(LevelGroups.Items));
        }
        finally
        {
            Assert.That(AssetDatabase.MoveAsset(aside, table), Is.Empty);
        }
        Assert.IsTrue(LevelRebuild.SyncToPlan(_plan, _catalog, _root, _grid), "the next sync makes up for it");
        Assert.That(Child("Items").childCount, Is.EqualTo(1));
        Assert.IsFalse(LevelRebuild.LastBuildProblems.Any(p => p.Message.Contains("nothing was rebuilt")), "a problem that is over");
    }

    private static bool Locked(GameObject go) => (go.hideFlags & HideFlags.NotEditable) != 0;

    [Test]
    public void SyncToPlan_AfterUndo_RebuildsToMatch()
    {
        Room(0, 0, 16, 16, "Lobby");
        Rebuild();
        Assert.That(Rooms(), Is.Not.Empty);
        Undo.PerformUndo();
        Assert.IsTrue(LevelRebuild.SyncToPlan(_plan, _catalog, _root, _grid));
        Assert.That(Rooms(), Is.Empty);
    }

    [Test]
    public void SyncToPlan_SameRevision_DoesNothing()
    {
        Room(0, 0, 16, 16, "Lobby");
        Rebuild();
        Assert.That(_root.BuiltRevision, Is.EqualTo(_plan.Revision));
        Assert.That(_plan.Dirty, Is.EqualTo(LevelGroups.None));
        Assert.IsFalse(LevelRebuild.SyncToPlan(_plan, _catalog, _root, _grid));
    }

    [Test]
    public void Rebuild_ItemsOnly_KeepsTheProblemsOfTheRest()
    {
        Room(0, 0, 40, 40, "Lobby");
        LevelEdits.AddEnemy(_plan, EnemyKind.Rusher, At(3f, 4f), 0f);
        Rebuild();
        LevelRebuild.RebuildInto(_plan, _catalog, _root, _grid, LevelGroups.Items);
        Assert.That(LevelRebuild.LastBuildProblems.Any(p => p.Message.Contains("no rushers yet")));
    }

    [Test]
    public void OnSceneSaving_SavesTheDirtyPlan()
    {
        LevelPlan saved = ScriptableObject.CreateInstance<LevelPlan>();
        saved.Scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(SomeScene);
        AssetDatabase.CreateAsset(saved, TempAsset);
        EditorUtility.SetDirty(saved);
        LevelRebuild.OnSceneSaving(SceneManager.GetActiveScene(), SomeScene);
        Assert.IsFalse(EditorUtility.IsDirty(saved));
    }

    [Test]
    public void PlanFor_TwoPlansNamingIt_NamesBoth()
    {
        LevelPlan other = Make(ScriptableObject.CreateInstance<LevelPlan>());
        (_plan.name, other.name) = ("First Plan", "Second Plan");
        _plan.Scene = other.Scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(SomeScene);
        Assert.That(LevelRebuild.PlanFor(SomeScene, new[] { _plan, other }, out string why), Is.Null);
        Assert.That(why, Does.Contain("First Plan").And.Contain("Second Plan"));
        Assert.That(LevelRebuild.PlanFor(SomeScene, new[] { _plan }, out _), Is.SameAs(_plan));
    }

    [Test]
    public void PlanFor_NoPlan_NamesTheScene()
    {
        Assert.That(LevelRebuild.PlanFor(SomeScene, new[] { _plan }, out string why), Is.Null);
        Assert.That(why, Does.Contain("SampleScene"));
    }

    [Test]
    public void RemoveOldLevel_KeepsTheGridAndWhatWasPlacedByHand()
    {
        GameObject old = Make(new GameObject("Precinct Floor 1")), enemies = Make(new GameObject("Enemies"));
        foreach (string made in new[] { "Floor", "Walls", "Props", "Forecourt Pavement" }) new GameObject(made).transform.SetParent(old.transform);
        GameObject lights = Make(new GameObject("Lobby Lighting"));
        lights.transform.SetParent(old.transform);
        _grid.transform.SetParent(old.transform);

        Assert.That(LevelRebuild.HandPlaced(old), Is.EqualTo(new[] { lights }));
        LevelRebuild.RemoveOldLevel(old, enemies);

        Assert.IsTrue(old == null && enemies == null);
        Assert.IsTrue(lights != null && lights.transform.parent == null);
        Assert.IsTrue(_grid != null && _grid.transform.parent == null);
    }

    private static readonly System.Comparison<Vector2> Close = (a, b) => (a - b).magnitude < 0.01f ? 0 : 1;

    private static bool WallAt(float x, float z) => WallsAt(x, z).Length > 0;

    // Off the ground, which every point on the floor touches.
    private static Collider[] WallsAt(float x, float z)
        => Physics.OverlapBox(new Vector3(FarM + x, 0.6f, FarM + z), new Vector3(0.05f, 0.4f, 0.05f));
}
