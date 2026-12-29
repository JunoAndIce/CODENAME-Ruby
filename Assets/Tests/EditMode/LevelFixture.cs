using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>
/// A plan, a catalog and a root to build under, far from the origin as TestFloor is, because edit mode runs every loaded
/// scene in one physics scene.
/// </summary>
public abstract class LevelFixture
{
    protected const int Far = 20000;   // ticks: 5000 m
    protected const float FarM = Far * LevelPlan.Tick;

    private readonly List<Object> _made = new();
    protected LevelPlan Plan;
    protected LevelCatalog Catalog;
    protected LevelRoot Root;
    protected PathGrid Grid;

    [SetUp]
    public void SetUpLevel()
    {
        Plan = Make(ScriptableObject.CreateInstance<LevelPlan>());
        Catalog = Make(ScriptableObject.CreateInstance<LevelCatalog>());
        Root = Make(new GameObject("Test Level")).AddComponent<LevelRoot>();
        Grid = Make(new GameObject("Test Level Grid")).AddComponent<PathGrid>();
    }

    [TearDown]
    public void TearDownLevel()
    {
        // This plan's steps only: the tests may run in an Editor whose undo history someone still wants.
        Undo.ClearUndo(Plan);
        foreach (Object made in _made) if (made != null) Object.DestroyImmediate(made);
        _made.Clear();
    }

    protected T Make<T>(T made) where T : Object
    {
        _made.Add(made);
        return made;
    }

    protected CatalogEntry Entry(string id, string name, string prefabPath, float top = 0f, bool small = false, float yawOffset = 0f)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        Assert.IsNotNull(prefab, prefabPath);
        var entry = new CatalogEntry { Id = id, Name = name, Prefab = prefab, TopHeight = top, Small = small, YawOffset = yawOffset };
        Catalog.Entries.Add(entry);
        return entry;
    }

    protected static Vector2 At(float x, float z) => new(FarM + x, FarM + z);

    protected LevelRoom Room(int x, int z, int width, int depth, string name)
    {
        Assert.IsTrue(LevelEdits.AddRoom(Plan, new RectInt(Far + x, Far + z, width, depth), name, out LevelRoom room, out string why), why);
        return room;
    }

    protected static LevelRef[] Refs(params object[] elements) => elements.Select(element => element switch
    {
        LevelRoom room => new LevelRef(LevelElement.Room, room.Id),
        LevelItem item => new LevelRef(LevelElement.Item, item.Id),
        LevelEnemy enemy => new LevelRef(LevelElement.Enemy, enemy.Id),
        _ => throw new System.ArgumentException($"No reference to a {element.GetType().Name}."),
    }).ToArray();

    protected List<LevelProblem> Rebuild() => LevelRebuild.RebuildInto(Plan, Catalog, Root, Grid, LevelGroups.All);

    protected List<LevelProblem> Check()
    {
        Rebuild();
        return LevelProblems.Check(Plan, Root.transform, Grid);
    }

    protected Transform Built(string name) => Root.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == name);

    protected static void Has(IEnumerable<LevelProblem> problems, params string[] words) => Assert.IsTrue(
        problems.Any(p => words.All(p.Message.Contains)), $"nothing with {string.Join(", ", words)} in:\n{string.Join("\n", problems)}");

    protected static void HasNone(IEnumerable<LevelProblem> problems, string word) =>
        Assert.IsFalse(problems.Any(p => p.Message.Contains(word)), $"\"{word}\" in:\n{string.Join("\n", problems)}");

    protected static void Near(Vector2 expected, Vector2 actual) =>
        Assert.That(Vector2.Distance(expected, actual), Is.LessThan(0.01f), $"expected {expected - At(0f, 0f)}, was {actual - At(0f, 0f)}");
}
