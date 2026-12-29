using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>Small things stand on furniture, and go wherever it goes.</summary>
public class LevelOnTopTests : LevelFixture
{
    private const string StandIns = "Assets/Prefabs/StandIns/";
    private const float WorktableTop = 0.75f;

    [SetUp]
    public void SetUp()
    {
        Entry("worktable", "Folding Table", StandIns + "Folding Table.prefab", top: WorktableTop);
        Entry("officechair", "Office Chair", StandIns + "Office Chair.prefab", small: true);
        // Any small thing that is only drawn does for a mug.
        Entry("mug", "Mug", StandIns + "Glass Shards.prefab", small: true);
        Entry("gone", "Gone", StandIns + "Glass Shards.prefab").Prefab = null;
        Room(0, 0, 48, 24, "Office");
    }

    private LevelItem Table(float x, float z, float yaw = 0f) => LevelEdits.AddItem(Plan, "worktable", At(x, z), yaw);
    private LevelItem Place(string id, float x, float z) =>
        LevelEdits.AddItem(Plan, id, At(x, z), 0f, on: LevelEdits.Footing(Plan, Catalog, id, At(x, z)));
    private LevelItem Found(LevelItem item) => Plan.Items.Find(i => i.Id == item.Id);

    private static float Lowest(Transform built) => built.GetComponentsInChildren<Renderer>().Min(r => r.bounds.min.y);

    [Test]
    public void AddItem_OverATable_StandsOnIt()
    {
        LevelItem table = Table(3f, 3f), mug = Place("mug", 3.5f, 3f);
        Assert.AreEqual(table.Id, mug.On);
        Rebuild();
        Assert.That(Lowest(Built("Mug 1")), Is.EqualTo(Lowest(Built("Folding Table 1")) + WorktableTop).Within(0.01f));
    }

    [Test]
    public void AddItem_SmallOnBareFloor_StandsOnTheFloor()
    {
        Table(3f, 3f);
        LevelItem mug = Place("mug", 3f, 4f);
        Assert.AreEqual(-1, mug.On);
        Rebuild();
        Assert.That(Lowest(Built("Mug 1")), Is.EqualTo(0f).Within(0.01f));
    }

    // It has a body of its own, which would join the table's and weigh it down.
    [Test]
    public void AddItem_NotSmall_OverATable_StandsOnTheFloor()
    {
        Table(3f, 3f);
        Assert.AreEqual(-1, Place("officechair", 3f, 3f).On);
        Assert.AreEqual(-1, Place("worktable", 3f, 3f).On);
    }

    [Test]
    public void Build_PutsItUnderWhatItStandsOn()
    {
        // Before its table in the plan, as an undone and redone pair can be.
        LevelItem mug = Place("mug", 3f, 3f), table = Table(3f, 3f);
        mug.On = table.Id;
        Rebuild();
        Transform built = Built("Mug 1");
        Assert.AreSame(Built("Folding Table 1"), built.parent);
        Near(At(3f, 3f), new Vector2(built.position.x, built.position.z));
        Assert.IsEmpty(built.GetComponentsInChildren<Collider>());
        Assert.IsEmpty(built.GetComponentsInChildren<Rigidbody>());
        Assert.IsTrue(built.gameObject.hideFlags.HasFlag(HideFlags.NotEditable), "locked like the rest of the level");
        Rebuild();
        Assert.IsFalse(Root.gameObject.scene.GetRootGameObjects().Any(go => go.name == "Mug 1"), "taken for something put there by hand");
    }

    // The heap's stones aren't even, so the middle of what it draws moves as it turns. The box that stops a body must not.
    [TestCase(0f, false, 1f)]
    [TestCase(35f, false, 1f)]
    [TestCase(190f, true, 1f)]
    [TestCase(80f, true, 1.5f)]
    public void Item_StandsWhereThePlanHasIt_HoweverItIsTurned(float yaw, bool mirror, float scale)
    {
        Entry("heap", "Heap", "Assets/Prefabs/StandIns/Rubble Heap.prefab");
        LevelEdits.AddItem(Plan, "heap", At(5f, 5f), yaw, mirror).Scale = Vector3.one * scale;
        Rebuild();
        BoxCollider box = Root.GetComponentsInChildren<BoxCollider>().Single(c => c.name.StartsWith("Heap"));
        Vector3 middle = box.transform.TransformPoint(box.center);
        Assert.Less(Vector2.Distance(At(5f, 5f), new Vector2(middle.x, middle.z)), 0.003f);
    }

    [Test]
    public void MoveTurnMirror_TheTable_CarriesIt()
    {
        LevelItem table = Table(3f, 3f), mug = Place("mug", 3.5f, 3.25f);
        Assert.IsTrue(LevelEdits.Move(Plan, Refs(table), default, new Vector2(1f, 1f), out string why, Catalog), why);
        Near(At(4.5f, 4.25f), mug.Position);
        LevelEdits.Turn(Plan, Refs(table), out _, Catalog);
        Near(At(4f, 4f), table.Position);
        Near(At(4.25f, 3.5f), mug.Position);
        Assert.AreEqual(90f, mug.Yaw);
        LevelEdits.Mirror(Plan, Refs(table), out _, Catalog);
        Near(At(4f, 4f), table.Position);
        Near(At(3.75f, 3.5f), mug.Position);
        Assert.IsTrue(mug.Mirror);
        Assert.AreEqual(table.Id, mug.On);
    }

    [Test]
    public void MoveTurnMirror_BothSelected_MovesItOnce()
    {
        LevelItem table = Table(3f, 3f), mug = Place("mug", 3.5f, 3f);
        LevelEdits.Move(Plan, Refs(table, mug), default, new Vector2(1f, 0f), out _, Catalog);
        Near(At(4.5f, 3f), mug.Position);
        Assert.AreEqual(table.Id, mug.On);
    }

    [Test]
    public void EditItem_TheTable_CarriesIt()
    {
        LevelItem table = Table(3f, 3f), mug = Place("mug", 3.5f, 3f);
        LevelEdits.EditItem(Plan, "Turn", table, () => table.Yaw = 90f, Catalog);
        Near(At(3f, 2.5f), mug.Position);
        Assert.AreEqual(90f, mug.Yaw);
        LevelEdits.EditItem(Plan, "Move", table, () => table.Position = At(5f, 3f), Catalog);
        Near(At(5f, 2.5f), mug.Position);
        LevelEdits.EditItem(Plan, "Mirror item", table, () => table.Mirror = true, Catalog);
        Near(At(5f, 3.5f), mug.Position);
        LevelEdits.EditItem(Plan, "Scale item", table, () => table.Scale *= 2f, Catalog);
        Near(At(5f, 4f), mug.Position);
        Assert.AreEqual(Vector3.one, mug.Scale);
        Assert.AreEqual(table.Id, mug.On);
    }

    [Test]
    public void EditItem_ItsTableIntoAChair_DropsItToTheFloor()
    {
        LevelItem table = Table(3f, 3f), mug = Place("mug", 3f, 3f);
        LevelEdits.EditItem(Plan, "Change item", table, () => table.CatalogId = "officechair", Catalog);
        Assert.AreEqual(-1, mug.On);
    }

    [Test]
    public void Move_TheSmallThing_FindsItsNewFooting()
    {
        LevelItem first = Table(3f, 3f), second = Table(7f, 3f), mug = Place("mug", 3f, 3f);
        Assert.AreEqual(first.Id, mug.On);
        LevelEdits.Move(Plan, Refs(mug), default, new Vector2(4f, 0f), out _, Catalog);
        Assert.AreEqual(second.Id, mug.On);
        LevelEdits.Move(Plan, Refs(mug), default, new Vector2(0f, 2f), out _, Catalog);
        Assert.AreEqual(-1, mug.On);
        LevelEdits.EditItem(Plan, "Move", mug, () => mug.Position = At(3f, 3f), Catalog);
        Assert.AreEqual(first.Id, mug.On);
    }

    [Test]
    public void Delete_TheTable_TakesItToo()
    {
        LevelItem table = Table(3f, 3f), mug = Place("mug", 3f, 3f);
        Assert.IsTrue(LevelEdits.Delete(Plan, Refs(table), out string why), why);
        Assert.IsEmpty(Plan.Items);
        Undo.PerformUndo();
        Assert.AreEqual(2, Plan.Items.Count);
        Assert.AreEqual(table.Id, Found(mug).On);
    }

    [Test]
    public void Paste_KeepsItOnItsOwnCopy()
    {
        LevelItem table = Table(3f, 3f), mug = Place("mug", 3.5f, 3f);
        LevelClipboard both = LevelEdits.Copy(Plan, Refs(table)), alone = LevelEdits.Copy(Plan, Refs(mug));
        List<LevelRef> made = LevelEdits.Paste(Plan, both, both.Anchor + new Vector2Int(0, 8), out _, Catalog);
        Assert.AreEqual(2, made.Count);
        LevelItem newTable = Plan.Items.Find(i => i.Id == made[0].Id), newMug = Plan.Items.Find(i => i.Id == made[1].Id);
        Near(At(3f, 5f), newTable.Position);
        Near(At(3.5f, 5f), newMug.Position);
        Assert.AreEqual(newTable.Id, newMug.On);

        LevelRef onFloor = LevelEdits.Paste(Plan, alone, alone.Anchor + new Vector2Int(20, 0), out _, Catalog).Single();
        Assert.AreEqual(-1, Plan.Items.Find(i => i.Id == onFloor.Id).On);
        LevelRef beside = LevelEdits.Paste(Plan, alone, alone.Anchor + new Vector2Int(-2, 0), out _, Catalog).Single();
        Assert.AreEqual(table.Id, Plan.Items.Find(i => i.Id == beside.Id).On, "pasted over a table");
    }

    [Test]
    public void Problems_OnNothing_Warns()
    {
        LevelItem table = Table(3f, 3f), chair = Place("officechair", 6f, 3f), lost = LevelEdits.AddItem(Plan, "gone", At(9f, 3f), 0f);
        Place("mug", 3f, 3f).On = 999;
        Place("mug", 6f, 3f).On = chair.Id;
        Place("mug", 9f, 3f).On = lost.Id;
        // The table was made smaller, or moved by an older version of the editor.
        Place("mug", 3f, 5f).On = table.Id;
        List<LevelProblem> problems = Rebuild();
        for (int i = 1; i <= 4; i++)
        {
            Has(problems, $"Mug {i} at", "floor");
            Assert.That(Lowest(Built($"Mug {i}")), Is.EqualTo(0f).Within(0.01f));
            Assert.AreEqual("Items", Built($"Mug {i}").parent.name);
        }
    }

    [Test]
    public void Problems_StillNameEveryItem()
    {
        LevelEdits.AddItem(Plan, "gone", At(9f, 3f), 0f);
        Table(3f, 3f);
        Place("mug", 3f, 3f);
        Place("officechair", 3f, 20f);
        Has(Check(), "Office Chair 1 at", "outside every room");
    }

    [Test]
    public void Remake_KeepsTicksSetByHand()
    {
        LevelCatalog catalog = Make(Object.Instantiate(AssetDatabase.LoadAssetAtPath<LevelCatalog>(PoliceStationBuilder.CatalogPath)));
        CatalogEntry shards = catalog.Find("shards"), table = catalog.Find("worktable");
        shards.Small = true;
        table.TopHeight = 0.5f;
        catalog.Find("counter").TopHeight = 0f;
        // Without their prefabs they are written again from the files, as a remake writes them, and no file changes.
        foreach (string id in new[] { "shards", "worktable", "counter" }) catalog.Find(id).Prefab = null;
        Assert.AreEqual(3, PoliceStationBuilder.FillCatalog(catalog, remake: false));
        Assert.IsTrue(catalog.Find("shards").Small);
        Assert.AreEqual(0.5f, catalog.Find("worktable").TopHeight);
        Assert.That(catalog.Find("counter").TopHeight, Is.EqualTo(1.1f).Within(0.01f), "one with none set is measured");
    }

    [TestCase("table", 0f)]
    [TestCase("desk", 0f)]
    [TestCase("worktable", 0.75f)]
    [TestCase("counter", 1.1f)]
    [TestCase("kitchenette", 0.9f)]
    [TestCase("cabinet", 1.3f)]
    [TestCase("fridge", 0.9f)]
    [TestCase("crate_s", 0f)]
    public void ShippedTops_AreAsHighAsTheirPrefabs(string id, float height)
    {
        CatalogEntry entry = AssetDatabase.LoadAssetAtPath<LevelCatalog>(PoliceStationBuilder.CatalogPath).Find(id);
        Assert.That(entry.TopHeight, Is.EqualTo(LevelCatalog.Footprint(entry.Prefab).size.y).Within(0.02f));
        if (height > 0f) Assert.That(entry.TopHeight, Is.EqualTo(height).Within(0.02f));
        Assert.That(entry.TopHeight, Is.InRange(0.3f, 1.35f));
    }
}
