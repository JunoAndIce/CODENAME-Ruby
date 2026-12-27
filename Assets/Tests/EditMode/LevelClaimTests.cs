using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>What a state made belongs to its room and goes with it, until somebody touches it by itself.</summary>
public class LevelClaimTests : LevelFixture
{
    private const string StandIns = "Assets/Prefabs/StandIns/";
    private LevelRoom _office;

    [SetUp]
    public void SetUp()
    {
        Entry("worktable", "Folding Table", StandIns + "Folding Table.prefab", top: 0.75f);
        Entry("mug", "Mug", StandIns + "Glass Shards.prefab", small: true);
        _office = Room(0, 0, 40, 24, "Office");
    }

    private LevelItem Dressed(string id, float x, float z, LevelRoom room = null)
    {
        LevelItem item = LevelEdits.AddItem(Plan, id, At(x, z), 0f);
        // Set here, because adding it on a table by hand would claim the table.
        item.On = LevelEdits.Footing(Plan, Catalog, id, At(x, z));
        item.FromState = item.ForWolves = true;
        item.RoomId = (room ?? _office).Id;
        return item;
    }

    private LevelItem ByHand(string id, float x, float z) =>
        LevelEdits.AddItem(Plan, id, At(x, z), 0f, on: LevelEdits.Footing(Plan, Catalog, id, At(x, z)));

    private static void IsTheRooms(LevelItem item, LevelRoom room) =>
        Assert.AreEqual((true, true, room.Id), (item.FromState, item.ForWolves, item.RoomId));
    private static void IsClaimed(LevelItem item) =>
        Assert.AreEqual((false, false, -1), (item.FromState, item.ForWolves, item.RoomId));

    private void Moved(params LevelRef[] sel) =>
        Assert.IsTrue(LevelEdits.Move(Plan, sel, new Vector2Int(4, 0), new Vector2(1f, 0f), out string why, Catalog), why);

    [Test]
    public void Move_Turn_Mirror_AnItemAlone_ClaimsIt()
    {
        LevelItem moved = Dressed("worktable", 2f, 2f), turned = Dressed("worktable", 5f, 2f), mirrored = Dressed("worktable", 8f, 2f), left = Dressed("worktable", 8f, 5f);
        Moved(Refs(moved));
        Assert.IsTrue(LevelEdits.Turn(Plan, Refs(turned), out _, Catalog));
        Assert.IsTrue(LevelEdits.Mirror(Plan, Refs(mirrored), out _, Catalog));
        IsClaimed(moved);
        IsClaimed(turned);
        IsClaimed(mirrored);
        IsTheRooms(left, _office);
    }

    [TestCase("position"), TestCase("yaw"), TestCase("scale"), TestCase("mirror"), TestCase("entry")]
    public void Edit_AnItemsField_ClaimsIt(string field)
    {
        LevelItem table = Dressed("worktable", 2f, 2f);
        LevelEdits.EditItem(Plan, "Edit", table, field switch
        {
            "position" => () => table.Position += Vector2.one,
            "yaw" => () => table.Yaw = 30f,
            "scale" => () => table.Scale = Vector3.one * 1.2f,
            "mirror" => () => table.Mirror = true,
            _ => (Action)(() => table.CatalogId = "mug"),
        }, Catalog);
        IsClaimed(table);
    }

    [Test]
    public void Claim_WhatStandsOnIt_StaysTheRooms()
    {
        LevelItem table = Dressed("worktable", 3f, 3f), mug = Dressed("mug", 3.5f, 3f);
        Moved(Refs(table));
        IsClaimed(table);
        IsTheRooms(mug, _office);
        Near(At(4.5f, 3f), mug.Position);
        Assert.AreEqual(table.Id, mug.On);
    }

    // Its room could otherwise clear a table that stands in another one.
    [Test]
    public void Claim_WhatStandsOnIt_GoesWithATableThatLeavesTheRoom([Values] bool byField)
    {
        LevelRoom store = Room(60, 0, 24, 24, "Store");
        LevelItem table = Dressed("worktable", 3f, 3f), mug = Dressed("mug", 3.5f, 3f), left = Dressed("mug", 7f, 3f);
        if (byField) LevelEdits.EditItem(Plan, "Edit", table, () => table.Position = At(18f, 3f), Catalog);
        else Assert.IsTrue(LevelEdits.Move(Plan, Refs(table), new Vector2Int(60, 0), new Vector2(15f, 0f), out string why, Catalog), why);
        Assert.AreSame(store, LevelGeometry.RoomAt(Plan, mug.Position));
        IsClaimed(table);
        IsClaimed(mug);
        Assert.AreEqual(table.Id, mug.On);
        IsTheRooms(left, _office);
    }

    // Otherwise a reroll would take the table away from under something nobody asked it to touch.
    [Test]
    public void Claim_ByHandOnADressedTable_ClaimsTheTable()
    {
        LevelItem table = Dressed("worktable", 3f, 3f);
        ByHand("mug", 3.5f, 3f);
        IsClaimed(table);

        LevelItem under = Dressed("worktable", 3f, 5f), moved = ByHand("mug", 2.5f, 5f);
        under.FromState = under.ForWolves = true;
        under.RoomId = _office.Id;
        moved.Position = At(2f, 5f);
        Moved(Refs(moved));
        Assert.AreEqual(under.Id, moved.On);
        IsClaimed(under);

        LevelItem table3 = Dressed("worktable", 7f, 3f), mug3 = Dressed("mug", 7.5f, 3f);
        LevelEdits.EditItem(Plan, "Turn", mug3, () => mug3.Yaw = 40f, Catalog);
        IsClaimed(mug3);
        IsClaimed(table3);
    }

    [Test]
    public void Move_Turn_Mirror_TheRoom_CarriesItsDressing()
    {
        LevelItem table = Dressed("worktable", 3f, 2f), mug = Dressed("mug", 3.5f, 2f), mine = ByHand("worktable", 7f, 4f);
        Moved(Refs(_office));
        Near(At(4f, 2f), table.Position);
        Near(At(4.5f, 2f), mug.Position);
        Near(At(7f, 4f), mine.Position);

        // Its middle is at (6, 3), so (4, 2) goes to (5, 5) on a clockwise turn, and to (7, 5) flipped after.
        Assert.IsTrue(LevelEdits.Turn(Plan, Refs(_office), out string why, Catalog), why);
        Near(At(5f, 5f), table.Position);
        Assert.AreEqual(90f, table.Yaw);
        Assert.IsTrue(LevelEdits.Mirror(Plan, Refs(_office), out why, Catalog), why);
        Near(At(7f, 5f), table.Position);
        Assert.IsTrue(table.Mirror);
        IsTheRooms(table, _office);
        IsTheRooms(mug, _office);
        Assert.AreEqual(table.Id, mug.On);
    }

    // The mug is the room's and the table, once moved, is not: the room goes and leaves the table behind.
    [Test]
    public void Move_TheRoom_FromUnderAClaimedTable_PutsItsDressingOnTheFloor()
    {
        LevelItem table = Dressed("worktable", 3f, 3f), mug = Dressed("mug", 3.5f, 3f);
        Moved(Refs(table));
        Assert.IsTrue(LevelEdits.Move(Plan, Refs(_office), new Vector2Int(0, 40), Vector2.up * 10f, out _, Catalog));
        Near(At(4.5f, 13f), mug.Position);
        Near(At(4f, 3f), table.Position);
        Assert.AreEqual(-1, mug.On);
    }

    // An old plan can have rooms over each other, and then the floor under an item says the wrong one.
    [Test]
    public void Move_ARoomOutOfAnother_ClaimsNothing()
    {
        LevelRoom store = Room(60, 0, 24, 24, "Store");
        LevelItem table = Dressed("worktable", 17f, 3f, store);
        store.Rects[0] = new RectInt(Far + 20, Far, 24, 24);
        table.Position = At(7f, 3f);
        Moved(Refs(store));
        IsTheRooms(table, store);
    }

    [Test]
    public void Move_TheRoomAndItsItemsTogether_ClaimsNothing()
    {
        LevelItem table = Dressed("worktable", 3f, 2f);
        Moved(Refs(_office, table));
        Near(At(4f, 2f), table.Position);
        IsTheRooms(table, _office);
    }

    [Test]
    public void Duplicate_TheRoom_CopiesItsDressing()
    {
        Dressed("worktable", 3f, 2f);
        Dressed("mug", 3.5f, 2f);
        LevelClipboard clip = LevelEdits.Copy(Plan, Refs(_office));
        LevelEdits.Paste(Plan, clip, clip.Anchor + new Vector2Int(0, 40), out string why, Catalog);
        Assert.IsNull(why);
        LevelRoom copy = Plan.Rooms.Single(room => room != _office);
        Assert.AreEqual(2, LevelEdits.DressingOf(Plan, _office).Count);
        Assert.AreEqual(2, LevelEdits.DressingOf(Plan, copy).Count);
        foreach (LevelItem item in LevelEdits.DressingOf(Plan, copy)) IsTheRooms(item, copy);
        LevelItem table = LevelEdits.DressingOf(Plan, copy).Single(item => item.CatalogId == "worktable");
        Near(At(3f, 12f), table.Position);
        Assert.AreEqual(table.Id, LevelEdits.DressingOf(Plan, copy).Single(item => item.CatalogId == "mug").On);
    }

    [Test]
    public void Duplicate_AnItemWithoutItsRoom_IsClaimed()
    {
        LevelItem table = Dressed("worktable", 3f, 2f);
        LevelRef made = LevelEdits.Duplicate(Plan, Refs(table), out _, Catalog).Single();
        IsClaimed(Plan.Items.Single(item => item.Id == made.Id));
        IsTheRooms(table, _office);
    }

    [Test]
    public void Delete_TheRoom_TakesItsDressing()
    {
        LevelRoom store = Room(60, 0, 24, 24, "Store");
        Dressed("worktable", 3f, 2f);
        LevelItem mine = ByHand("worktable", 7f, 4f), theirs = Dressed("worktable", 17f, 3f, store);
        Assert.IsTrue(LevelEdits.Delete(Plan, Refs(_office), out _));
        CollectionAssert.AreEquivalent(new[] { mine, theirs }, Plan.Items);
        Undo.PerformUndo();
        Assert.AreEqual(3, Plan.Items.Count);
    }

    [Test]
    public void CutRect_DropsDressingOffTheFloor()
    {
        LevelItem kept = Dressed("worktable", 3f, 2f), mine = ByHand("worktable", 9f, 4f);
        Dressed("worktable", 9f, 2f);
        Dressed("mug", 9.5f, 2f);
        Assert.IsTrue(LevelEdits.CutRect(Plan, _office, new RectInt(Far + 30, Far, 10, 24), out string why), why);
        CollectionAssert.AreEquivalent(new[] { kept, mine }, Plan.Items);
        Assert.IsTrue(Plan.Dirty.HasFlag(LevelGroups.Items));
        Undo.PerformUndo();
        Assert.AreEqual(4, Plan.Items.Count);
        Assert.AreEqual(1, Plan.Rooms.Single().Rects.Count);
        Assert.AreEqual(40, Plan.Rooms.Single().Rects[0].width);
    }

    // Its middle can still be in the room while the rest of it sticks through the new wall.
    [Test]
    public void CutRect_DropsDressingTheNewWallGoesThrough()
    {
        LevelItem flush = Dressed("worktable", 3f, LevelGeometry.HalfSize(new LevelItem { CatalogId = "worktable" }, Catalog).y + 0.1f);
        LevelItem mine = ByHand("worktable", 7.2f, 4f);
        Dressed("worktable", 7.2f, 2f);
        Dressed("mug", 6.8f, 2f);
        Assert.IsTrue(LevelEdits.CutRect(Plan, _office, new RectInt(Far + 30, Far, 10, 24), out string why, Catalog), why);
        CollectionAssert.AreEquivalent(new[] { flush, mine }, Plan.Items);
    }
}
