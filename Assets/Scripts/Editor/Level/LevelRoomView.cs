using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>How a room opens to the rooms round it, and the longest line anyone can be seen along in it.</summary>
internal sealed class LevelRoomView
{
    // How far apart the points a view is tried between are (m).
    private const float PointGap = 1f;

    public Room Room;
    /// <summary>The middle of each.</summary>
    public List<Vector3> WaysOut = new();
    /// <summary>From an enemy's eyes to Ruby. Null when no line is longer than View Range, or there is no Ruby to see.</summary>
    public (Vector3 From, Vector3 To, float Metres)? LongView;

    /// <summary>Whether going in leaves no other way out.</summary>
    public bool IsDeadEnd => WaysOut.Count < 2;

    /// <summary>
    /// Asks the bare bake, so not inside a PlayGrid: a crate in a doorway is for the problems list to report, and the doorway
    /// is still there once it's moved.
    /// </summary>
    public static LevelRoomView Of(Room room, AiScene scene)
    {
        var view = new LevelRoomView { Room = room };
        HashSet<Vector2Int> floor = FloorOf(room, scene.Grid);
        view.WaysOut = FindWaysOut(room, scene, floor);
        if (scene.Ruby != null) view.LongView = FindLongView(scene, floor);
        return view;
    }

    private static HashSet<Vector2Int> FloorOf(Room room, PathGrid grid)
    {
        var floor = new HashSet<Vector2Int>();
        Vector3 first = grid.CellToWorld(Vector2Int.zero);
        Vector2Int last = grid.CellOf(grid.CellCount - 1);
        for (int i = 0; i < room.RectCount; i++)
        {
            GridArea area = room.AreaOf(i);
            Vector2 low = (new Vector2(area.Centre.x - first.x, area.Centre.z - first.z) - area.HalfSize) / grid.CellSize;
            Vector2 high = low + area.HalfSize * 2f / grid.CellSize;
            for (int y = Mathf.Max(0, Mathf.CeilToInt(low.y)); y <= Mathf.Min(last.y, Mathf.FloorToInt(high.y)); y++)
                for (int x = Mathf.Max(0, Mathf.CeilToInt(low.x)); x <= Mathf.Min(last.x, Mathf.FloorToInt(high.x)); x++)
                    if (grid.IsWalkable(new Vector2Int(x, y), PropRule.Careful)) floor.Add(new Vector2Int(x, y));
        }
        return floor;
    }

    private static List<Vector3> FindWaysOut(Room room, AiScene scene, HashSet<Vector2Int> floor)
    {
        // Floor in no room, sorted by whether another room can be walked to over it.
        HashSet<Vector2Int> onward = new(), closed = new();
        var leaving = new HashSet<Vector2Int>(floor.Where(cell => PathGrid.Steps.Any(step => LeadsOut(cell, step))));
        var middles = new List<Vector3>();
        var run = new List<Vector2Int>();
        while (leaving.Count > 0)
        {
            run.Clear();
            Take(leaving.First());
            for (int i = 0; i < run.Count; i++)
                foreach (Vector2Int step in PathGrid.Steps)
                    if (leaving.Contains(run[i] + step)) Take(run[i] + step);

            // Round a corner the average is in the wall, so it is the cell nearest it.
            var average = new Vector2((float)run.Average(cell => cell.x), (float)run.Average(cell => cell.y));
            middles.Add(scene.Grid.CellToWorld(run.OrderBy(cell => (cell - average).sqrMagnitude).First()));
        }
        return middles;

        void Take(Vector2Int cell)
        {
            leaving.Remove(cell);
            run.Add(cell);
        }

        bool LeadsOut(Vector2Int cell, Vector2Int step)
        {
            if (floor.Contains(cell + step) || !scene.Grid.CanStep(cell, step, PropRule.Careful)) return false;
            return InAnother(cell + step) || GoesOn(cell + step);
        }

        bool InAnother(Vector2Int cell)
        {
            Vector3 at = scene.Grid.CellToWorld(cell);
            return scene.Rooms.Any(other => other != room && other.Contains(at));
        }

        // A corridor nobody drew a room over still leads somewhere; a walled-off pocket doesn't.
        bool GoesOn(Vector2Int start)
        {
            if (onward.Contains(start)) return true;
            if (closed.Contains(start)) return false;
            var seen = new HashSet<Vector2Int> { start };
            var next = new Queue<Vector2Int>(seen);
            while (next.Count > 0)
            {
                Vector2Int cell = next.Dequeue();
                foreach (Vector2Int step in PathGrid.Steps)
                {
                    if (floor.Contains(cell + step) || seen.Contains(cell + step) || !scene.Grid.CanStep(cell, step, PropRule.Careful)) continue;
                    if (InAnother(cell + step))
                    {
                        onward.UnionWith(seen);
                        return true;
                    }
                    seen.Add(cell + step);
                    next.Enqueue(cell + step);
                }
            }
            closed.UnionWith(seen);
            return false;
        }
    }

    private static (Vector3, Vector3, float)? FindLongView(AiScene scene, HashSet<Vector2Int> floor)
    {
        // Longer than View Range means longer than any of them sees.
        EnemyController enemy = scene.Enemies.OrderByDescending(who => who.ViewRange).First();
        var vision = new EnemyVision(enemy);
        float eye = enemy.EyePosition.y, body = scene.Ruby.position.y;

        List<Vector3> points = PointsAlongTheEdge(scene.Grid, floor);
        var lines = new List<(Vector3 From, Vector3 To, float Metres)>();
        for (int i = 0; i < points.Count; i++)
            for (int j = i + 1; j < points.Count; j++)
            {
                float metres = VelocityUtil.FlatDistance(points[i], points[j]);
                if (metres > enemy.ViewRange) lines.Add((points[i], points[j], metres));
            }
        lines.Sort((a, b) => b.Metres.CompareTo(a.Metres));
        foreach ((Vector3 from, Vector3 to, float metres) in lines)
        {
            // Low cover hides whoever is close behind it, and only from the far side.
            if (Sees(from, to)) return (from, to, metres);
            if (Sees(to, from)) return (to, from, metres);
        }
        return null;

        bool Sees(Vector3 from, Vector3 to) => vision.HasClearSightFrom(new Vector3(from.x, eye, from.z), new Vector3(to.x, body, to.z), scene.Ruby);
    }

    // One for each square metre the room's edge runs through: the one furthest from the middle, so its corners are kept.
    private static List<Vector3> PointsAlongTheEdge(PathGrid grid, HashSet<Vector2Int> floor)
    {
        if (floor.Count == 0) return new List<Vector3>();
        Vector3 middle = floor.Aggregate(Vector3.zero, (sum, cell) => sum + grid.CellToWorld(cell)) / floor.Count;
        var furthest = new Dictionary<Vector2Int, (Vector3 Point, float Metres)>();
        foreach (Vector2Int cell in floor)
        {
            if (floor.Contains(cell + Vector2Int.up) && floor.Contains(cell + Vector2Int.down) && floor.Contains(cell + Vector2Int.left) && floor.Contains(cell + Vector2Int.right)) continue;
            Vector3 point = grid.CellToWorld(cell);
            Vector2Int square = Vector2Int.FloorToInt(new Vector2(point.x, point.z) / PointGap);
            float metres = VelocityUtil.FlatDistance(point, middle);
            if (!furthest.TryGetValue(square, out var best) || metres > best.Metres) furthest[square] = (point, metres);
        }
        return furthest.Values.Select(edge => edge.Point).ToList();
    }
}
