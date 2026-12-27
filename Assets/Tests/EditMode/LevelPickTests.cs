using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>What a click or a drawn box takes from a level plan, and where a drag puts it.</summary>
public class LevelPickTests
{
    private const float Reach = 0.2f;

    private LevelPlan _plan;
    private LevelCatalog _catalog;
    private readonly List<GameObject> _prefabs = new();

    [SetUp]
    public void SetUp()
    {
        _plan = ScriptableObject.CreateInstance<LevelPlan>();
        _catalog = ScriptableObject.CreateInstance<LevelCatalog>();
        AddEntry("counter", new Vector3(4f, 1f, 1f));
        AddEntry("cup", new Vector3(0.2f, 0.2f, 0.2f));
    }

    [TearDown]
    public void TearDown()
    {
        Undo.ClearUndo(_plan);
        Object.DestroyImmediate(_plan);
        Object.DestroyImmediate(_catalog);
        foreach (GameObject prefab in _prefabs) Object.DestroyImmediate(prefab);
        _prefabs.Clear();
    }

    private void AddEntry(string id, Vector3 size)
    {
        GameObject prefab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        prefab.transform.localScale = size;
        _prefabs.Add(prefab);
        _catalog.Entries.Add(new CatalogEntry { Id = id, Name = id, Prefab = prefab });
    }

    private LevelRef Room(int x, int z, int w, int h)
    {
        Assert.IsTrue(LevelEdits.AddRoom(_plan, new RectInt(x, z, w, h), "Room", out LevelRoom room, out string why), why);
        return new LevelRef(LevelElement.Room, room.Id);
    }

    private LevelRef Item(string id, float x, float z, float yaw = 0f) =>
        new(LevelElement.Item, LevelEdits.AddItem(_plan, id, new Vector2(x, z), yaw).Id);

    private LevelRef Picked(float x, float z)
    {
        Assert.IsTrue(LevelGeometry.Pick(_plan, _catalog, new Vector2(x, z), Reach, out LevelRef hit), "nothing was picked");
        return hit;
    }

    [Test]
    public void Pick_EnemyOnARoomFloor_PicksTheEnemy()
    {
        LevelRef room = Room(0, 0, 40, 40);
        LevelEnemy enemy = LevelEdits.AddEnemy(_plan, EnemyKind.Officer, new Vector2(5f, 5f), 0f);
        Assert.AreEqual(new LevelRef(LevelElement.Enemy, enemy.Id), Picked(5.2f, 5f));
        Assert.AreEqual(room, Picked(8f, 8f));
    }

    [Test]
    public void Pick_NearAWallLine_PicksTheWallNotTheRoom()
    {
        LevelRef room = Room(0, 0, 40, 40);
        Assert.IsTrue(LevelEdits.AddWall(_plan, true, 20, 8, 24, out string why), why);
        var wall = new LevelRef(LevelElement.Wall, _plan.Walls[0].Id);
        Assert.AreEqual(wall, Picked(4f, 5.15f));
        Assert.AreEqual(room, Picked(4f, 5.5f));
        Assert.AreEqual(room, Picked(8f, 5f), "past the wall's end");
    }

    [Test]
    public void Pick_ADoorwayInAFreeWall_PicksTheDoorway()
    {
        Room(0, 0, 40, 40);
        Assert.IsTrue(LevelEdits.AddWall(_plan, false, 20, 0, 40, out string why), why);
        Assert.IsTrue(LevelEdits.AddOpening(_plan, false, 20, 8, 16, OpeningKind.Doorway, out LevelOpening door, out why), why);
        Assert.AreEqual(new LevelRef(LevelElement.Opening, door.Id), Picked(5.1f, 3f));
    }

    [Test]
    public void Pick_ATurnedItem_FollowsItsFootprint()
    {
        LevelRef room = Room(0, 0, 80, 80);
        LevelRef counter = Item("counter", 10f, 10f, 90f);
        Assert.AreEqual(counter, Picked(10f, 11.8f), "along its length");
        Assert.AreEqual(room, Picked(11.5f, 10f), "off its side, where it would reach if it weren't turned");
    }

    [Test]
    public void Pick_ACupOnACounter_PicksTheCup()
    {
        LevelRef cup = Item("cup", 10f, 10f);
        LevelRef counter = Item("counter", 10f, 10f);
        Assert.AreEqual(cup, Picked(10f, 10f));
        Assert.AreEqual(counter, Picked(11f, 10f));
    }

    [Test]
    public void Pick_AnItemTheCatalogLost_CanStillBePicked()
    {
        LevelRef lost = Item("gone", 10f, 10f);
        Assert.AreEqual(lost, Picked(10.1f, 10f));
    }

    [Test]
    public void Pick_WhereThereIsNothing_PicksNothing() =>
        Assert.IsFalse(LevelGeometry.Pick(_plan, _catalog, Vector2.zero, Reach, out _));

    [Test]
    public void BoxSelect_TakesRoomsByCentreAndItemsByPosition()
    {
        LevelRef near = Room(0, 0, 20, 20);
        Room(20, 0, 40, 20);
        LevelRef counter = Item("counter", 5.9f, 1f);
        Item("cup", 6.1f, 1f);
        List<LevelRef> taken = LevelGeometry.BoxSelect(_plan, Rect.MinMaxRect(-1f, -1f, 6f, 6f));
        CollectionAssert.AreEquivalent(new[] { near, counter }, taken);
    }

    [Test]
    public void DragStep_LandsWhatIsDraggedOnTheGrid()
    {
        LevelGeometry.DragStep(new Vector2(1.1f, 2f), new Vector2(1f, 0.1f), SnapMode.Half, false, out _, out Vector2 metres);
        Assert.AreEqual(0.9f, metres.x, 1e-4f);
        Assert.AreEqual(0f, metres.y, 1e-4f);
    }

    [Test]
    public void DragStep_Free_MovesItemsExactlyAndRoomsByTicks()
    {
        LevelGeometry.DragStep(Vector2.zero, new Vector2(0.33f, 0f), SnapMode.Free, false, out _, out Vector2 metres);
        Assert.AreEqual(0.33f, metres.x, 1e-4f);
        LevelGeometry.DragStep(Vector2.zero, new Vector2(0.33f, 0f), SnapMode.Free, true, out Vector2Int ticks, out metres);
        Assert.AreEqual(new Vector2Int(1, 0), ticks);
        Assert.AreEqual(0.25f, metres.x, 1e-4f, "items dragged with a room move as far as it does");
    }
}
