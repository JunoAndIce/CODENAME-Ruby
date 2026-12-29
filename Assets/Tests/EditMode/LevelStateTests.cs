using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>Picking a room's state, who uses it and its kind, and what the problems list says of it afterwards.</summary>
public class LevelStateTests : DressingFixture
{
    private LevelRoom _room;

    [SetUp]
    public void SetUp()
    {
        _room = Room(0, 0, 40, 40, "Office");
        Arrange("Swept", Part(Spot.Middle, 3, Set("Debris", ("debris", 0f, 0f))));
        Arrange("Slumped", Part(Spot.Wall, 2, Set("Slump", ("rubble_l", 0f, 0f), ("debris", 2.5f, 0f))));
        Arrange("Emptied", Part(Spot.Middle, 4, Set("Bin", ("bin", 0f, 0f))));
        Arrange("Leaking", Part(Spot.Corner, 1, Set("Leak", ("debris", 0f, 0f)))).State = RoomState.Worn;
        LevelPiece table = Set("Table", ("worktable", 0f, 0f), ("mug", 0.3f, 0f));
        table.Content.Items[1].On = 1;
        Arrange("Camp", Part(Spot.Middle, 1, table)).Wolves = true;
        Arrange("Barricaded", Part(Spot.Wall, 1, Set("Barricade", ("barricade", 0f, 0f)))).Wolves = true;
    }

    private void SetState(RoomState state, params LevelRoom[] rooms) => LevelEdits.SetState(Plan, rooms, state, Catalog, Dressing);
    private void SetWolves(bool wolves, params LevelRoom[] rooms) => LevelEdits.SetWolves(Plan, rooms, wolves, Catalog, Dressing);
    private void Reroll(params LevelRoom[] rooms) => LevelEdits.Reroll(Plan, rooms, Catalog, Dressing);

    private List<LevelItem> Laid(LevelRoom room, bool wolves = false) => LevelEdits.DressingOf(Plan, room).FindAll(item => item.ForWolves == wolves);
    private static string Described(IEnumerable<LevelItem> items) => string.Join("\n", items.Select(JsonUtility.ToJson));

    // Only one arrangement for wrecked rooms, so a test knows which it gets.
    private void OnlyWreckedAs(params DressingPart[] parts)
    {
        Dressing.Arrangements.RemoveAll(a => a.State == RoomState.Wrecked && !a.Wolves);
        Arrange("The only one", parts);
    }

    [Test]
    public void SetState_DressesTheRoom()
    {
        SetState(RoomState.Wrecked, _room);
        Assert.AreEqual(RoomState.Wrecked, _room.State);
        Assert.AreNotEqual(0, _room.Damage.Seed);
        Assert.IsNotEmpty(Plan.Items);
        Assert.IsTrue(Plan.Items.All(item => item.FromState && !item.ForWolves && item.RoomId == _room.Id && item.Id > 0));
        CollectionAssert.AllItemsAreUnique(Plan.Items.Select(item => item.Id));
    }

    [Test]
    public void SetState_KeepsThingsOnWhatTheyStandOn()
    {
        Dressing.Arrangements.RemoveAll(a => a.Name == "Barricaded");
        SetWolves(true, _room);
        LevelItem table = Plan.Items.Single(item => item.CatalogId == "worktable"), mug = Plan.Items.Single(item => item.CatalogId == "mug");
        Assert.AreEqual(table.Id, mug.On);
        Assert.AreEqual(-1, table.On);
    }

    [Test]
    public void SetState_Again_KeepsWhatIsYours()
    {
        LevelItem placed = LevelEdits.AddItem(Plan, "bin", At(5f, 5f), 30f);
        SetState(RoomState.Wrecked, _room);
        LevelItem claimed = Laid(_room)[0];
        LevelEdits.EditItem(Plan, "Turn", claimed, () => claimed.Yaw = 45f, Catalog);
        List<int> others = Laid(_room).ConvertAll(item => item.Id);
        string yours = Described(new[] { placed, claimed });

        SetState(RoomState.Wrecked, _room);
        CollectionAssert.Contains(Plan.Items, placed);
        CollectionAssert.Contains(Plan.Items, claimed);
        Assert.AreEqual(yours, Described(new[] { placed, claimed }));
        Assert.IsNotEmpty(Laid(_room));
        Assert.IsFalse(Plan.Items.Exists(item => others.Contains(item.Id)));
    }

    [Test]
    public void SetState_Intact_TakesTheDamageAway()
    {
        SetWolves(true, _room);
        string theirs = Described(Laid(_room, true));
        SetState(RoomState.Wrecked, _room);
        Assert.IsNotEmpty(Laid(_room));
        SetState(RoomState.Intact, _room);
        Assert.IsEmpty(Laid(_room));
        Assert.IsNotEmpty(theirs);
        Assert.AreEqual(theirs, Described(Laid(_room, true)));
    }

    [Test]
    public void SetWolves_LeavesTheDamageAlone()
    {
        SetState(RoomState.Wrecked, _room);
        string damage = Described(Laid(_room));
        int seed = _room.Damage.Seed;
        SetWolves(true, _room);
        Assert.IsTrue(_room.Wolves);
        Assert.IsNotEmpty(Laid(_room, true));
        Assert.AreEqual(damage, Described(Laid(_room)));
        SetWolves(false, _room);
        Assert.IsFalse(_room.Wolves);
        Assert.AreEqual(damage, Described(Plan.Items));
        Assert.AreEqual(seed, _room.Damage.Seed);
    }

    [Test]
    public void Reroll_ReplacesBothHalves()
    {
        SetState(RoomState.Wrecked, _room);
        SetWolves(true, _room);
        for (int i = 0; i < 5; i++)
        {
            (int damage, int theirs) = (_room.Damage.Seed, _room.WolvesThings.Seed);
            string before = LevelDresser.ArrangementOf(_room, Dressing, false).Name, theirsBefore = LevelDresser.ArrangementOf(_room, Dressing, true).Name;
            List<int> ids = Plan.Items.ConvertAll(item => item.Id);
            Reroll(_room);
            Assert.AreNotEqual(damage, _room.Damage.Seed);
            Assert.AreNotEqual(theirs, _room.WolvesThings.Seed);
            Assert.AreNotEqual(before, LevelDresser.ArrangementOf(_room, Dressing, false).Name);
            Assert.AreNotEqual(theirsBefore, LevelDresser.ArrangementOf(_room, Dressing, true).Name);
            Assert.IsFalse(Plan.Items.Exists(item => ids.Contains(item.Id)));
            Assert.IsNotEmpty(Laid(_room));
            Assert.IsNotEmpty(Laid(_room, true));
        }
    }

    // Rubble fills a room to the walls, so what they brought has to be there first.
    [Test]
    public void Reroll_OfARubbleFilledRoom_KeepsRoomForTheWolves()
    {
        Dressing.Arrangements.RemoveAll(a => a.Name == "Barricaded");
        Arrange("Rubble").State = RoomState.RubbleFilled;
        SetWolves(true, _room);
        SetState(RoomState.RubbleFilled, _room);
        for (int i = 0; i < 5; i++)
        {
            Reroll(_room);
            Assert.IsTrue(Laid(_room, true).Exists(item => item.CatalogId == "worktable"));
            Assert.IsTrue(Laid(_room).Exists(LevelRubble.IsHeap));
        }
    }

    [Test]
    public void SetState_OnThreeRooms_GivesEachAnotherArrangement()
    {
        LevelRoom[] rooms = { _room, Room(60, 0, 40, 40, "Second"), Room(120, 0, 40, 40, "Third") };
        SetState(RoomState.Worn, rooms);
        SetState(RoomState.Wrecked, rooms);
        Assert.AreEqual(3, rooms.Select(room => LevelDresser.ArrangementOf(room, Dressing, false).Name).Distinct().Count());
    }

    [Test]
    public void SetState_OnThreeRooms_IsOneUndoStep()
    {
        LevelRoom[] rooms = { _room, Room(60, 0, 40, 40, "Second"), Room(120, 0, 40, 40, "Third") };
        SetState(RoomState.Worn, _room);
        LevelEdits.AddItem(Plan, "bin", At(5f, 5f), 0f);
        int revision = Plan.Revision;
        string before = EditorJsonUtility.ToJson(Plan);
        SetState(RoomState.Wrecked, rooms);
        Assert.IsTrue(rooms.All(room => room.State == RoomState.Wrecked && Laid(room).Count > 0));
        Assert.AreEqual(revision + 1, Plan.Revision);
        Undo.PerformUndo();
        Assert.AreEqual(before, EditorJsonUtility.ToJson(Plan));
    }

    [Test]
    public void SetKind_ChangesNoItems()
    {
        SetState(RoomState.Wrecked, _room);
        string items = Described(Plan.Items);
        LevelEdits.SetKind(Plan, new[] { _room }, "lobby");
        Assert.AreEqual("lobby", _room.Kind);
        Assert.IsNotEmpty(items);
        Assert.AreEqual(items, Described(Plan.Items));
    }

    [Test]
    public void SetState_ToOneNothingIsArrangedFor_StillTakesTheOldDamageAway()
    {
        SetState(RoomState.Wrecked, _room);
        SetState(RoomState.RubbleFilled, _room);
        Assert.IsEmpty(Plan.Items);
        StringAssert.Contains("RubbleFilled", _room.Damage.Faults.Single());
        SetState(RoomState.Wrecked, _room);
        Assert.IsEmpty(_room.Damage.Faults);
    }

    // ---- The problems list

    [Test]
    public void Problems_ShowWhatWasLeftOut()
    {
        OnlyWreckedAs(Part(Spot.Doorway, 1, Set("Debris", ("debris", 0f, 0f))));
        SetState(RoomState.Wrecked, _room);
        LevelProblem said = Check().Single(problem => problem.Message.Contains("left out"));
        Assert.AreEqual(Severity.Note, said.Severity);
        StringAssert.Contains("Office", said.Message);
        Assert.AreEqual(_room, LevelGeometry.RoomAt(Plan, new Vector2(said.Where.x, said.Where.z)));
    }

    [Test]
    public void Problems_ForgetTheDamagesNotes_NotTheWolves()
    {
        DressingPart byADoor = Part(Spot.Doorway, 1, Set("Debris", ("debris", 0f, 0f)));
        OnlyWreckedAs(byADoor);
        Dressing.Arrangements.RemoveAll(a => a.Wolves);
        Arrange("Theirs", byADoor).Wolves = true;
        SetState(RoomState.Wrecked, _room);
        SetWolves(true, _room);
        Assert.AreEqual(2, Check().Count(problem => problem.Message.Contains("left out")));
        SetState(RoomState.Intact, _room);
        StringAssert.Contains("Wolves", Check().Single(problem => problem.Message.Contains("left out")).Message);
    }

    [Test]
    public void Problems_ShowAMissingSet()
    {
        OnlyWreckedAs(new DressingPart { AnyOf = { null } });
        SetState(RoomState.Wrecked, _room);
        LevelProblem said = Check().Single(problem => problem.Message.Contains("The only one"));
        Assert.AreEqual(Severity.Error, said.Severity);
        StringAssert.Contains("Office", said.Message);
    }

    // A slump against a wall, then a doorway through that wall behind it.
    private void DoorwayBehindAHeap()
    {
        Dressing.Arrangements.RemoveAll(a => a.State == RoomState.Wrecked && a.Name != "Slumped");
        SetState(RoomState.Wrecked, _room);
        LevelItem heap = Laid(_room).Find(LevelRubble.IsHeap);
        Vector2 at = heap.Position / LevelPlan.Tick - new Vector2(Far, Far);
        float west = at.x, east = 40f - at.x, south = at.y, north = 40f - at.y, least = Mathf.Min(west, east, south, north);
        bool alongX = least == south || least == north;
        int along = Mathf.Clamp(Mathf.RoundToInt((alongX ? at.x : at.y) - 3f), 2, 32);
        Door(alongX, least == west || least == south ? 0 : 40, along, along + 6);
    }

    [Test]
    public void Problems_ADoorwayAddedLater_NamesTheHeap()
    {
        DoorwayBehindAHeap();
        Has(Check(), "Rubble Heap", "doorway");
    }

    [Test]
    public void Reroll_ClearsANewDoorway()
    {
        DoorwayBehindAHeap();
        Has(Check(), "standing in it");
        for (int i = 0; i < 10; i++)
        {
            Reroll(_room);
            HasNone(Check(), "standing in it");
        }
    }

    // ---- Picking rooms

    [Test]
    public void PickRoom_IgnoresWhatStandsOnIt()
    {
        LevelItem crate = LevelEdits.AddItem(Plan, "bin", At(5f, 5f), 0f);
        Assert.IsTrue(LevelGeometry.Pick(Plan, Catalog, At(5f, 5f), 0.1f, out LevelRef hit));
        Assert.AreEqual(Refs(crate)[0], hit);
        CollectionAssert.AreEqual(Refs(_room), LevelPlacing.PickRoom(Plan, At(5f, 5f), Refs(crate), false));
    }

    [Test]
    public void PickRoom_Adding_TakesMoreRooms_AndLetsThemGo()
    {
        LevelRoom second = Room(60, 0, 40, 40, "Second");
        LevelItem bin = LevelEdits.AddItem(Plan, "bin", At(5f, 5f), 0f);
        CollectionAssert.AreEqual(Refs(_room, second), LevelPlacing.PickRoom(Plan, At(20f, 5f), Refs(_room, bin), true));
        CollectionAssert.AreEqual(Refs(second), LevelPlacing.PickRoom(Plan, At(5f, 5f), Refs(_room, second), true));
        CollectionAssert.AreEqual(Refs(_room), LevelPlacing.PickRoom(Plan, At(50f, 50f), Refs(_room), true), "a miss keeps what is picked");
        CollectionAssert.IsEmpty(LevelPlacing.PickRoom(Plan, At(50f, 50f), Refs(_room), false));
    }

    // ---- Speed

    [Test]
    public void SetState_OnTheWholeLevel_IsQuick()
    {
        // As many rooms as Precinct Floor 1 has and about as large, each with a doorway to the next, the last the largest.
        Dressing.Arrangements.Clear();
        LevelPiece heap = Set("Slump", ("rubble_l", 0f, 0f), ("rubble_s", 2.2f, 0f), ("debris", 1f, 1.2f)), swept = Set("Swept", ("debris", 0f, 0f), ("debris", 1.6f, 0f), ("bin", 0.8f, 0.6f));
        foreach (string name in new[] { "One", "Two", "Three" }) Arrange(name, Part(Spot.Wall, 3, heap), Part(Spot.Corner, 2, swept), Part(Spot.Middle, 3, swept, heap));
        var rooms = new List<LevelRoom> { _room };
        for (int i = 1; i < 22; i++)
        {
            rooms.Add(Room(i * 40, 0, i == 21 ? 96 : 40, 36, $"Office {i}"));
            Door(false, i * 40, 12, 18);
        }
        LevelRoom last = rooms[^1];
        SetState(RoomState.Wrecked, rooms.ToArray());
        Rebuild();
        Assert.Greater(Plan.Items.Count, 300);

        var spent = Stopwatch.StartNew();
        Reroll(last);
        LevelRebuild.RebuildInto(Plan, Catalog, Root, Grid, Plan.Dirty);
        TestContext.WriteLine($"{spent.ElapsedMilliseconds} ms with {Plan.Items.Count} items");
        Assert.Less(spent.ElapsedMilliseconds, 500);
    }
}
