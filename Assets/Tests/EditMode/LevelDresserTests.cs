using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>Dressing a room from sets: where they go, what they keep clear of, and what it says when they don't fit.</summary>
public class LevelDresserTests : DressingFixture
{
    private const int Seeds = 50;
    private const float WallHalf = 0.2f;

    // ---- What the tests build

    private LevelRoom Wrecked(int x, int z, int width, int depth, string name = "Office")
    {
        LevelRoom room = Room(x, z, width, depth, name);
        room.State = RoomState.Wrecked;
        return room;
    }

    private Dressed Dress(LevelRoom room, int seed, bool wolves = false)
    {
        room.Half(wolves).Seed = seed;
        return LevelDresser.Dress(Plan, room, Catalog, Dressing, wolves);
    }

    // Each seed's dressing in the plan and built, with only that in it beside what was there.
    private void ForEachSeed(LevelRoom room, Action<int, List<LevelItem>> look)
    {
        List<LevelItem> byHand = Plan.Items.ToList();
        for (int seed = 0; seed < Seeds; seed++)
        {
            List<LevelItem> made = Dress(room, seed).Items;
            Plan.Items.AddRange(made);
            look(seed, made);
            Plan.Items = byHand.ToList();
        }
    }

    private static string Described(IEnumerable<LevelItem> items) => string.Join("\n", items.Select(JsonUtility.ToJson));
    private static bool IsAWallAt(LevelRoom room, Vector2 at) =>
        LevelGeometry.Outline(room).Any(line => DistanceTo(line, at) < 0.03f);
    private static float DistanceTo((Vector2 from, Vector2 to) line, Vector2 at)
    {
        Vector2 along = line.to - line.from;
        return Vector2.Distance(at, line.from + along * Mathf.Clamp01(Vector2.Dot(at - line.from, along) / along.sqrMagnitude));
    }
    private float Deep(LevelItem item) => LevelCatalog.Footprint(Catalog.Find(item.CatalogId).Prefab).size.z;

    // ---- The tests

    [Test]
    public void Dress_SameSeed_SameItems()
    {
        LevelPiece table = Set("Table", ("worktable", 0f, 0f), ("mug", 0.3f, 0f));
        table.Content.Items[1].On = 1;
        Arrange("One", Part(Spot.Wall, 2, Set("Slump", ("rubble_l", 0f, 1f))), Part(Spot.Middle, 4, Set("Debris", ("debris", 0f, 0f)), table));
        LevelRoom room = Wrecked(0, 0, 40, 40);
        string first = Described(Dress(room, 7).Items);
        Assert.IsNotEmpty(first);
        Assert.AreEqual(first, Described(Dress(room, 7).Items));
        Assert.AreNotEqual(first, Described(Dress(room, 8).Items));
    }

    [Test]
    public void Dress_ChangesNothingInThePlan()
    {
        LevelPiece slump = Set("Slump", ("rubble_l", 0f, 1f));
        Arrange("One", Part(Spot.Wall, 2, slump));
        LevelRoom room = Wrecked(0, 0, 40, 40);
        room.Damage.Seed = 3;
        string plan = EditorJsonUtility.ToJson(Plan), set = EditorJsonUtility.ToJson(slump);
        Assert.AreEqual(2, LevelDresser.Dress(Plan, room, Catalog, Dressing, false).Items.Count);
        Assert.AreEqual(plan, EditorJsonUtility.ToJson(Plan));
        Assert.AreEqual(set, EditorJsonUtility.ToJson(slump));
    }

    [Test]
    public void Dress_MarksWhatItMade()
    {
        LevelPiece table = Set("Table", ("mug", 0.3f, 0f), ("worktable", 0f, 0f));
        table.Content.Items[0].On = 2;
        Arrange("One", Part(Spot.Middle, 2, table));
        Arrange("Theirs", Part(Spot.Middle, 1, table)).Wolves = true;
        LevelRoom room = Wrecked(0, 0, 60, 60);
        room.Wolves = true;

        List<LevelItem> made = Dress(room, 1).Items;
        Assert.AreEqual(4, made.Count);
        Assert.IsTrue(made.All(item => item.FromState && !item.ForWolves && item.RoomId == room.Id));
        Assert.AreEqual(4, made.Select(item => item.Id).Distinct().Count());
        foreach (LevelItem mug in made.Where(item => item.CatalogId == "mug"))
        {
            LevelItem under = made.Single(item => item.Id == mug.On);
            Assert.AreEqual("worktable", under.CatalogId);
            Assert.That(Vector2.Distance(under.Position, mug.Position), Is.EqualTo(0.3f).Within(0.001f));
        }
        Assert.IsTrue(Dress(room, 1, wolves: true).Items.All(item => item.FromState && item.ForWolves));
    }

    [TestCase(false), TestCase(true)]
    public void Dress_AWallSet_HasItsBackToTheWall(bool lShaped)
    {
        // Off its own middle, so a set put down by its middle would show.
        Arrange("One", Part(Spot.Wall, 1, Set("Slump", ("rubble_s", 3f, 5f), ("debris", 3f, 5.5f))));
        LevelRoom room = Wrecked(0, 0, 40, 40);
        if (lShaped) Assert.IsTrue(LevelEdits.CutRect(Plan, room, new RectInt(Far + 20, Far + 20, 20, 20), out string why), why);
        var faced = new HashSet<int>();
        ForEachSeed(room, (seed, made) =>
        {
            LevelItem low = made.Single(item => item.CatalogId == "rubble_s");
            Vector2 back = low.Position + LevelGeometry.Turned(Vector2.down * (Deep(low) * 0.5f + WallHalf), low.Yaw);
            Assert.IsTrue(IsAWallAt(room, back), $"seed {seed}: the back is at {back - At(0f, 0f)}, turned {low.Yaw}");
            faced.Add(Mathf.RoundToInt(Mathf.Repeat(low.Yaw, 360f)));
        });
        CollectionAssert.AreEquivalent(new[] { 0, 90, 180, 270 }, faced);
    }

    [Test]
    public void Dress_AlongOneWall_KeepsToIt()
    {
        DressingPart slumps = Part(Spot.Wall, 3, Set("Slump", ("rubble_s", 0f, 0f)));
        slumps.AlongOneWall = true;
        Arrange("One side gone", slumps);
        var faced = new HashSet<float>();
        ForEachSeed(Wrecked(0, 0, 40, 40), (seed, made) =>
        {
            Assert.AreEqual(3, made.Count, $"seed {seed}");
            faced.Add(made.Select(item => item.Yaw).Distinct().Single());
        });
        Assert.Greater(faced.Count, 1, "always the same wall");
    }

    [Test]
    public void Dress_OrElse_IsLaidOnlyWhereNoneOfTheOthersFits()
    {
        DressingPart heaps = Part(Spot.Wall, 1, Set("Heap", ("rubble_l", 0f, 0f)));
        heaps.OrElse.Add(Set("Bin", ("bin", 0f, 0f)));
        Arrange("One", heaps);
        ForEachSeed(Wrecked(0, 0, 40, 40), (seed, made) => Assert.AreEqual("rubble_l", made.Single().CatalogId, $"seed {seed}"));
        ForEachSeed(Wrecked(60, 0, 8, 8), (seed, made) => Assert.AreEqual("bin", made.Single().CatalogId, $"seed {seed}"));
    }

    [Test]
    public void Dress_OrElseMissing_IsAFault()
    {
        DressingPart heaps = Part(Spot.Wall, 1, Set("Heap", ("rubble_l", 0f, 0f)));
        heaps.OrElse.Add(null);
        Arrange("One", heaps);
        Assert.IsNotEmpty(LevelDresser.Dress(Plan, Wrecked(0, 0, 40, 40), Catalog, Dressing, false).Faults);
    }

    [Test]
    public void Dress_ACornerSet_IsInACorner()
    {
        Arrange("One", Part(Spot.Corner, 1, Set("Corner", ("bin", 4f, 4f), ("debris", 5.5f, 5.5f))));
        LevelRoom room = Wrecked(0, 0, 40, 30);
        var corners = new HashSet<(bool, bool)>();
        ForEachSeed(room, (seed, made) =>
        {
            Vector2[] outline = LevelGeometry.Outline(made.Single(item => item.CatalogId == "bin"), Catalog);
            float west = outline.Min(p => p.x) - FarM, east = FarM + 10f - outline.Max(p => p.x);
            float south = outline.Min(p => p.y) - FarM, north = FarM + 7.5f - outline.Max(p => p.y);
            Assert.That(Mathf.Min(west, east), Is.LessThan(0.5f), $"seed {seed}");
            Assert.That(Mathf.Min(south, north), Is.LessThan(0.5f), $"seed {seed}");
            corners.Add((west < east, south < north));
        });
        Assert.AreEqual(4, corners.Count);
    }

    [Test]
    public void Dress_ADoorwaySet_IsBesideADoorway()
    {
        Arrange("One", Part(Spot.Doorway, 1, Set("Post", ("barricade", 0f, 0f))));
        LevelRoom room = Wrecked(0, 0, 40, 40);
        Door(true, 0, 16, 24);
        Door(false, 40, 16, 24);
        var beside = new HashSet<(bool, bool)>();
        ForEachSeed(room, (seed, made) =>
        {
            Vector2 at = made.Single().Position - At(0f, 0f);
            bool south = at.y < 1f;
            Assert.IsTrue(south || at.x > 9f, $"seed {seed}: at {at}");
            float off = Mathf.Abs((south ? at.x : at.y) - 5f);
            Assert.That(off, Is.InRange(2f, 2.8f), $"seed {seed}: 1 m of doorway, 1 m of barricade");
            beside.Add((south, (south ? at.x : at.y) > 5f));
        });
        Assert.AreEqual(4, beside.Count);
    }

    [Test]
    public void Dress_NeverCoversWhatIsPlacedByHand()
    {
        Arrange("One", Part(Spot.Wall, 3, Set("Slump", ("rubble_l", 0f, 1f))), Part(Spot.Middle, 4, Set("Bins", ("bin", 0f, 0f), ("rubble_s", 1.2f, 0f))));
        LevelRoom room = Wrecked(0, 0, 48, 40);
        LevelEdits.AddItem(Plan, "counter", At(3f, 2f), 0f);
        LevelEdits.AddItem(Plan, "worktable", At(9f, 3f), 30f);
        LevelEdits.AddItem(Plan, "worktable", At(6f, 6f), 90f);
        LevelEdits.AddItem(Plan, "bin", At(1f, 8f), 0f);
        int byHand = Plan.Items.Count, placed = 0;
        ForEachSeed(room, (seed, made) =>
        {
            Rebuild();
            Transform items = Root.transform.Find("Items");
            Physics.SyncTransforms();
            for (int i = 0; i < items.childCount; i++)
                for (int j = Mathf.Max(i + 1, byHand); j < items.childCount; j++)
                    foreach (Collider a in items.GetChild(i).GetComponentsInChildren<Collider>())
                        foreach (Collider b in items.GetChild(j).GetComponentsInChildren<Collider>())
                            if (Physics.ComputePenetration(a, a.transform.position, a.transform.rotation, b, b.transform.position, b.transform.rotation, out _, out float deep) && deep > 0.03f)
                                // What is in one set may touch: its maker put it so.
                                if (i < byHand || Mathf.Abs(i - j) > 1) Assert.Fail($"seed {seed}: {items.GetChild(j).name} is {deep:0.00} m inside {items.GetChild(i).name}");
            placed += made.Count;
        });
        Assert.That(placed, Is.GreaterThan(Seeds * 6), "most of it should find room");
    }

    [Test]
    public void Dress_KeepsEveryDoorwayClear()
    {
        Arrange("One", Part(Spot.Wall, 6, Set("Slump", ("rubble_s", 0f, 0f))), Part(Spot.Middle, 6, Set("Heap", ("rubble_s", 0f, 0f))));
        LevelRoom room = Wrecked(0, 0, 32, 32);
        Door(true, 0, 12, 20);
        Door(true, 32, 4, 10);
        Door(false, 0, 12, 18);
        Door(false, 32, 20, 28);
        ForEachSeed(room, (seed, made) =>
        {
            Assert.IsNotEmpty(made, $"seed {seed}");
            HasNone(Check(), "standing in it");
        });
    }

    [Test]
    public void Dress_KeepsClearOfPostsAndRoutes()
    {
        Arrange("One", Part(Spot.Wall, 6, Set("Slump", ("rubble_s", 0f, 0f))), Part(Spot.Middle, 8, Set("Heap", ("rubble_s", 0f, 0f))));
        LevelRoom room = Wrecked(0, 0, 32, 32);
        LevelEnemy enemy = LevelEdits.AddEnemy(Plan, EnemyKind.Officer, At(2f, 2f), 0f);
        LevelEdits.AddRoutePoint(Plan, enemy, At(6f, 5f));
        ForEachSeed(room, (seed, made) =>
        {
            Assert.IsNotEmpty(made, $"seed {seed}");
            foreach (LevelItem item in made)
                for (float along = 0f; along <= 1f; along += 0.02f)
                    Assert.IsFalse(LevelGeometry.Covers(item, Catalog, Vector2.Lerp(At(2f, 2f), At(6f, 5f), along)), $"seed {seed}");
        });
    }

    [Test]
    public void Dress_KeepsEveryWayJoined()
    {
        Arrange("One", Part(Spot.Wall, 6, Set("Slump", ("rubble_l", 0f, 0f))), Part(Spot.Middle, 6, Set("Heap", ("rubble_l", 0f, 0f)), Set("Low", ("rubble_s", 0f, 0f))));
        LevelRoom room = Wrecked(0, 0, 16, 56);
        Door(true, 0, 5, 11);
        Door(true, 56, 5, 11);
        Door(false, 0, 24, 32);
        LevelEdits.AddEnemy(Plan, EnemyKind.Officer, At(3f, 10f), 0f);
        Vector3[] ways = new[] { At(2f, 0.6f), At(2f, 13.4f), At(0.6f, 7f), At(3f, 10f) }.Select(at => new Vector3(at.x, 0f, at.y)).ToArray();
        ForEachSeed(room, (seed, made) =>
        {
            Assert.That(made.Count, Is.GreaterThan(1), $"seed {seed}");
            Rebuild();
            Grid.Bake();
            foreach (Vector3 from in ways)
                foreach (Vector3 to in ways)
                    Assert.IsTrue(Grid.Reaches(from, to, PropRule.Careful), $"seed {seed}: {from} to {to}");
        });
    }

    [Test]
    public void Dress_AWayThatIsShutAlready_ShutsNothingElse()
    {
        Arrange("One", Part(Spot.Wall, 6, Set("Slump", ("rubble_l", 0f, 0f))), Part(Spot.Middle, 6, Set("Heap", ("rubble_l", 0f, 0f))));
        LevelRoom room = Wrecked(0, 0, 16, 56);
        Door(true, 0, 5, 11);
        Door(true, 56, 5, 11);
        // Narrower than the metre the dresser keeps, and wide enough to walk through.
        LevelEdits.AddItem(Plan, "rubble_l", At(1.7f, 7f), 0f).Scale = new Vector3(0.95f, 1f, 1f);
        Rebuild();
        Grid.Bake();
        Vector3 south = new(FarM + 2f, 0f, FarM + 0.6f), north = new(FarM + 2f, 0f, FarM + 13.4f);
        Assert.IsTrue(Grid.Reaches(south, north, PropRule.Careful), "the room as it was");
        ForEachSeed(room, (seed, made) =>
        {
            Assert.IsNotEmpty(made, $"seed {seed}");
            Rebuild();
            Grid.Bake();
            Assert.IsTrue(Grid.Reaches(south, north, PropRule.Careful), $"seed {seed}");
        });
    }

    [Test]
    public void Dress_AFullRoom_CountsWhatItLeftOut()
    {
        Arrange("One", Part(Spot.Middle, 1, Set("Two heaps", ("rubble_l", 0f, 0f), ("rubble_l", 0f, 2.2f))));
        LevelRoom room = Wrecked(0, 0, 32, 32);
        for (int x = 1; x < 8; x += 2)
            for (int z = 1; z < 8; z += 2) LevelEdits.AddItem(Plan, "bin", At(x, z), 0f);
        Dressed dressed = Dress(room, 1);
        Assert.IsEmpty(dressed.Items);
        CollectionAssert.AreEqual(new[] { "2 items left out: there is no room for them" }, dressed.LeftOut);
    }

    [Test]
    public void Dress_ByTheEastDoorway_SaysSo()
    {
        Arrange("One", Part(Spot.Middle, 1, Set("Two across", ("barricade", 0f, 0f), ("barricade", 0f, 0.5f))));
        LevelRoom room = Wrecked(0, 0, 12, 8);
        Door(false, 12, 1, 7);
        Dressed dressed = Dress(room, 1);
        Assert.IsEmpty(dressed.Items);
        CollectionAssert.AreEqual(new[] { "2 items left out: they would block the east doorway" }, dressed.LeftOut);
    }

    [Test]
    public void Dress_WithNoDoorway_SaysSo()
    {
        Arrange("One", Part(Spot.Doorway, 1, Set("Post", ("bin", 0f, 0f))));
        CollectionAssert.AreEqual(new[] { "1 item left out: there is no doorway to put it by" }, Dress(Wrecked(0, 0, 32, 32), 1).LeftOut);
    }

    [Test]
    public void Dress_AMissingSet_IsAFault()
    {
        Arrange("Blown in", Part(Spot.Wall, 1, new LevelPiece[] { null }), Part(Spot.Middle, 1, Set("Bin", ("bin", 0f, 0f))));
        Dressed dressed = Dress(Wrecked(0, 0, 32, 32), 1);
        Assert.AreEqual(1, dressed.Items.Count);
        StringAssert.Contains("Blown in", dressed.Faults.Single());
        StringAssert.Contains("part 1", dressed.Faults.Single());
    }

    [Test]
    public void Dress_ASetOfSomethingElse_IsAFault()
    {
        LevelPiece enemy = Set("Ambush", ("bin", 0f, 0f));
        enemy.Content.Enemies.Add(new LevelEnemy());
        Arrange("One", Part(Spot.Middle, 1, enemy), Part(Spot.Middle, 1, Set("Old", ("gone", 0f, 0f))), Part(Spot.Middle, 1, Set("Bin", ("bin", 0f, 0f))));
        Dressed dressed = Dress(Wrecked(0, 0, 32, 32), 1);
        Assert.AreEqual(1, dressed.Items.Count);
        Assert.AreEqual(2, dressed.Faults.Count);
        StringAssert.Contains("Ambush", dressed.Faults[0]);
        StringAssert.Contains("\"gone\"", dressed.Faults[1]);
    }

    [Test]
    public void Dress_AnUnknownKind_IsAFault()
    {
        Arrange("One", new DressingPart { TheKindsOwn = true, Where = Spot.Middle, AtLeast = 1, AtMost = 1 }, Part(Spot.Middle, 1, Set("Debris", ("debris", 0f, 0f))));
        LevelRoom room = Wrecked(0, 0, 32, 32);
        Assert.AreEqual(2, Dress(room, 1).Items.Count, "a kind it knows");
        room.Kind = "cellar";
        Dressed dressed = Dress(room, 1);
        Assert.AreEqual("debris", dressed.Items.Single().CatalogId);
        StringAssert.Contains("\"cellar\"", dressed.Faults.Single());
    }

    [Test]
    public void Dress_WithNothingArranged_IsAFault()
    {
        Arrange("For lobbies", Part(Spot.Middle, 1, Set("Bin", ("bin", 0f, 0f)))).Kinds.Add("lobby");
        Dressed dressed = Dress(Wrecked(0, 0, 32, 32), 1);
        Assert.IsEmpty(dressed.Items);
        StringAssert.Contains("the state Wrecked", dressed.Faults.Single());
    }

    [Test]
    public void Dress_ScalesWithTheRoom()
    {
        DressingPart part = Part(Spot.Middle, 0, Set("Debris", ("debris", 0f, 0f)));
        (part.PerTenSquareMetres, part.AtLeast, part.AtMost) = (1f, 3, 12);
        Arrange("One", part);
        Assert.AreEqual(3, Dress(Wrecked(0, 0, 20, 16, "Small"), 1).Items.Count);
        Assert.AreEqual(10, Dress(Wrecked(100, 0, 40, 40, "Large"), 1).Items.Count);
        Assert.AreEqual(12, Dress(Wrecked(200, 0, 80, 40, "Huge"), 1).Items.Count);
    }

    // ---- Rooms full of rubble

    private LevelRoom Filled(int width, int depth, int bends = 1, float wayWidth = 1.5f)
    {
        Arrangement rubble = Arrange("Rubble");
        (rubble.State, rubble.Bends, rubble.WayWidth) = (RoomState.RubbleFilled, bends, wayWidth);
        LevelRoom room = Room(0, 0, width, depth, "Office");
        room.State = RoomState.RubbleFilled;
        return room;
    }

    private static bool IsHeap(LevelItem item) => item.CatalogId.StartsWith("rubble");

    [Test]
    public void Fill_LeavesAWayBetweenAllDoorways([Values(1, 2, 3, 4)] int doors, [Values] bool lShaped)
    {
        LevelRoom room = Filled(40, 40, 2);
        if (lShaped) Assert.IsTrue(LevelEdits.CutRect(Plan, room, new RectInt(Far + 20, Far + 20, 20, 20), out string why), why);
        var ways = new List<Vector2>();
        void Way(bool alongX, int at, int from, Vector2 inside)
        {
            if (ways.Count == doors) return;
            Door(alongX, at, from, from + 6);
            ways.Add(inside);
        }
        Way(true, 0, 28, At(7.75f, 0.6f));
        Way(true, 40, 6, At(2.25f, 9.4f));
        Way(false, 0, 10, At(0.6f, 3.25f));
        Way(false, 40, 8, At(9.4f, 2.75f));
        ForEachSeed(room, (seed, made) =>
        {
            Assert.That(made.Count(IsHeap), Is.GreaterThan(5), $"seed {seed}");
            HasNone(Check(), "standing in it");
            foreach (Vector2 to in ways)
                Assert.IsTrue(Grid.Reaches(new Vector3(ways[0].x, 0f, ways[0].y), new Vector3(to.x, 0f, to.y), PropRule.Careful), $"seed {seed}");
        });
    }

    [Test]
    public void Fill_TheWayBends([Values(1, 2)] int bends)
    {
        LevelRoom room = Filled(40, 40, bends);
        Door(true, 0, 17, 23);
        Door(true, 40, 17, 23);
        Vector3 south = new(FarM + 5f, 0f, FarM + 0.5f), north = new(FarM + 5f, 0f, FarM + 9.5f);
        ForEachSeed(room, (seed, made) =>
        {
            Rebuild();
            Grid.Bake();
            Assert.IsTrue(Grid.FloodFrom(south, 90f).TryGetDistance(north, out float metres), $"seed {seed}");
            Assert.That(metres, Is.GreaterThan(9f * 1.25f), $"seed {seed}");
        });
    }

    [Test]
    public void Fill_CoversMostOfTheRest()
    {
        LevelRoom room = Filled(40, 40);
        Door(true, 0, 17, 23);
        Door(true, 40, 17, 23);
        ForEachSeed(room, (seed, made) =>
        {
            List<LevelItem> heaps = made.FindAll(IsHeap);
            // Not the outermost ones, which are half under the walls.
            int open = 0;
            for (int x = 1; x < 39; x++)
                for (int z = 1; z < 39; z++)
                    if (!heaps.Exists(heap => LevelGeometry.Covers(heap, Catalog, At((x + 0.5f) * 0.25f, (z + 0.5f) * 0.25f)))) open++;
            Assert.That(open / (38f * 38f), Is.LessThan(0.45f), $"seed {seed}");
            Assert.That(heaps.Count, Is.LessThan(70), $"seed {seed}: heaps piled on heaps");
        });
    }

    [Test]
    public void Fill_GoesRoundWhatIsThere()
    {
        LevelRoom room = Filled(48, 40);
        Door(true, 0, 6, 12);
        LevelItem counter = LevelEdits.AddItem(Plan, "counter", At(8.5f, 7f), 90f);
        FloorBox box = FloorBox.Of(counter, Catalog);
        Vector3 door = new(FarM + 2.25f, 0f, FarM + 0.6f), at = new(counter.Position.x, 0f, counter.Position.y);
        ForEachSeed(room, (seed, made) =>
        {
            Assert.That(made.Count(IsHeap), Is.GreaterThan(10), $"seed {seed}");
            foreach (LevelItem heap in made.Where(IsHeap)) Assert.IsFalse(FloorBox.Of(heap, Catalog).Overlaps(box, 0.03f), $"seed {seed}");
            Rebuild();
            Grid.Bake();
            Assert.IsTrue(Grid.NearestReachable(door, at, Mathf.Min(box.Half.x, box.Half.y) + 0.75f, PropRule.Careful, out _), $"seed {seed}: nobody can get to it");
        });
    }

    [Test]
    public void Fill_ARoomTooSmall_SaysSo()
    {
        LevelRoom room = Filled(8, 8);
        Door(true, 0, 1, 7);
        Dressed dressed = Dress(room, 1);
        Assert.IsFalse(dressed.Items.Any(IsHeap));
        CollectionAssert.AreEqual(new[] { "The rubble is left out: there is no room for it beside the ways through." }, dressed.LeftOut);
    }

    [Test]
    public void Fill_WithoutTheHeaps_IsAFault()
    {
        LevelRoom room = Filled(40, 40);
        Catalog.Entries.RemoveAll(entry => entry.Id == "rubble_s");
        Dressed dressed = Dress(room, 1);
        Assert.IsEmpty(dressed.Items);
        StringAssert.Contains("\"rubble_s\"", dressed.Faults.Single());
    }

    [Test]
    public void Fill_GoesRoundTheRestOfTheArrangement()
    {
        LevelRoom room = Filled(48, 48);
        Door(true, 0, 6, 12);
        Vector2 half = LevelGeometry.HalfSize(new LevelItem { CatalogId = "counter" }, Catalog);
        Dressing.Arrangements[0].Parts.Add(Part(Spot.Middle, 2, Set("Counter", ("counter", 0f, 0f))));
        ForEachSeed(room, (seed, made) =>
        {
            List<LevelItem> counters = made.FindAll(item => item.CatalogId == "counter");
            Assert.AreEqual(2, counters.Count, $"seed {seed}");
            Assert.That(made.Count(IsHeap), Is.GreaterThan(12), $"seed {seed}");
            Assert.IsTrue(made.All(item => item.FromState && item.RoomId == room.Id));
            Assert.AreEqual(made.Count, made.Select(item => item.Id).Distinct().Count());
            Rebuild();
            Grid.Bake();
            foreach (LevelItem counter in counters)
                Assert.IsTrue(Grid.NearestReachable(new Vector3(FarM + 2.25f, 0f, FarM + 0.6f), new Vector3(counter.Position.x, 0f, counter.Position.y), Mathf.Min(half.x, half.y) + 0.75f, PropRule.Careful, out _), $"seed {seed}: nobody can get to a counter");
        });
    }

    [Test]
    public void Take_KeepsWhatTheProblemsListWouldCallADoorway()
    {
        LevelRoom room = Room(0, 0, 40, 40, "Office");
        Door(true, 0, 17, 23);
        float half = LevelGeometry.HalfSize(new LevelItem { CatalogId = "barricade" }, Catalog).x;
        bool Fits(float into) => new LevelRoomFloor(Plan, room, Catalog).Take(new[] { new LevelItem { CatalogId = "barricade", Position = At(5.75f + half - into, 0.7f) } }, out _);
        Assert.IsTrue(Fits(0.005f));
        Assert.IsFalse(Fits(0.018f));
    }

    private LevelItem Laid(string id, float x, float z, bool wolves = false) => new() { Id = Plan.NextId(), CatalogId = id, Position = At(x, z), ForWolves = wolves };

    [Test]
    public void Take_WhatTheWolvesBring_LiesClearOfWhatIsThere()
    {
        LevelRoom room = Room(0, 0, 32, 32, "Office");
        Plan.Items.Add(Laid("worktable", 2f, 2f));
        LevelItem fallen = Laid("debris", 6f, 6f);
        fallen.FromState = true;
        Plan.Items.Add(fallen);
        var floor = new LevelRoomFloor(Plan, room, Catalog);
        Assert.IsTrue(floor.Take(new[] { Laid("debris", 2f, 2f) }, out _), "what has fallen lies under a table");
        Assert.IsFalse(floor.Take(new[] { Laid("bedroll", 2f, 2f, wolves: true) }, out _), "under a table");
        Assert.IsTrue(floor.Take(new[] { Laid("cables", 2f, 2f, wolves: true) }, out _), "cables run under a table");
        Assert.IsTrue(floor.Take(new[] { Laid("ceilinglight", 2f, 2f, wolves: true) }, out _), "hanging over a table");
        Assert.IsTrue(floor.Take(new[] { Laid("bedroll", 6f, 6f, wolves: true) }, out _), "on top of what has fallen");
        Assert.IsFalse(floor.Take(new[] { Laid("bedroll", 6f, 6.4f, wolves: true) }, out _), "over another");
    }

    [Test]
    public void Take_WhatTheWolvesBrought_IsNotCovered([Values] bool inThePlan)
    {
        LevelRoom room = Room(0, 0, 32, 32, "Office");
        LevelItem bed = Laid("bedroll", 2f, 2f, wolves: true), light = Laid("ceilinglight", 6f, 6f, wolves: true);
        if (inThePlan) Plan.Items.AddRange(new[] { bed, light });
        var floor = new LevelRoomFloor(Plan, room, Catalog);
        if (!inThePlan) Assert.IsTrue(floor.Take(new[] { bed, light }, out _));
        foreach (string id in new[] { "debris", "bin", "rubble_s" })
        {
            Assert.IsFalse(floor.Take(new[] { Laid(id, 2f, 2f) }, out _, rubble: id == "rubble_s"), $"{id} on a bed");
            Assert.IsTrue(floor.Take(new[] { Laid(id, 6f, 6f) }, out _, rubble: id == "rubble_s"), $"{id} under a light");
            floor = new LevelRoomFloor(Plan, room, Catalog);
            if (!inThePlan) floor.Take(new[] { bed, light }, out _);
        }
    }

    // Dragging a bed the Wolves brought makes it the user's, and must not make it something to bury.
    [Test]
    public void Take_WhatIsYours_IsNotCovered([Values("bedroll", "debris")] string yours)
    {
        LevelRoom room = Room(0, 0, 32, 32, "Office");
        Plan.Items.AddRange(new[] { Laid(yours, 2f, 2f), Laid("cables", 6f, 6f) });
        foreach (string id in new[] { "debris", "bin", "rubble_s" })
        {
            Assert.IsFalse(new LevelRoomFloor(Plan, room, Catalog).Take(new[] { Laid(id, 2f, 2f) }, out _, rubble: id == "rubble_s"), $"{id} on your {yours}");
            Assert.IsTrue(new LevelRoomFloor(Plan, room, Catalog).Take(new[] { Laid(id, 6f, 6f) }, out _, rubble: id == "rubble_s"), $"{id} over a cable");
        }
    }

    [Test]
    public void Fill_ALargeRoom_IsQuick()
    {
        // The size of the largest rooms in Precinct Floor 1, over 850 m2, with as many ways in.
        LevelRoom room = Filled(144, 96, 2);
        foreach ((bool alongX, int at, int from) in new[] { (true, 0, 10), (true, 96, 60), (true, 96, 120), (false, 0, 10), (false, 0, 70), (false, 144, 40) }) Door(alongX, at, from, from + 8);
        for (int i = 0; i < 12; i++) LevelEdits.AddItem(Plan, "counter", At(4f + i % 6 * 5f, 6f + i / 6 * 10f), 0f);
        Assert.That(Dress(room, 0).Items.Count, Is.GreaterThan(100));
        var watch = Stopwatch.StartNew();
        for (int seed = 1; seed <= 3; seed++) Dress(room, seed);
        TestContext.WriteLine($"{watch.Elapsed.TotalMilliseconds / 3:0.0} ms a filled room of {room.Rects[0].width * room.Rects[0].height / 16} m2");
        Assert.That(watch.Elapsed.TotalMilliseconds / 3, Is.LessThan(500));
    }

    [Test]
    public void Fill_IsQuick()
    {
        LevelRoom room = Filled(96, 36, 2);
        Door(true, 0, 10, 18);
        Door(true, 36, 60, 68);
        Door(false, 0, 10, 18);
        Assert.That(Dress(room, 0).Items.Count, Is.GreaterThan(20));
        var watch = Stopwatch.StartNew();
        for (int seed = 1; seed <= 5; seed++) Dress(room, seed);
        TestContext.WriteLine($"{watch.Elapsed.TotalMilliseconds / 5:0.0} ms a filled room");
        Assert.That(watch.Elapsed.TotalMilliseconds / 5, Is.LessThan(100));
    }

    [Test]
    public void NextSeed_PicksAnArrangementNoOtherRoomHas()
    {
        foreach (string name in new[] { "One", "Two", "Three" }) Arrange(name);
        var picked = new HashSet<string>();
        for (int i = 0; i < 3; i++)
        {
            LevelRoom room = Wrecked(i * 40, 0, 32, 32, $"Office {i}");
            room.Damage.Seed = LevelDresser.NextSeed(Plan, room, Dressing, false);
            picked.Add(LevelDresser.ArrangementOf(room, Dressing, false).Name);
        }
        Assert.AreEqual(3, picked.Count);
    }

    [Test]
    public void NextSeed_OnAReroll_ChangesTheArrangement([Values] bool wolves)
    {
        foreach (string name in new[] { "One", "Two" }) Arrange(name).Wolves = wolves;
        LevelRoom room = Wrecked(0, 0, 32, 32), other = Wrecked(40, 0, 32, 32, "Lobby");
        room.Wolves = other.Wolves = wolves;
        foreach (LevelRoom each in new[] { other, room }) each.Half(wolves).Seed = LevelDresser.NextSeed(Plan, each, Dressing, wolves);
        for (int i = 0; i < 10; i++)
        {
            string before = LevelDresser.ArrangementOf(room, Dressing, wolves).Name;
            room.Half(wolves).Seed = LevelDresser.NextSeed(Plan, room, Dressing, wolves);
            Assert.AreNotEqual(before, LevelDresser.ArrangementOf(room, Dressing, wolves).Name);
        }
    }

    [Test]
    public void Dress_IsQuick()
    {
        Arrange("One", Part(Spot.Wall, 6, Set("Slump", ("rubble_l", 0f, 0f), ("rubble_s", 2f, 0f), ("debris", 1f, 1f))),
            Part(Spot.Middle, 6, Set("Collapse", ("rubble_l", 0f, 0f), ("rubble_s", 2f, 0f), ("rubble_s", -2f, 0f))), Part(Spot.Corner, 4, Set("Corner", ("rubble_l", 0f, 0f))));
        LevelRoom room = Wrecked(0, 0, 96, 36);
        Door(true, 0, 10, 18);
        Door(true, 36, 60, 68);
        Door(false, 0, 10, 18);
        for (int i = 0; i < 24; i++) LevelEdits.AddItem(Plan, "bin", At(1f + i % 12 * 2f, 4.2f + i / 12 * 0.6f), 0f);
        Assert.That(Dress(room, 0).Items.Count, Is.GreaterThan(10));
        var watch = Stopwatch.StartNew();
        for (int seed = 1; seed <= 10; seed++) Dress(room, seed);
        TestContext.WriteLine($"{watch.Elapsed.TotalMilliseconds / 10:0.0} ms a room");
        Assert.That(watch.Elapsed.TotalMilliseconds / 10, Is.LessThan(50));
    }
}
