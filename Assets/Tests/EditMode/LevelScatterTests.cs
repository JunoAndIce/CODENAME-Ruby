using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>The brush that scatters small things along a drag, and takes them up again.</summary>
public class LevelScatterTests : LevelFixture
{
    private const string StandIns = "Assets/Prefabs/StandIns/";

    [SetUp]
    public void SetUp()
    {
        Entry("debris", "Debris", StandIns + "Debris.prefab");
        Entry("mug", "Mug", StandIns + "Mug.prefab", small: true);
        Entry("worktable", "Folding Table", StandIns + "Folding Table.prefab", top: 0.75f);
        Entry("crate", "Medium Crate", "Assets/Prefabs/Crate_Medium.prefab");
        Room(0, 0, 60, 24, "Office");
    }

    private static Vector2[] Stroke(params (float x, float z)[] points) => points.Select(point => At(point.x, point.z)).ToArray();
    private List<LevelItem> Along(string id, Vector2[] stroke, float density, float width, int seed = 1) => LevelScatter.Along(Plan, Catalog, id, stroke, density, width, seed);
    private bool Scatter(string id, out string why, params (float x, float z)[] points) => LevelEdits.Scatter(Plan, Catalog, id, Stroke(points), 1f, 2f, 1, out why);
    private FloorBox BoxOf(LevelItem item) => FloorBox.Of(item, Catalog);
    private static string Described(IEnumerable<LevelItem> items) => string.Join("\n", items.Select(JsonUtility.ToJson));

    [Test]
    public void Along_MatchesTheDensity([Values(1, 2, 3)] int seed)
    {
        Vector2[] tenMetres = Stroke((2f, 3f), (12f, 3f));
        Assert.That(Along("mug", tenMetres, 1f, 2f, seed).Count, Is.InRange(16, 24));
        Assert.That(Along("mug", tenMetres, 3f, 2f, seed).Count, Is.InRange(48, 72));
        Assert.That(Along("mug", tenMetres, 1f, 4f, seed).Count, Is.InRange(32, 48));
    }

    [Test]
    public void Along_AClick_PlacesOne() => Assert.AreEqual(1, Along("mug", Stroke((3f, 3f)), 1f, 2f).Count);

    // What is outlined during a drag must not jump about while the drag goes on.
    [Test]
    public void Along_ALongerStroke_KeepsWhatItHad()
    {
        List<LevelItem> some = Along("mug", Stroke((2f, 3f), (6f, 3f)), 1f, 2f), more = Along("mug", Stroke((2f, 3f), (6f, 3f), (9f, 4f)), 1f, 2f);
        Assert.Greater(more.Count, some.Count);
        Assert.AreEqual(Described(some), Described(more.Take(some.Count)));
    }

    [Test]
    public void Along_StaysUnderTheBrush()
    {
        foreach (LevelItem mug in Along("mug", Stroke((2f, 3f), (12f, 3f)), 4f, 1f)) Assert.LessOrEqual(Mathf.Abs(mug.Position.y - FarM - 3f), 0.5f);
    }

    [Test]
    public void Along_KeepsThemApart()
    {
        LevelItem there = LevelEdits.AddItem(Plan, "debris", At(5f, 3f), 20f);
        List<LevelItem> made = Along("debris", Stroke((2f, 3f), (12f, 3f)), 4f, 4f);
        Assert.Greater(made.Count, 4);
        made.Add(there);
        for (int i = 0; i < made.Count; i++)
            for (int j = i + 1; j < made.Count; j++)
                Assert.IsFalse(BoxOf(made[i]).Overlaps(BoxOf(made[j]), 0.001f), $"{made[i].Position} and {made[j].Position}");
    }

    [Test]
    public void Along_StaysOnFloorsAndOutOfSolids()
    {
        LevelItem crate = LevelEdits.AddItem(Plan, "crate", At(6f, 3f), 0f), table = LevelEdits.AddItem(Plan, "worktable", At(9f, 3f), 30f);
        Assert.IsTrue(LevelEdits.AddWall(Plan, false, Far + 48, Far, Far + 24, out string why), why);
        // Along the wall, over what stands there, through a wall and out of the building.
        List<LevelItem> made = Along("debris", Stroke((2f, 0.3f), (2f, 3f), (18f, 3f)), 2f, 3f);
        Assert.Greater(made.Count, 4);
        foreach (LevelItem item in made)
        {
            FloorBox box = BoxOf(item);
            Vector2 at = item.Position - At(0f, 0f);
            Assert.IsNotNull(LevelGeometry.RoomAt(Plan, item.Position), $"{at}");
            Assert.GreaterOrEqual(at.x - box.Reach.x, 0f, $"{at}");
            Assert.LessOrEqual(at.x + box.Reach.x, 15f, $"{at}");
            Assert.GreaterOrEqual(at.y - box.Reach.y, 0f, $"{at}");
            Assert.IsTrue(at.x + box.Reach.x < 12f || at.x - box.Reach.x > 12f, $"{at}");
            Assert.IsFalse(box.Overlaps(BoxOf(crate), 0.01f), $"{at}");
            Assert.IsFalse(box.Overlaps(BoxOf(table), 0.01f), $"{at}");
        }
    }

    [Test]
    public void Along_SmallThings_LandOnTables()
    {
        LevelItem table = LevelEdits.AddItem(Plan, "worktable", At(5f, 3f), 0f);
        List<LevelItem> made = Along("mug", Stroke((2f, 3f), (8f, 3f)), 4f, 2f);
        List<LevelItem> on = made.FindAll(mug => mug.On == table.Id);
        Assert.IsNotEmpty(on);
        Assert.IsTrue(on.All(mug => LevelGeometry.Covers(table, Catalog, mug.Position)));
        foreach (LevelItem mug in made.Except(on))
        {
            Assert.AreEqual(-1, mug.On);
            Assert.IsFalse(BoxOf(mug).Overlaps(BoxOf(table), 0.01f));
        }
    }

    [Test]
    public void Along_OnlyDecor()
    {
        Assert.IsFalse(Scatter("crate", out string why, (2f, 3f), (12f, 3f)));
        Assert.AreEqual("Only things nobody can bump into can be scattered.", why);
        Assert.IsEmpty(Plan.Items);
    }

    [Test]
    public void Scatter_WithNothingPicked_OrNowhereToGo_SaysSo()
    {
        Assert.IsFalse(Scatter(null, out string why, (2f, 3f)));
        StringAssert.Contains("Pick", why);
        Assert.IsFalse(Scatter("debris", out why, (40f, 40f), (45f, 40f)));
        StringAssert.Contains("Debris", why);
        Assert.IsFalse(LevelEdits.TakeUp(Plan, Catalog, "debris", Stroke((2f, 3f)), 2f, out why));
        StringAssert.Contains("Debris", why);
    }

    [Test]
    public void Under_TakesOnlyThePickedThing()
    {
        LevelItem debris = LevelEdits.AddItem(Plan, "debris", At(5f, 3f), 0f), far = LevelEdits.AddItem(Plan, "debris", At(5f, 5.5f), 0f);
        LevelItem mug = LevelEdits.AddItem(Plan, "mug", At(5f, 3f), 0f);
        CollectionAssert.AreEqual(new[] { debris }, LevelScatter.Under(Plan, "debris", Stroke((2f, 3f), (8f, 3f)), 2f));
        Assert.IsTrue(LevelEdits.TakeUp(Plan, Catalog, "debris", Stroke((2f, 3f), (8f, 3f)), 2f, out string why), why);
        CollectionAssert.AreEquivalent(new[] { far, mug }, Plan.Items);
    }

    [Test]
    public void AStroke_IsOneUndoStep()
    {
        LevelEdits.AddItem(Plan, "mug", At(1f, 1f), 0f);
        string before = Described(Plan.Items);
        Assert.IsTrue(Scatter("mug", out string why, (2f, 3f), (12f, 3f)), why);
        Assert.Greater(Plan.Items.Count, 10);
        CollectionAssert.AllItemsAreUnique(Plan.Items.Select(item => item.Id));
        Assert.IsFalse(Plan.Items.Exists(item => item.FromState));
        string scattered = Described(Plan.Items);
        Assert.IsTrue(LevelEdits.TakeUp(Plan, Catalog, "mug", Stroke((2f, 3f), (12f, 3f)), 2f, out why), why);
        Assert.AreEqual(before, Described(Plan.Items));
        Undo.PerformUndo();
        Assert.AreEqual(scattered, Described(Plan.Items));
        Undo.PerformUndo();
        Assert.AreEqual(before, Described(Plan.Items));
    }

    [Test]
    public void DensityAndWidth_KeepTheirBounds()
    {
        (float density, float width) = (LevelScatter.Density, LevelScatter.Width);
        Assert.AreEqual((1f, 2f), (density, width));
        LevelScatter.Density = 9f;
        LevelScatter.Width = 0f;
        Assert.AreEqual((4f, 0.5f), (LevelScatter.Density, LevelScatter.Width));
        (LevelScatter.Density, LevelScatter.Width) = (density, width);
    }
}
