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
    private static readonly string[] RoomNames =
    {
        "Armory", "Break room", "Corridor", "Evidence", "Holding cells", "Interrogation", "Lobby", "Lockers", "Muster", "Offices", "Restroom", "Stair core",
    };

    /// <summary>A piece on its own with a street all round it, which Ruby starts and leaves by.</summary>
    internal sealed class Yard : IDisposable
    {
        private const int Far = 20000, StreetTicks = 16;

        private readonly AiFloor _ai = new(4f);
        private readonly GameObject _gridObject;
        private readonly LevelRoot _root;

        public readonly LevelPlan Plan;
        public readonly List<LevelProblem> Problems;
        public readonly AiScene Scene;
        public PathGrid Grid => Scene.Grid;

        /// <summary>Quarter turns first, then the mirror.</summary>
        public Yard(LevelPiece piece, int turns = 0, bool mirror = false)
        {
            LevelClipboard clip = piece.Content;
            for (int i = 0; i < turns; i++) clip = LevelEdits.Turned(clip);
            if (mirror) clip = LevelEdits.Mirrored(clip);

            Plan = ScriptableObject.CreateInstance<LevelPlan>();
            Vector2Int size = clip.Size;
            const int w = StreetTicks;
            Assert.IsTrue(LevelEdits.AddRoom(Plan, new RectInt(Far - w, Far - w, size.x + 2 * w, w), "Street", out LevelRoom street, out string why), why);
            foreach (RectInt side in new[] { new RectInt(Far - w, Far, w, size.y), new RectInt(Far + size.x, Far, w, size.y), new RectInt(Far - w, Far + size.y, size.x + 2 * w, w) })
                Join(street, side);
            street.Outside = true;
            LevelEdits.Paste(Plan, clip, new Vector2Int(Far, Far), out why);
            Assert.IsNull(why, $"{piece.name} was refused");
            LevelEdits.SetMarker(Plan, MarkerKind.Start, At(-2f, -2f), 0f);
            LevelEdits.SetMarker(Plan, MarkerKind.Exit, At(LevelGeometry.ToMetres(size.x) + 2f, LevelGeometry.ToMetres(size.y) + 2f), 0f);

            _root = new GameObject("Yard").AddComponent<LevelRoot>();
            _gridObject = new GameObject("Yard Grid");
            PathGrid grid = _gridObject.AddComponent<PathGrid>();
            LevelRebuild.RebuildInto(Plan, Catalog(), _root, grid, LevelGroups.All);
            // A test scene has no player, which is none of the piece's doing. A note is about the game, not the level.
            Problems = LevelProblems.Check(Plan, _root.transform, grid).Where(p => p.Severity != Severity.Note && !p.Message.Contains("no Ruby")).ToList();
            Scene = new AiScene
            {
                // With nobody to see her there is no view to ask about.
                Grid = grid, Ruby = piece.Content.Enemies.Count > 0 ? _ai.Ruby(0f, 0f) : null, Intel = _ai.Intel(9f),
                Enemies = _root.GetComponentsInChildren<EnemyController>().ToList(),
                Rooms = _root.GetComponentsInChildren<Room>().Where(room => room.GetComponentsInChildren<Room>(true).Length == 1).ToList(),
            };
        }

        private void Join(LevelRoom room, RectInt side) => Assert.IsTrue(LevelEdits.AddRect(Plan, room, side, out string why), why);

        /// <summary>A plan position, from metres along the piece's own floor.</summary>
        public static Vector2 At(float x, float z) => new Vector2(Far, Far) * LevelPlan.Tick + new Vector2(x, z);
        public static Vector3 World(float x, float z) => new(At(x, z).x, 0f, At(x, z).y);

        public Room Room(string name) => Scene.Rooms.Single(room => room.name == name);
        public LevelRoomView View(string name) => LevelRoomView.Of(Room(name), Scene);
        public Transform Group(string name) => _root.transform.Find(name);

        /// <summary>Every cell that can be walked to from the start on a calm walk, with the furniture standing where it stands.</summary>
        public HashSet<Vector2Int> Reached(Vector3? from = null)
        {
            using var _ = new PlayGrid(Grid);
            Assert.IsTrue(Grid.WorldToCell(from ?? World(-2f, -2f), out Vector2Int start));
            var seen = new HashSet<Vector2Int> { start };
            var next = new Queue<Vector2Int>(seen);
            while (next.Count > 0)
            {
                Vector2Int cell = next.Dequeue();
                foreach (Vector2Int step in PathGrid.Steps)
                    if (!seen.Contains(cell + step) && Grid.CanStep(cell, step, PropRule.Careful))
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

    private static readonly string[] Standing = RoomNames;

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

    private static string Missed(Yard yard, List<Vector2Int> floor, HashSet<Vector2Int> reached) => string.Join(" ", floor.Where(cell => !reached.Contains(cell))
        .Select(cell => yard.Grid.CellToWorld(cell) - Yard.World(0f, 0f)).GroupBy(at => (Mathf.FloorToInt(at.x), Mathf.FloorToInt(at.z))).Select(g => $"{g.Key}×{g.Count()}"));

    [Test]
    public void Piece_NamesOnlyCatalogEntries([ValueSource(nameof(Standing))] string name)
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
}
