using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>The sets and arrangements that come with the editor, laid in every room piece that comes with it.</summary>
public class LevelShippedDressingTests
{
    private static readonly RoomState[] Damaged = { RoomState.Worn, RoomState.Wrecked, RoomState.RubbleFilled };
    private const int Seeds = 5;

    private static LevelCatalog Catalog() => AssetDatabase.LoadAssetAtPath<LevelCatalog>("Assets/Prefabs/Level/LevelCatalog.asset");

    private static LevelDressing Shipped()
    {
        LevelDressing dressing = LevelRebuild.Dressing(out string why);
        Assert.IsNotNull(dressing, why);
        return dressing;
    }

    private static IEnumerable<LevelPiece> SetsOf(LevelDressing dressing) =>
        dressing.Kinds.SelectMany(kind => kind.LiesAbout).Concat(dressing.Arrangements.SelectMany(a => a.Parts).SelectMany(part => part.AnyOf.Concat(part.OrElse))).Distinct();

    [Test]
    public void Arrangements_AreSeveralForEveryState([ValueSource(nameof(Damaged))] RoomState state)
    {
        LevelDressing dressing = Shipped();
        foreach (RoomKind kind in dressing.Kinds)
        {
            string[] names = dressing.Arrangements.Where(a => !a.Wolves && a.State == state && (a.Kinds.Count == 0 || a.Kinds.Contains(kind.Name))).Select(a => a.Name).ToArray();
            CollectionAssert.AllItemsAreUnique(names);
            Assert.GreaterOrEqual(names.Length, 3, $"{kind.Name}, {state}");
        }
    }

    [Test]
    public void Kinds_HaveSetsOfTheirOwn()
    {
        LevelDressing dressing = Shipped();
        // "plain" is what a room drawn by hand is until it is told otherwise.
        CollectionAssert.IsSubsetOf(LevelShippedPieceTests.RoomNames.Select(name => name.ToLowerInvariant()).Append("plain"), dressing.Kinds.Select(kind => kind.Name));
        foreach (RoomKind kind in dressing.Kinds) Assert.GreaterOrEqual(kind.LiesAbout.Where(set => set != null).Distinct().Count(), 2, kind.Name);
    }

    [Test]
    public void Sets_HoldOnlyItems()
    {
        LevelPiece[] sets = SetsOf(Shipped()).ToArray();
        Assert.IsNotEmpty(sets);
        foreach (LevelPiece set in sets)
        {
            Assert.IsNotNull(set, "a set that is named is missing");
            Assert.AreEqual(LevelPieces.Sets, set.Category, set.name);
            LevelClipboard content = set.Content;
            Assert.IsNotEmpty(content.Items, set.name);
            Assert.AreEqual(0, content.Rooms.Count + content.Walls.Count + content.Openings.Count + content.Enemies.Count, $"{set.name} holds more than items");
        }
    }

    [Test]
    public void Sets_AreAllUsed() =>
        CollectionAssert.IsSubsetOf(LevelPieces.All().Where(piece => piece.Category == LevelPieces.Sets).Select(piece => piece.name), SetsOf(Shipped()).Select(set => set.name));

    [Test]
    public void State_LeavesEveryRoomPieceWhole([ValueSource(typeof(LevelShippedPieceTests), nameof(LevelShippedPieceTests.RoomNames))] string name, [ValueSource(nameof(Damaged))] RoomState state)
    {
        LevelDressing dressing = Shipped();
        LevelCatalog catalog = Catalog();
        using var yard = new LevelShippedPieceTests.Yard(LevelPieces.Find(name));
        List<LevelRoom> rooms = yard.Plan.Rooms.FindAll(room => !room.Outside);
        foreach (LevelRoom room in rooms) AssertWaysJoined(yard, room, "before anything was laid");

        LevelEdits.SetState(yard.Plan, rooms, state, catalog, dressing);
        for (int seed = 0; seed < Seeds; seed++)
        {
            if (seed > 0) LevelEdits.Reroll(yard.Plan, rooms, catalog, dressing);
            yard.RebuildItems();
            string how = string.Join(", ", rooms.Select(room => $"{room.Name} {LevelDresser.ArrangementOf(room, dressing, false).Name} (seed {room.Damage.Seed})"));
            Assert.IsEmpty(yard.Problems, $"{how}\n{string.Join("\n", yard.Problems)}");
            foreach (LevelRoom room in rooms)
            {
                AssertWaysJoined(yard, room, how);
                List<LevelItem> laid = yard.Plan.Items.FindAll(item => item.FromState && item.RoomId == room.Id);
                Assert.IsNotEmpty(laid, $"nothing at all was laid: {how}");
                if (state == RoomState.Worn) AssertOnlyTheKindsOwnIsSolid(laid, dressing.Kinds.Find(kind => kind.Name == room.Kind), catalog, how);
                if (state == RoomState.Wrecked && SquareMetres(room) > 30f) Assert.IsTrue(laid.Exists(LevelRubble.IsHeap), $"no heap in {room.Name}: {how}\n{string.Join("\n", room.Damage.LeftOut)}");
            }
        }
    }

    private static void AssertOnlyTheKindsOwnIsSolid(List<LevelItem> laid, RoomKind kind, LevelCatalog catalog, string how)
    {
        HashSet<string> own = kind.LiesAbout.SelectMany(set => set.Content.Items).Select(item => item.CatalogId).ToHashSet();
        foreach (LevelItem item in laid)
            if (!own.Contains(item.CatalogId)) Assert.AreEqual(ItemHeft.Decor, LevelCatalog.Describe(catalog.Find(item.CatalogId).Prefab).heft, $"{item.CatalogId}: {how}");
    }

    // ---- The Wolves

    private static readonly string[] Appliances = { "kettle", "hotplate", "microwave", "fridge" };

    [Test]
    public void Wolves_HaveAPlanningRoomASleepingRoomAndAKitchen() =>
        CollectionAssert.AreEquivalent(new[] { "Planning room", "Sleeping room", "Kitchen" }, Shipped().Arrangements.Where(a => a.Wolves).Select(a => a.Name));

    [Test]
    public void Wolves_BringEveryKindOfThing([ValueSource(typeof(LevelShippedPieceTests), nameof(LevelShippedPieceTests.RoomNames))] string name, [Values("Planning room", "Sleeping room", "Kitchen")] string arrangement)
    {
        // Only the one, so it is the one every room gets.
        LevelDressing dressing = Object.Instantiate(Shipped());
        LevelCatalog catalog = Catalog();
        var plan = ScriptableObject.CreateInstance<LevelPlan>();
        try
        {
            dressing.Arrangements.RemoveAll(a => a.Wolves && a.Name != arrangement);
            LevelEdits.Paste(plan, LevelPieces.Find(name).Content, Vector2Int.zero, out string refused);
            Assert.IsNull(refused);
            LevelEdits.SetWolves(plan, plan.Rooms, true, catalog, dressing);
            for (int seed = 0; seed < Seeds; seed++)
            {
                if (seed > 0) LevelEdits.Reroll(plan, plan.Rooms, catalog, dressing);
                foreach (LevelRoom room in plan.Rooms.FindAll(room => SquareMetres(room) > 30f))
                {
                    List<string> brought = plan.Items.FindAll(item => item.ForWolves && item.RoomId == room.Id).ConvertAll(item => item.CatalogId);
                    string how = $"in {room.Name} (seed {room.WolvesThings.Seed}), only {string.Join(", ", brought)}\n{string.Join("\n", room.WolvesThings.LeftOut)}";
                    foreach (string thing in new[] { "worktable", "worklamp", "cables", "bedroll" }) CollectionAssert.Contains(brought, thing, how);
                    Assert.IsTrue(brought.Exists(Appliances.Contains), $"no appliance {how}");
                    Assert.That(brought.Count(id => id == "ceilinglight"), Is.InRange(1, 2), how);
                }
            }
        }
        finally
        {
            Undo.ClearUndo(plan);
            Object.DestroyImmediate(plan);
            Object.DestroyImmediate(dressing);
        }
    }

    [Test]
    public void Wolves_LeaveEveryRoomPieceWhole([ValueSource(typeof(LevelShippedPieceTests), nameof(LevelShippedPieceTests.RoomNames))] string name, [Values] RoomState state)
    {
        LevelDressing dressing = Shipped();
        LevelCatalog catalog = Catalog();
        using var yard = new LevelShippedPieceTests.Yard(LevelPieces.Find(name));
        List<LevelRoom> rooms = yard.Plan.Rooms.FindAll(room => !room.Outside);
        // Into the damage first, as when the box is ticked after the state is picked. A reroll lays them the other way round.
        LevelEdits.SetState(yard.Plan, rooms, state, catalog, dressing);
        LevelEdits.SetWolves(yard.Plan, rooms, true, catalog, dressing);
        for (int seed = 0; seed < Seeds; seed++)
        {
            if (seed > 0) LevelEdits.Reroll(yard.Plan, rooms, catalog, dressing);
            yard.RebuildItems();
            string how = string.Join(", ", rooms.Select(room => $"{room.Name} {LevelDresser.ArrangementOf(room, dressing, true).Name} (seeds {room.Damage.Seed}, {room.WolvesThings.Seed})"));
            Assert.IsEmpty(yard.Problems, $"{how}\n{string.Join("\n", yard.Problems)}");
            foreach (LevelRoom room in rooms) AssertWaysJoined(yard, room, how);
        }
    }

    private static float SquareMetres(LevelRoom room) => room.Rects.Sum(rect => rect.width * rect.height) * LevelPlan.Tick * LevelPlan.Tick;

    // Through the room itself: the street outside joins everything.
    private static void AssertWaysJoined(LevelShippedPieceTests.Yard yard, LevelRoom room, string how)
    {
        Room built = yard.Room(room.Name);
        List<Vector3> ways = yard.View(room.Name).WaysOut.ToList();
        Vector3 origin = LevelShippedPieceTests.Yard.World(0f, 0f);
        if (ways.Count < 2) return;
        HashSet<Vector2Int> reached = yard.Reached(ways[0], at => !built.Contains(at + origin) && !ways.Exists(way => VelocityUtil.FlatDistance(way, at + origin) < 0.6f));
        foreach (Vector3 way in ways)
        {
            Assert.IsTrue(yard.Grid.WorldToCell(way, out Vector2Int cell));
            Assert.IsTrue(reached.Any(there => (there - cell).sqrMagnitude <= 2), $"{room.Name}: the doorway at {way - origin} can't be walked to from the one at {ways[0] - origin}: {how}");
        }
    }
}
