using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>What the problems list says about a level, on small levels built far from the origin.</summary>
public class LevelProblemsTests
{
    private const int Far = 20000;   // ticks: 5000 m
    private const float FarM = Far * LevelPlan.Tick;

    private readonly List<Object> _made = new();
    private LevelPlan _plan;
    private LevelCatalog _catalog;
    private LevelRoot _root;
    private PathGrid _grid;

    // Two rooms 6 m wide and 6 m deep, side by side on the line x 6, with the start in one and the exit in the other.
    [SetUp]
    public void SetUp()
    {
        _plan = Make(ScriptableObject.CreateInstance<LevelPlan>());
        _catalog = Make(ScriptableObject.CreateInstance<LevelCatalog>());
        _catalog.Entries.Add(new CatalogEntry { Id = "crate", Name = "Medium Crate", Prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Crate_Medium.prefab") });
        _catalog.Entries.Add(new CatalogEntry { Id = "vending", Name = "Vending Machine", Prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Level/Vending Machine.prefab") });
        _root = Make(new GameObject("Test Level")).AddComponent<LevelRoot>();
        _grid = Make(new GameObject("Test Level Grid")).AddComponent<PathGrid>();
        Room(0, 0, 24, 24, "West");
        Room(24, 0, 24, 24, "East");
        LevelEdits.SetMarker(_plan, MarkerKind.Start, At(3f, 3f), 0f);
        LevelEdits.SetMarker(_plan, MarkerKind.Exit, At(9f, 3f), 0f);
    }

    [TearDown]
    public void TearDown()
    {
        Undo.ClearUndo(_plan);
        foreach (Object made in _made) if (made != null) Object.DestroyImmediate(made);
        _made.Clear();
    }

    private T Make<T>(T made) where T : Object
    {
        _made.Add(made);
        return made;
    }

    private static Vector2 At(float x, float z) => new(FarM + x, FarM + z);

    private void Room(int x, int z, int width, int depth, string name) =>
        Assert.IsTrue(LevelEdits.AddRoom(_plan, new RectInt(Far + x, Far + z, width, depth), name, out _, out string why), why);

    // In the wall the two rooms share, 2 m wide about z 3.
    private void Doorway(OpeningKind kind = OpeningKind.Doorway) =>
        Assert.IsTrue(LevelEdits.AddOpening(_plan, false, Far + 24, Far + 8, Far + 16, kind, out _, out string why), why);

    private List<LevelProblem> Check()
    {
        LevelRebuild.RebuildInto(_plan, _catalog, _root, _grid, LevelGroups.All);
        return LevelProblems.Check(_plan, _root.transform, _grid);
    }

    private static void Has(List<LevelProblem> problems, Severity severity, params string[] words) => Assert.IsTrue(
        problems.Any(p => p.Severity == severity && words.All(p.Message.Contains)), $"no {severity} with {string.Join(", ", words)} in:\n{string.Join("\n", problems)}");

    private static void HasNone(List<LevelProblem> problems, string word) =>
        Assert.IsFalse(problems.Any(p => p.Message.Contains(word)), $"\"{word}\" in:\n{string.Join("\n", problems)}");

    [Test]
    public void Check_ExitBehindAWallWithNoDoor_IsAnError() => Has(Check(), Severity.Error, "can't reach the exit");

    [Test]
    public void Check_ExitThroughADoorway_IsReachable()
    {
        Doorway();
        HasNone(Check(), "reach the exit");
    }

    [Test]
    public void Check_ExitBehindALockedDoor_IsAnError()
    {
        Doorway(OpeningKind.Locked);
        Has(Check(), Severity.Error, "can't reach the exit");
    }

    [Test]
    public void Check_NoExitOrNoStart_SaysTheWayWasntChecked()
    {
        _plan.Markers.RemoveAll(m => m.Kind == MarkerKind.Exit);
        Has(Check(), Severity.Warning, "no exit", "wasn't checked");
        _plan.Markers.Clear();
        Has(Check(), Severity.Warning, "no start", "wasn't checked");
    }

    [Test]
    public void Check_CrateInADoorway_IsAWarning()
    {
        Doorway();
        LevelEdits.AddItem(_plan, "crate", At(6f, 3f), 0f);
        Has(Check(), Severity.Warning, "Medium Crate 1", "doorway");
    }

    [Test]
    public void Check_CrateBesideADoorway_IsFine()
    {
        Doorway();
        LevelEdits.AddItem(_plan, "crate", At(4f, 5f), 0f);
        HasNone(Check(), "Medium Crate");
    }

    [Test]
    public void Check_EnemyInAnOpenRoom_IsFine()
    {
        Doorway();
        LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(9f, 4f), 0f);
        HasNone(Check(), "Officer");
    }

    [Test]
    public void Check_EnemyOutsideEveryRoom_IsAWarning()
    {
        LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(3f, 9f), 0f);
        Has(Check(), Severity.Warning, "outside every room", "(5003, 5009)");
    }

    [Test]
    public void Check_ItemOutsideEveryRoom_IsAWarningNamingIt()
    {
        LevelEdits.AddItem(_plan, "crate", At(3f, 9f), 0f);
        Has(Check(), Severity.Warning, "Medium Crate 1", "outside every room", "(5003, 5009)");
    }

    // The wall's own line is past the last tick of floor, and a picture hangs there.
    [Test]
    public void Check_ItemAgainstTheFarWall_IsFine()
    {
        LevelEdits.AddItem(_plan, "crate", At(12f, 3f), 0f);
        HasNone(Check(), "outside every room");
    }

    // A script reload empties the list but not what the last build said, which is what the panel used to go by.
    [Test]
    public void Heading_BeforeThisLevelIsChecked_DoesNotCallItClean()
    {
        LevelRebuild.RebuildInto(_plan, _catalog, _root, _grid, LevelGroups.All);
        Assert.IsTrue(LevelRebuild.KnowsProblemsOf(_plan));
        StringAssert.Contains("Not checked", LevelProblems.Heading(_plan));
        LevelProblems.Refresh(_plan, _root.transform, _grid);
        StringAssert.Contains("2 errors", LevelProblems.Heading(_plan));
        LevelPlan other = Make(ScriptableObject.CreateInstance<LevelPlan>());
        StringAssert.Contains("Not checked", LevelProblems.Heading(other));
    }

    // A script reload leaves the builder with no layout, and the check runs before anything is built again.
    [Test]
    public void Check_BeforeAnythingIsBuiltAgain_Works()
    {
        Check();
        typeof(PoliceStationBuilder).GetField("_layout", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);
        Has(LevelProblems.Check(_plan, _root.transform, _grid), Severity.Error, "can't reach the exit");
    }

    // Physics throws two bodies apart when play starts with one inside the other: a crate in a huge one put it 6 m up.
    [Test]
    public void Check_CrateInACrate_IsOneWarningNamingBoth()
    {
        LevelEdits.AddItem(_plan, "crate", At(3f, 4f), 0f);
        LevelEdits.AddItem(_plan, "crate", At(3.25f, 4.25f), 0f);
        List<LevelProblem> problems = Check();
        Has(problems, Severity.Warning, "Medium Crate 1", "Medium Crate 2", "inside", "(5003.25, 5004.25)");
        Assert.AreEqual(1, problems.Count(p => p.Message.Contains("Medium Crate")), string.Join("\n", problems));
    }

    [Test]
    public void Check_CrateInAFixedItem_IsAWarning()
    {
        LevelEdits.AddItem(_plan, "vending", At(3f, 4f), 0f);
        LevelEdits.AddItem(_plan, "crate", At(3.5f, 4f), 0f);
        Has(Check(), Severity.Warning, "Vending Machine", "Medium Crate", "inside");
    }

    // The crates are 1.5 m wide.
    [Test]
    public void Check_CratesSideBySide_AreFine()
    {
        LevelEdits.AddItem(_plan, "crate", At(2f, 4f), 0f);
        LevelEdits.AddItem(_plan, "crate", At(3.5f, 4f), 0f);
        HasNone(Check(), "inside");
    }

    // Turned an eighth, their corners' boxes cross while the crates themselves are a hand apart.
    [Test]
    public void Check_TurnedCratesThatMissEachOther_AreFine()
    {
        LevelEdits.AddItem(_plan, "crate", At(2f, 2f), 45f);
        LevelEdits.AddItem(_plan, "crate", At(3.25f, 3.25f), 45f);
        HasNone(Check(), "inside");
    }

    // Neither can move, so nothing happens when play starts.
    [Test]
    public void Check_FixedItemsInEachOther_AreFine()
    {
        LevelEdits.AddItem(_plan, "vending", At(3f, 4f), 0f);
        LevelEdits.AddItem(_plan, "vending", At(3.25f, 4f), 0f);
        HasNone(Check(), "inside");
    }

    // The crate's side is a hand short of the plain wall, and a caved-in one is wider.
    [Test]
    public void Check_CrateInACavedInWall_IsAWarning()
    {
        LevelEdits.AddItem(_plan, "crate", At(5f, 4f), 0f);
        HasNone(Check(), "inside");
        LevelEdits.PaintWall(_plan, false, Far + 24, Far, Far + 24, WallKind.CavedIn);
        Has(Check(), Severity.Warning, "Medium Crate", "inside", "caved-in", "(5005, 5004)");
    }

    // It can't be thrown, and a wreck half under the stones is what a caved-in wall looks like.
    [Test]
    public void Check_FixedItemInACavedInWall_IsFine()
    {
        LevelEdits.AddItem(_plan, "vending", At(5.3f, 4f), 0f);
        LevelEdits.PaintWall(_plan, false, Far + 24, Far, Far + 24, WallKind.CavedIn);
        HasNone(Check(), "inside");
    }

    [Test]
    public void Check_EnemyInACrate_IsAWarningNamingIt()
    {
        LevelEdits.AddItem(_plan, "crate", At(3f, 5f), 0f);
        LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(3f, 5f), 0f);
        Has(Check(), Severity.Warning, "West Officer", "Medium Crate 1");
    }

    [Test]
    public void Check_EnemyInAWall_CannotWalk()
    {
        LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(6f, 5f), 0f);
        Has(Check(), Severity.Error, "can't walk");
    }

    [Test]
    public void Check_NotWiredMarkers_AreNotes()
    {
        LevelEdits.SetMarker(_plan, MarkerKind.LevelStart, At(1f, 1f), 0f);
        LevelEdits.SetMarker(_plan, MarkerKind.Restart, At(2f, 1f), 0f);
        Assert.AreEqual(2, Check().Count(p => p.Severity == Severity.Note && p.Message.Contains("not wired yet")));
    }

    [Test]
    public void Check_PaintOnNoWall_IsAWarning()
    {
        _plan.Paints.Add(new WallPaint { X = Far + 4, Z = Far + 4, AlongX = true, Kind = WallKind.Glass });
        Has(Check(), Severity.Warning, "no wall", "(5001, 5001)");
    }

    [Test]
    public void Check_DoorOnNoWall_IsAWarning()
    {
        _plan.Openings.Add(new LevelOpening { Id = _plan.NextId(), AlongX = true, At = Far + 12, From = Far + 4, To = Far + 12 });
        Has(Check(), Severity.Warning, "no wall", "doorway");
    }

    [Test]
    public void Check_DoorHalfOnGlassHalfOnSolid_IsAnError()
    {
        Doorway();
        LevelEdits.PaintWall(_plan, false, Far + 24, Far + 12, Far + 24, WallKind.Glass);
        Has(Check(), Severity.Error, "doorway", "isn't wholly on one wall");
    }

    [Test]
    public void Check_WallEndingInsideADoor_IsAnError()
    {
        Doorway();
        Assert.IsTrue(LevelEdits.AddWall(_plan, true, Far + 12, Far + 24, Far + 40, out string why), why);
        Has(Check(), Severity.Error, "doorway", "split in two");
    }

    [Test]
    public void Check_RoomsLyingOverEachOther_IsAnError()
    {
        _plan.Rooms.Add(new LevelRoom { Id = _plan.NextId(), Name = "Closet", Rects = { new RectInt(Far + 4, Far + 4, 8, 8) } });
        Has(Check(), Severity.Error, "Closet", "West");
    }

    // ---- Lights

    // The lobby's own lights leave room on the shadow map for this many of the level's.
    private const int LampsBesideTheLobby = 8;

    // The rooms' own lights, which are in the scene and not in the plan, and some of the plan's in the room West.
    private void Lights(int lamps)
    {
        _catalog.Entries.Add(new CatalogEntry { Id = "ceilinglight", Name = "Ceiling Light", Prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/StandIns/Ceiling Light.prefab") });
        var look = Make(Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Station/Lobby Lighting.prefab")));
        // Its lights hang about a point well off its own.
        Vector2 corner = At(6f - 36f, 3f);
        look.transform.position = new Vector3(corner.x, 0f, corner.y);
        for (int i = 0; i < lamps; i++) LevelEdits.AddItem(_plan, "ceilinglight", At(1f + i % 4, 1f + i / 4), 0f);
    }

    [Test]
    public void Problems_TooManyLights_Warns()
    {
        Lights(LampsBesideTheLobby + 1);
        Has(Check(), Severity.Warning, "West", "shadows", "coarse");
    }

    [Test]
    public void Problems_AsManyLightsAsThereIsRoomFor_IsFine()
    {
        Lights(LampsBesideTheLobby);
        HasNone(Check(), "coarse");
    }

    [Test]
    public void Problems_LightsOnNoScreenTogether_AreFine()
    {
        Lights(LampsBesideTheLobby);
        LevelEdits.AddItem(_plan, "ceilinglight", At(300f, 3f), 0f);
        HasNone(Check(), "coarse");
    }

    [Test]
    public void Problems_LightsThatAreOff_AreNotCounted()
    {
        Lights(LampsBesideTheLobby);
        var off = Make(new GameObject("Off")).AddComponent<Light>();
        off.type = LightType.Spot;
        off.shadows = LightShadows.Soft;
        off.transform.position = new Vector3(At(3f, 3f).x, 3f, At(3f, 3f).y);
        off.enabled = false;
        HasNone(Check(), "coarse");
    }
}
