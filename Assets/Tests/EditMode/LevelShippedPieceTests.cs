using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>The pieces that come with the editor, each stamped into a street and built as a level would be.</summary>
public class LevelShippedPieceTests
{
    internal static readonly string[] RoomNames =
    {
        "Armory", "Break room", "Corridor", "Evidence", "Holding cells", "Interrogation", "Lobby", "Lockers", "Muster", "Offices", "Restroom", "Stair core",
    };
    private static readonly string[] PatternNames = { "Blind corner", "Cover pocket", "Glass gallery", "Long hall", "Loop", "Lure corner" };
    private static readonly string[] DamageNames = { "Blast hole", "Caved-in stretch", "Rubble heap", "Wrecked wing" };

    /// <summary>A piece, or a few rooms, on its own with a street all round it, which Ruby starts and leaves by.</summary>
    internal sealed class Yard : IDisposable
    {
        private const int Far = 20000, StreetTicks = 16;

        private readonly AiFloor _ai = new(4f);
        private readonly GameObject _gridObject;
        private readonly LevelRoot _root;

        public readonly LevelPlan Plan;
        public List<LevelProblem> Problems { get; private set; }
        public readonly AiScene Scene;
        public PathGrid Grid => Scene.Grid;

        /// <summary>Quarter turns first, then the mirror.</summary>
        public Yard(LevelPiece piece, int turns = 0, bool mirror = false) : this(Shaped(piece.Content, turns, mirror), piece.name) { }

        private Yard(LevelClipboard clip, string name) : this(clip.Size, plan =>
        {
            LevelEdits.Paste(plan, clip, new Vector2Int(Far, Far), out string why);
            Assert.IsNull(why, $"{name} was refused");
        }) { }

        /// <summary>What lay puts in a plan with its low corner at At(0, 0). Size is in ticks.</summary>
        public Yard(Vector2Int size, Action<LevelPlan> lay)
        {
            Plan = ScriptableObject.CreateInstance<LevelPlan>();
            const int w = StreetTicks;
            Assert.IsTrue(LevelEdits.AddRoom(Plan, new RectInt(Far - w, Far - w, size.x + 2 * w, w), "Street", out LevelRoom street, out string why), why);
            foreach (RectInt side in new[] { new RectInt(Far - w, Far, w, size.y), new RectInt(Far + size.x, Far, w, size.y), new RectInt(Far - w, Far + size.y, size.x + 2 * w, w) })
                Join(street, side);
            street.Outside = true;
            lay(Plan);
            LevelEdits.SetMarker(Plan, MarkerKind.Start, At(-2f, -2f), 0f);
            LevelEdits.SetMarker(Plan, MarkerKind.Exit, At(LevelGeometry.ToMetres(size.x) + 2f, LevelGeometry.ToMetres(size.y) + 2f), 0f);

            _root = new GameObject("Yard").AddComponent<LevelRoot>();
            _gridObject = new GameObject("Yard Grid");
            PathGrid grid = _gridObject.AddComponent<PathGrid>();
            Rebuild(LevelGroups.All, grid);
            Scene = new AiScene
            {
                // With nobody to see her there is no view to ask about.
                Grid = grid, Ruby = Plan.Enemies.Count > 0 ? _ai.Ruby(0f, 0f) : null, Intel = _ai.Intel(9f),
                Enemies = _root.GetComponentsInChildren<EnemyController>().ToList(),
                Rooms = _root.GetComponentsInChildren<Room>().Where(room => room.GetComponentsInChildren<Room>(true).Length == 1).ToList(),
            };
        }

        /// <summary>After an edit to what stands in it.</summary>
        public void RebuildItems() => Rebuild(LevelGroups.Items, Grid);

        private void Rebuild(LevelGroups groups, PathGrid grid)
        {
            LevelRebuild.RebuildInto(Plan, Catalog(), _root, grid, groups);
            // A test scene has no player, which is none of the piece's doing. A note is about the game, not the level.
            Problems = LevelProblems.Check(Plan, _root.transform, grid).Where(p => p.Severity != Severity.Note && !p.Message.Contains("no Ruby")).ToList();
        }

        private static LevelClipboard Shaped(LevelClipboard clip, int turns, bool mirror)
        {
            for (int i = 0; i < turns; i++) clip = LevelEdits.Turned(clip);
            return mirror ? LevelEdits.Mirrored(clip) : clip;
        }

        /// <summary>A tick rect, from metres along the piece's own floor.</summary>
        public static RectInt Rect(int x, int z, int width, int depth) => new(Far + x * 4, Far + z * 4, width * 4, depth * 4);

        private void Join(LevelRoom room, RectInt side) => Assert.IsTrue(LevelEdits.AddRect(Plan, room, side, out string why), why);

        /// <summary>A plan position, from metres along the piece's own floor.</summary>
        public static Vector2 At(float x, float z) => new Vector2(Far, Far) * LevelPlan.Tick + new Vector2(x, z);
        public static Vector3 World(float x, float z) => new(At(x, z).x, 0f, At(x, z).y);

        public Room Room(string name) => Scene.Rooms.Single(room => room.name == name);
        public LevelRoomView View(string name) => LevelRoomView.Of(Room(name), Scene);
        public EnemyController Enemy => Scene.Enemies.Single();
        public Transform Group(string name) => _root.transform.Find(name);

        /// <summary>Whether they would notice Ruby standing there.</summary>
        public bool Notices(EnemyController enemy, float x, float z)
        {
            Vector3 at = World(x, z) + Vector3.up * Scene.Ruby.position.y;
            var vision = new EnemyVision(enemy);
            return vision.InView(at) && vision.HasClearSight(at, Scene.Ruby);
        }

        /// <summary>What the Sight and Hiding overlays would paint.</summary>
        public LevelSightMap Sight()
        {
            var map = new LevelSightMap(Grid, Scene.Enemies, Scene.Ruby, Scene.Intel.PocketReach);
            while (!map.Done) map.Step(1000d);
            return map;
        }

        /// <summary>How far it is on foot (m), along the flood the Sound overlay draws. Infinity when there is no way.</summary>
        public float Walk(Vector3 from, Vector3 to)
        {
            Earshot flood = LevelEars.Sound(Scene, from, 200f);
            Assert.AreEqual(FloorReach.Status.Reached, flood.Status, $"nobody can walk from {from - World(0f, 0f)}");
            int nearest = Enumerable.Range(0, flood.Ground.Count).OrderBy(i => VelocityUtil.FlatDistance(flood.Ground[i], to)).First();
            return VelocityUtil.FlatDistance(flood.Ground[nearest], to) <= Grid.CellSize ? flood.Metres[nearest] : float.PositiveInfinity;
        }

        /// <summary>Every cell that can be walked to from the start on a calm walk, with the furniture standing where it stands.</summary>
        public HashSet<Vector2Int> Reached(Vector3? from = null, Func<Vector3, bool> shut = null, PropRule rule = PropRule.Careful)
        {
            using var _ = new PlayGrid(Grid);
            Assert.IsTrue(Grid.WorldToCell(from ?? World(-2f, -2f), out Vector2Int start));
            var seen = new HashSet<Vector2Int> { start };
            var next = new Queue<Vector2Int>(seen);
            while (next.Count > 0)
            {
                Vector2Int cell = next.Dequeue();
                foreach (Vector2Int step in PathGrid.Steps)
                    if (!seen.Contains(cell + step) && Grid.CanStep(cell, step, rule)
                        && (shut == null || !shut(Grid.CellToWorld(cell + step) - World(0f, 0f))))
                    {
                        seen.Add(cell + step);
                        next.Enqueue(cell + step);
                    }
            }
            return seen;
        }

        /// <summary>The cells of a room anyone can stand on, with the furniture standing where it stands.</summary>
        public List<Vector2Int> Floor(Room room)
        {
            using var _ = new PlayGrid(Grid);
            return Enumerable.Range(0, Grid.CellCount).Select(Grid.CellOf)
                .Where(cell => Grid.IsWalkable(cell, PropRule.Careful) && room.Contains(Grid.CellToWorld(cell))).ToList();
        }

        public void Dispose()
        {
            Undo.ClearUndo(Plan);
            Object.DestroyImmediate(_root.gameObject);
            Object.DestroyImmediate(_gridObject);
            Object.DestroyImmediate(Plan);
            _ai.Dispose();
        }
    }

    private static LevelCatalog Catalog() => AssetDatabase.LoadAssetAtPath<LevelCatalog>("Assets/Prefabs/Level/LevelCatalog.asset");

    private static LevelPiece Piece(string name)
    {
        LevelPiece piece = LevelPieces.Find(name);
        Assert.IsNotNull(piece, $"there is no piece called {name}");
        return piece;
    }

    private static string[] Under(string heading) => LevelPieces.All().Where(piece => piece.Category == heading).Select(piece => piece.name).ToArray();

    private static readonly string[] Standing = RoomNames.Concat(PatternNames).Append("Wrecked wing").ToArray();
    private static readonly string[] Shipped = RoomNames.Concat(PatternNames).Concat(DamageNames).ToArray();

    [Test]
    public void ShippedRooms_AreAllHere() => CollectionAssert.IsSubsetOf(RoomNames, Under(LevelPieces.Rooms));

    [Test]
    public void Piece_StampsWithNoProblems([ValueSource(nameof(Standing))] string name, [Values(false, true)] bool turned)
    {
        using var yard = new Yard(Piece(name), turned ? 1 : 0, turned);
        Assert.IsEmpty(yard.Problems, string.Join("\n", yard.Problems));
    }

    [Test]
    public void Piece_EveryRoomCanBeReached([ValueSource(nameof(Standing))] string name)
    {
        using var yard = new Yard(Piece(name));
        HashSet<Vector2Int> reached = yard.Reached();
        foreach (Room room in yard.Scene.Rooms)
        {
            List<Vector2Int> floor = yard.Floor(room);
            Assert.IsNotEmpty(floor, $"{room.name} has no floor to stand on");
            // A few cells behind a crate are nobody's loss. A cell or a cage nobody can walk into is.
            Assert.Greater(floor.Count(reached.Contains) / (float)floor.Count, 0.95f, $"part of {room.name} can't be walked to: {Missed(yard, floor, reached)}");
        }
    }

    [Test]
    public void Kind_IsOnEveryRoomPiece([ValueSource(nameof(RoomNames))] string name)
    {
        LevelDressing dressing = LevelRebuild.Dressing(out string why);
        Assert.IsNotNull(dressing, why);
        List<LevelRoom> rooms = Piece(name).Content.Rooms;
        Assert.AreEqual(name.ToLowerInvariant(), rooms[0].Kind);
        foreach (LevelRoom room in rooms)
        {
            Assert.AreNotEqual("plain", room.Kind, room.Name);
            Assert.IsTrue(dressing.Kinds.Exists(kind => kind.Name == room.Kind), $"{room.Name} is a \"{room.Kind}\", which the dressing doesn't know");
        }
    }

    private static string Missed(Yard yard, List<Vector2Int> floor, HashSet<Vector2Int> reached) => string.Join(" ", floor.Where(cell => !reached.Contains(cell))
        .Select(cell => yard.Grid.CellToWorld(cell) - Yard.World(0f, 0f)).GroupBy(at => (Mathf.FloorToInt(at.x), Mathf.FloorToInt(at.z))).Select(g => $"{g.Key}×{g.Count()}"));

    [Test]
    public void Piece_NamesOnlyCatalogEntries([ValueSource(nameof(Shipped))] string name)
    {
        LevelCatalog catalog = Catalog();
        CollectionAssert.IsEmpty(Piece(name).Content.Items.Select(item => item.CatalogId).Where(id => catalog.Find(id) == null));
    }

    [Test]
    public void Piece_NothingStandsInAWall([ValueSource(nameof(Standing))] string name)
    {
        using var yard = new Yard(Piece(name));
        const float touch = 0.02f;
        Collider[] shell = yard.Group("Items").parent.GetComponentsInChildren<Collider>()
            .Where(c => !c.isTrigger && !c.transform.IsChildOf(yard.Group("Items")) && c.bounds.max.y > 0.5f && c.GetComponentInParent<EnemyController>() == null).ToArray();
        foreach (Transform item in yard.Group("Items"))
            foreach (Collider mine in item.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger))
                foreach (Collider wall in shell)
                    if (Physics.ComputePenetration(mine, mine.transform.position, mine.transform.rotation, wall, wall.transform.position, wall.transform.rotation, out _, out float depth))
                        Assert.Less(depth, touch, $"{item.name} at {item.position - Yard.World(0f, 0f)} is in {wall.name}");
    }

    [TestCase("Lobby", "Lobby", 3)]
    [TestCase("Evidence", "Evidence", 1)]
    [TestCase("Lockers", "Lockers", 2)]
    [TestCase("Holding cells", "Holding cells", 2)]
    [TestCase("Armory", "Armory", 1)]
    [TestCase("Break room", "Break room", 2)]
    [TestCase("Restroom", "Restroom", 1)]
    [TestCase("Stair core", "Stair core", 1)]
    [TestCase("Offices", "Offices", 3)]
    [TestCase("Muster", "Muster", 2)]
    [TestCase("Interrogation", "Observation", 1)]
    [TestCase("Corridor", "Corridor", 5)]
    public void Piece_HasTheWaysOutItSays(string name, string room, int ways)
    {
        using var yard = new Yard(Piece(name));
        Assert.AreEqual(ways, yard.View(room).WaysOut.Count);
    }

    [Test]
    public void ShippedRooms_HoldNoEnemies([ValueSource(nameof(RoomNames))] string name) =>
        Assert.IsEmpty(Piece(name).Content.Enemies, "who stands where is the level's to say");

    [Test]
    public void ShippedPatterns_AreAllHere() => CollectionAssert.IsSubsetOf(PatternNames, Under(LevelPieces.Patterns));

    [Test]
    public void Loop_EitherDoorLetsHerOut()
    {
        using var yard = new Yard(Piece("Loop"));
        List<Vector3> ways = yard.View("Store").WaysOut.Select(way => way - Yard.World(0f, 0f)).OrderBy(way => way.x).ToList();
        Assert.AreEqual(2, ways.Count);
        Assert.AreEqual(5f, ways[1].x - ways[0].x, 0.3f);
        foreach (Vector3 door in ways)
        {
            Assert.IsTrue(yard.Room("Corridor").Contains(Yard.World(door.x, door.z - 1f)), "a way out that isn't onto the corridor");
            HashSet<Vector2Int> reached = yard.Reached(null, at => Mathf.Abs(at.x - door.x) < 1.2f && Mathf.Abs(at.z - door.z) < 0.4f);
            Assert.Greater(yard.Floor(yard.Room("Store")).Count(reached.Contains), 0, $"shutting the door at {door} shuts the room");
        }
    }

    [Test]
    public void Loop_IsWalkedPast()
    {
        using var yard = new Yard(Piece("Loop"));
        Assert.GreaterOrEqual(yard.Enemy.SafeRoute.Count, 2);
        Assert.IsTrue(yard.Room("Corridor").Contains(yard.Enemy.transform.position));
    }

    [Test]
    public void BlindCorner_ShowsHerOnlyOnceSheIsIn()
    {
        using var yard = new Yard(Piece("Blind corner"));
        Vector3 door = yard.View("Side room").WaysOut.Single() - Yard.World(0f, 0f);
        Assert.IsFalse(yard.Notices(yard.Enemy, door.x + 1f, door.z), "they see her before she is through the door");
        Assert.IsTrue(yard.Notices(yard.Enemy, door.x - 1.5f, door.z), "she is past them and they never saw her");
    }

    [Test]
    public void LongHall_IsSeenAllTheWayButForItsAlcoves()
    {
        using var yard = new Yard(Piece("Long hall"));
        Assert.Greater(yard.View("Long hall").LongView?.Metres ?? 0f, yard.Enemy.ViewRange);
        foreach (Vector2 alcove in new[] { new Vector2(8.75f, 5.75f), new Vector2(15.25f, 0.75f) })
        {
            Assert.IsFalse(yard.Notices(yard.Enemy, alcove.x, alcove.y), $"the alcove at {alcove} hides nobody");
            // In the open beside it, on the enemy's side of their range.
            if (alcove.x > 9f) Assert.IsTrue(yard.Notices(yard.Enemy, alcove.x, 3.25f), "nobody watches the hall");
        }
    }

    [Test]
    public void CoverPocket_HidesHerNearTheMiddle()
    {
        using var yard = new Yard(Piece("Cover pocket"));
        LevelSightMap map = yard.Sight();
        List<Vector3> pocket = Enumerable.Range(0, yard.Grid.CellCount).Where(cell => map[cell] == Cover.Pocket)
            .Select(cell => yard.Grid.CellToWorld(yard.Grid.CellOf(cell)) - Yard.World(0f, 0f)).Where(at => Vector3.Distance(at, new Vector3(6f, at.y, 4.5f)) < 3f).ToList();
        Assert.Greater(pocket.Count * yard.Grid.CellSize * yard.Grid.CellSize, 1f, "no room to stand hidden");
        Assert.IsTrue(pocket.All(at => VelocityUtil.FlatDistance(at + Yard.World(0f, 0f), yard.Enemy.transform.position) < yard.Enemy.ViewRange));
    }

    [Test]
    public void LureCorner_IsHeardAndNotSeen()
    {
        using var yard = new Yard(Piece("Lure corner"));
        StimulusRules rules = yard.Scene.Intel.Rules;
        Earshot thud = LevelEars.Sound(yard.Scene, Yard.World(9.25f, 0.75f), rules.ImpactLoudness(rules.NoticeSpeed));
        Assert.AreEqual(FloorReach.Status.Reached, thud.Status);
        Assert.That(thud.Hearers.Count, Is.InRange(1, 2));
        foreach (EnemyController enemy in yard.Scene.Enemies)
        {
            Assert.IsFalse(yard.Notices(enemy, 9.25f, 0.75f), $"{enemy.name} sees what made the noise");
            Assert.IsFalse(yard.Notices(enemy, 2f, 0.75f), $"{enemy.name} sees her come in to throw");
        }
    }

    [Test]
    public void GlassGallery_IsSeenIntoLongBeforeItIsReached()
    {
        using var yard = new Yard(Piece("Glass gallery"));
        Vector3 ruby = new(2.5f, 0f, 1.5f), enemy = yard.Enemy.transform.position;
        Assert.IsTrue(yard.Notices(yard.Enemy, ruby.x, ruby.z), "nobody sees her through the glass");
        float straight = VelocityUtil.FlatDistance(enemy, Yard.World(ruby.x, ruby.z)), walk = yard.Walk(enemy, Yard.World(ruby.x, ruby.z));
        Assert.Less(walk, float.PositiveInfinity, "there is no way to her at all");
        Assert.GreaterOrEqual(walk, 3f * straight);
    }

    [Test]
    public void ShippedDamage_IsAllHere() => CollectionAssert.IsSubsetOf(DamageNames, Under(LevelPieces.Damage));

    // Two rooms with a wall of one kind between them, and a door to the street in the west one only.
    private static readonly Vector2Int TwoRoomSize = Yard.Rect(0, 0, 16, 12).size;

    private static void TwoRooms(LevelPlan plan, WallKind between)
    {
        Assert.IsTrue(LevelEdits.AddRoom(plan, Yard.Rect(0, 0, 8, 12), "West", out _, out string why), why);
        Assert.IsTrue(LevelEdits.AddRoom(plan, Yard.Rect(8, 0, 8, 12), "East", out _, out why), why);
        RectInt west = Yard.Rect(0, 0, 8, 12);
        LevelEdits.PaintWall(plan, false, west.xMax, west.yMin, west.yMax, between);
        Assert.IsTrue(LevelEdits.AddOpening(plan, false, west.xMin, west.yMin + 16, west.yMin + 24, OpeningKind.Doorway, out _, out why), why);
    }

    // As a click with it there does, on whatever wall is under the cursor.
    private static void Click(LevelPlan plan, string piece, float x, float z)
    {
        LevelStamping.Piece = Piece(piece);
        try
        {
            LevelStamping.Stamp(plan, Yard.At(x, z), out string why);
            Assert.IsNull(why);
        }
        finally { LevelStamping.Piece = null; }
    }

    [Test]
    public void BlastHole_JoinsTheRoomsAndLeavesTheRestOfTheWall([Values(WallKind.Solid, WallKind.Glass, WallKind.Bars)] WallKind kind)
    {
        List<WallRun> before = null, after = null;
        using var yard = new Yard(TwoRoomSize, plan =>
        {
            TwoRooms(plan, kind);
            before = Between(plan);
            Click(plan, "Blast hole", 8f, 6f);
            after = Between(plan);
        });
        Assert.IsEmpty(yard.Problems, string.Join("\n", yard.Problems));
        HashSet<Vector2Int> reached = yard.Reached();
        Assert.IsTrue(yard.Floor(yard.Room("East")).All(reached.Contains), "the far room is still shut");
        CollectionAssert.AreEqual(before.Select(run => (run.From, run.To, run.Kind)), after.Select(run => (run.From, run.To, run.Kind)));
        Assert.IsTrue(after.All(run => run.Kind == kind));
        float wall = Yard.At(8f, 0f).x;
        Assert.IsTrue(yard.Plan.Items.Any(item => item.Position.x < wall) && yard.Plan.Items.Any(item => item.Position.x > wall), "it fell to one side only");
    }

    private static List<WallRun> Between(LevelPlan plan) => LevelGeometry.Runs(plan).Where(run => !run.AlongX && run.At == Yard.Rect(8, 0, 1, 1).xMin && run.Kind != WallKind.Open)
        .Where(run => run.From >= Yard.Rect(0, 0, 1, 1).yMin && run.To <= Yard.Rect(0, 12, 1, 1).yMin).OrderBy(run => run.From).ToList();

    [Test]
    public void CavedInStretch_ShutsOffTheViewOnlyWhereItLies()
    {
        using var yard = new Yard(TwoRoomSize, plan =>
        {
            TwoRooms(plan, WallKind.Glass);
            LevelEdits.AddEnemy(plan, EnemyKind.Officer, Yard.At(5.5f, 6.5f), 90f);
            Click(plan, "Caved-in stretch", 8f, 3f);
        });
        Assert.IsFalse(yard.Notices(yard.Enemy, 10.5f, 1f), "they see through what fell");
        Assert.IsTrue(yard.Notices(yard.Enemy, 10.5f, 8f), "the glass beside it is gone too");
    }

    [Test]
    public void RubbleHeap_ShutsAFourMetreCorridor([Values(PropRule.Careful, PropRule.Forceful)] PropRule rule)
    {
        using var yard = new Yard(Yard.Rect(0, 0, 4, 16).size, plan =>
        {
            Assert.IsTrue(LevelEdits.AddRoom(plan, Yard.Rect(0, 0, 4, 16), "Corridor", out _, out string why), why);
            RectInt corridor = Yard.Rect(0, 0, 4, 16);
            Assert.IsTrue(LevelEdits.AddOpening(plan, true, corridor.yMin, corridor.xMin + 4, corridor.xMin + 12, OpeningKind.Doorway, out _, out why), why);
            Click(plan, "Rubble heap", 2f, 8f);
        });
        // Its own middle under the cursor, or it lies in one wall and leaves a gap at the other.
        Assert.IsTrue(yard.Plan.Items.Single(item => item.CatalogId == "rubble_l").Position.x == Yard.At(2f, 0f).x, "it isn't stamped in the middle");
        HashSet<Vector2Int> reached = yard.Reached(null, null, rule);
        Assert.IsTrue(yard.Grid.WorldToCell(Yard.World(2f, 3f), out Vector2Int near) && yard.Grid.WorldToCell(Yard.World(2f, 13f), out Vector2Int far) && reached.Contains(near) && !reached.Contains(far));
    }

    [Test]
    public void WreckedWing_TurnsTheStraightWayIntoABend()
    {
        using var yard = new Yard(Piece("Wrecked wing"));
        Vector3 door = Yard.World(1f, 3.5f), far = Yard.World(14f, 3.5f);
        Assert.IsTrue(yard.Room("Ruined office").Contains(door) && yard.Room("Ruined store").Contains(far));
        float walk = yard.Walk(door, far);
        Assert.Less(walk, float.PositiveInfinity, "there is no way through");
        Assert.GreaterOrEqual(walk, 1.5f * VelocityUtil.FlatDistance(door, far));
    }
}
