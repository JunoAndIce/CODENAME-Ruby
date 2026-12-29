using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Broken walls as the game meets them: its own grid is asked where a body can go and an officer's own eyes what they
/// see, on small levels built far from the origin.
/// </summary>
public class LevelDamageTests
{
    private const int Far = 20000;   // ticks: 5000 m
    private const float FarM = Far * LevelPlan.Tick;
    // Rubble lower than this is underfoot, and anything can stand in it.
    private const float Underfoot = 0.15f;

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
        _root = Make(new GameObject("Test Level")).AddComponent<LevelRoot>();
        _grid = Make(new GameObject("Test Level Grid")).AddComponent<PathGrid>();
        Room(0, "West");
        Room(24, "East");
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
    private static Vector3 OnFloor(float x, float z) => new(FarM + x, 0f, FarM + z);

    private void Room(int x, string name) =>
        Assert.IsTrue(LevelEdits.AddRoom(_plan, new RectInt(Far + x, Far, 24, 24), name, out _, out string why), why);

    // The wall the two rooms share.
    private void Between(WallKind kind) => LevelEdits.PaintWall(_plan, false, Far + 24, Far, Far + 24, kind);

    // In the wall the two rooms share, 2 m wide about z 3.
    private void Hole() =>
        Assert.IsTrue(LevelEdits.AddOpening(_plan, false, Far + 24, Far + 8, Far + 16, OpeningKind.BlastHole, out _, out string why), why);

    private List<LevelProblem> Check()
    {
        LevelRebuild.RebuildInto(_plan, _catalog, _root, _grid, LevelGroups.All);
        return LevelProblems.Check(_plan, _root.transform, _grid);
    }

    // Ruby is the scene's, not the plan's, and there is none here.
    private static IEnumerable<LevelProblem> Errors(List<LevelProblem> problems) => problems.Where(p => p.Severity == Severity.Error && !p.Message.Contains("no Ruby"));

    private bool Walkable(float x, float z)
    {
        Assert.IsTrue(_grid.WorldToCell(OnFloor(x, z), out Vector2Int cell), $"({x}, {z}) is off the grid");
        return _grid.IsWalkable(cell, PropRule.Careful);
    }

    private bool Reaches() => _grid.Reaches(OnFloor(3f, 3f), OnFloor(9f, 3f), PropRule.Forceful);

    // An officer in the middle of the west room, facing Ruby in the middle of the east one.
    private bool OfficerSeesRuby()
    {
        LevelEdits.AddEnemy(_plan, EnemyKind.Officer, At(3f, 3f), 90f);
        Check();
        GameObject ruby = Make(GameObject.CreatePrimitive(PrimitiveType.Capsule));
        ruby.transform.position = OnFloor(9f, 3f) + Vector3.up;
        Physics.SyncTransforms();
        var vision = new EnemyVision(_root.GetComponentInChildren<EnemyController>());
        Assert.IsTrue(vision.InView(ruby.transform.position), "she has to be in front of them for the wall to matter");
        return vision.WhatHides(ruby.transform.position, ruby.transform) == null;
    }

    private Transform Shell => _root.transform.Find("Shell");

    // What stands on the line between the rooms: its colliders, or everything drawn there, within `reach` of it.
    private IEnumerable<Renderer> DrawnAlongTheWall(float reach) => Shell.GetComponentsInChildren<Renderer>()
        .Where(r => !r.name.StartsWith("Floor") && r.bounds.min.x > FarM + 6f - reach && r.bounds.max.x < FarM + 6f + reach);

    private static Collider[] SolidAt(float x, float z)
    {
        Physics.SyncTransforms();
        return Physics.OverlapBox(OnFloor(x, z) + Vector3.up * 1.5f, new Vector3(0.05f, 1f, 0.05f));
    }

    [Test]
    public void Shattered_LetsBodiesAndSightThrough()
    {
        Between(WallKind.Shattered);
        Assert.IsTrue(OfficerSeesRuby(), "sight");
        for (float z = 1f; z <= 5f; z += 0.5f) Assert.IsTrue(Walkable(6f, z), $"the cell on the line at z {z}");
        Assert.IsTrue(Reaches());
    }

    [Test]
    public void Shattered_IsBuiltAndHasNoColliders()
    {
        Between(WallKind.Shattered);
        List<LevelProblem> problems = Check();
        Assert.That(Errors(problems), Is.Empty);
        Assert.That(DrawnAlongTheWall(1.5f).Count(r => r.name.StartsWith("Shard")), Is.GreaterThan(10), "glass on the floor");
        Assert.That(SolidAt(6f, 3f), Is.Empty);
        // From above, a frame that ran right across would look like something you can't cross.
        Assert.IsFalse(DrawnAlongTheWall(1.5f).Any(r => r.bounds.max.y > 1f && r.bounds.min.z < FarM + 3f && r.bounds.max.z > FarM + 3f));
    }

    [Test]
    public void Shattered_OnTheVoid_KeepsTheStreetEdge()
    {
        LevelEdits.PaintWall(_plan, true, Far, Far, Far + 24, WallKind.Shattered);
        Check();
        Assert.That(SolidAt(3f, 0f).Length, Is.EqualTo(1));
        Assert.IsFalse(Walkable(3f, 0f));
        Assert.IsTrue(Walkable(3f, 1f), "the room beside it");
    }

    [Test]
    public void CavedIn_BlocksBodiesAndSight()
    {
        Between(WallKind.CavedIn);
        Assert.IsFalse(OfficerSeesRuby(), "sight");
        for (float z = 0.5f; z <= 5.5f; z += 0.5f) Assert.IsFalse(Walkable(6f, z), $"the cell on the line at z {z}");
        Assert.IsFalse(Reaches());
        Collider bank = SolidAt(6f, 3f).Single();
        Assert.That(bank.bounds.size.x, Is.EqualTo(1f).Within(0.01f));
        Assert.That(bank.bounds.max.y, Is.EqualTo(6f).Within(0.01f));
        Assert.IsNull(bank.GetComponentInParent<Fixture>(), "a wall, not something to hide behind");
    }

    [Test]
    public void CavedIn_ShowsNothingYouCanWalkThrough()
    {
        Between(WallKind.CavedIn);
        Check();
        Bounds bank = SolidAt(6f, 3f).Single().bounds;
        Renderer[] broken = Shell.Find("Caved In").GetComponentsInChildren<Renderer>().Where(r => r.bounds.max.y > Underfoot).ToArray();
        Assert.That(broken.Length, Is.GreaterThan(10));
        foreach (Renderer piece in broken)
        {
            Assert.That(piece.bounds.min.x, Is.GreaterThanOrEqualTo(bank.min.x - 0.001f), piece.name);
            Assert.That(piece.bounds.max.x, Is.LessThanOrEqualTo(bank.max.x + 0.001f), piece.name);
            Assert.That(piece.bounds.min.z, Is.GreaterThanOrEqualTo(bank.min.z - 0.001f), piece.name);
            Assert.That(piece.bounds.max.z, Is.LessThanOrEqualTo(bank.max.z + 0.001f), piece.name);
        }
        Assert.That(broken.Select(r => Mathf.Round(r.bounds.max.y * 10f)).Distinct().Count(), Is.GreaterThan(4), "an uneven top");
    }

    [TestCase(WallKind.Solid)]
    [TestCase(WallKind.Glass)]
    [TestCase(WallKind.Frosted)]
    [TestCase(WallKind.Bars)]
    [TestCase(WallKind.Half)]
    [TestCase(WallKind.CavedIn)]
    public void BlastHole_InEveryWallKindThatBlocks_IsAWayThrough(WallKind kind)
    {
        Between(kind);
        Check();
        Assert.IsFalse(Reaches(), "whole, it blocks the way");
        Hole();
        List<LevelProblem> problems = Check();
        Assert.IsTrue(Reaches());
        Assert.IsTrue(Walkable(6f, 3f));
        Assert.That(Errors(problems), Is.Empty);
        Assert.That(DrawnAlongTheWall(3f).Any(r => r.name == "Rubble" || r.name == "Shard"), "what was blown out lies on the floor");
    }

    /// <summary>Scaled to nothing along one side, which leaves its surface facing nowhere.</summary>
    internal static bool IsSquashed(Renderer drawn)
    {
        Vector3 scale = drawn.transform.lossyScale;
        return Mathf.Approximately(scale.x * scale.y * scale.z, 0f);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BrokenGlass_HasNothingSquashedFlat(bool blastHole)
    {
        Between(blastHole ? WallKind.Glass : WallKind.Shattered);
        if (blastHole) Hole();
        Check();
        List<Renderer> shards = DrawnAlongTheWall(3f).Where(r => r.name == "Shard").ToList();
        Assert.That(shards, Is.Not.Empty);
        Assert.That(shards.Count(IsSquashed), Is.Zero);
    }

    [Test]
    public void BlastHole_LeavesTheDoorwayClear()
    {
        Hole();
        List<LevelProblem> problems = Check();
        Assert.IsFalse(problems.Any(p => p.Message.Contains("standing in it")), string.Join("\n", problems));
        Assert.That(SolidAt(6f, 2.1f), Is.Empty);
        Assert.That(SolidAt(6f, 3.9f), Is.Empty);
        foreach (Renderer drawn in Shell.GetComponentsInChildren<Renderer>().Where(r => r.name == "Ragged Edge" || r.name == "Rubble"))
        {
            Bounds b = drawn.bounds;
            if (b.max.y <= Underfoot) continue;
            Assert.IsFalse(b.max.z > FarM + 2.15f && b.min.z < FarM + 3.85f, $"{drawn.name} hangs in the way, from z {b.min.z - FarM:0.00} to {b.max.z - FarM:0.00}");
        }
    }

    [Test]
    public void BlastHole_HasRaggedEdgesInTheWallsOwnMaterial()
    {
        Between(WallKind.Frosted);
        Hole();
        Check();
        Material wall = Shell.Find("Glass Walls").GetComponentsInChildren<Renderer>().First(r => r.name.StartsWith("Wall")).sharedMaterial;
        Renderer[] ragged = Shell.GetComponentsInChildren<Renderer>().Where(r => r.name == "Ragged Edge").ToArray();
        Assert.That(ragged.Length, Is.GreaterThan(4));
        Assert.That(ragged.Select(r => r.sharedMaterial).Distinct(), Is.EqualTo(new[] { wall }));
    }

    [Test]
    public void Openings_InShatteredGlass_AreRefused()
    {
        Between(WallKind.Shattered);
        Assert.IsFalse(LevelEdits.AddOpening(_plan, false, Far + 24, Far + 8, Far + 16, OpeningKind.Doorway, out _, out string why));
        Assert.That(why, Does.Contain("already open"));
        Assert.That(_plan.Openings, Is.Empty);
    }

    [Test]
    public void Shattered_PaintedOverADoorway_IsSaidToMakeItPointless()
    {
        Assert.IsTrue(LevelEdits.AddOpening(_plan, false, Far + 24, Far + 8, Far + 16, OpeningKind.Doorway, out _, out string why), why);
        Between(WallKind.Shattered);
        List<LevelProblem> problems = Check();
        Assert.IsTrue(problems.Any(p => p.Severity == Severity.Warning && p.Message.Contains("doorway") && p.Message.Contains("already open")), string.Join("\n", problems));
        Assert.That(Errors(problems), Is.Empty);
    }

    [Test]
    public void Stamp_OfShatteredGlassOverADoorway_IsRefused()
    {
        LevelPlan source = Make(ScriptableObject.CreateInstance<LevelPlan>());
        Assert.IsTrue(LevelEdits.DrawWall(source, false, 0, 0, 24, WallKind.Shattered, out string why), why);
        LevelClipboard clip = LevelEdits.Copy(source, new[] { new LevelRef(LevelElement.Wall, source.Walls[0].Id) });
        Hole();
        Assert.IsFalse(LevelEdits.Fits(_plan, clip, new Vector2Int(Far + 24, Far), out why));
        Assert.That(why, Does.Contain("already open"));
        Undo.ClearUndo(source);
    }

    [Test]
    public void Damage_IsTheSameAfterEveryRebuild()
    {
        LevelEdits.PaintWall(_plan, true, Far, Far, Far + 24, WallKind.CavedIn);
        LevelEdits.PaintWall(_plan, true, Far + 24, Far, Far + 24, WallKind.Shattered);
        Hole();
        Check();
        string[] first = Shapes();
        Check();
        Assert.That(first.Length, Is.GreaterThan(60));
        Assert.That(Shapes(), Is.EqualTo(first));

        string[] Shapes() => Shell.GetComponentsInChildren<Transform>()
            .Select(t => $"{t.name} {t.position - OnFloor(0f, 0f):F3} {t.eulerAngles:F2} {t.lossyScale:F3}").ToArray();
    }

    [Test]
    public void Damage_DiffersFromOneWallToTheNext()
    {
        Between(WallKind.CavedIn);
        LevelEdits.PaintWall(_plan, false, Far, Far, Far + 24, WallKind.CavedIn);
        Check();
        Transform[] banks = Shell.Find("Caved In").Cast<Transform>().ToArray();
        Assert.That(banks.Length, Is.EqualTo(2));
        Assert.That(Heights(banks[0]), Is.Not.EqualTo(Heights(banks[1])));

        static float[] Heights(Transform bank) => bank.GetComponentsInChildren<Renderer>().Select(r => r.bounds.max.y).ToArray();
    }

    // A saved plan holds the numbers, so a kind added in the middle would turn every level's glass into something else.
    [Test]
    public void NewKinds_KeepTheOldNumbers()
    {
        Assert.That(new[] { WallKind.Solid, WallKind.Glass, WallKind.Frosted, WallKind.Bars, WallKind.Half, WallKind.Open }.Select(k => (int)k), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5 }));
        Assert.That(new[] { OpeningKind.Doorway, OpeningKind.DoubleDoor, OpeningKind.Locked }.Select(k => (int)k), Is.EqualTo(new[] { 0, 1, 2 }));
    }

    [Test]
    public void WallKinds_AreEachDrawnInTheirOwnColour()
    {
        // Solid and open share white: a solid wall isn't drawn, and an open one is dotted.
        WallKind[] kinds = System.Enum.GetValues(typeof(WallKind)).Cast<WallKind>().Where(k => k != WallKind.Open).ToArray();
        for (int i = 0; i < kinds.Length; i++)
            for (int j = i + 1; j < kinds.Length; j++)
            {
                Color a = LevelDrawing.ColourOf(kinds[i]), b = LevelDrawing.ColourOf(kinds[j]);
                Assert.That(Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b), Is.GreaterThan(0.3f), $"{kinds[i]} and {kinds[j]}");
            }
    }
}
