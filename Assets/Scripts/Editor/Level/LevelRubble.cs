using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Fills a room with rubble and leaves winding ways through it: from every way in to one shared place, and to everything
/// that was there already. Heaps may lie into each other, as rubble does.
/// </summary>
internal static class LevelRubble
{
    private const string Large = "rubble_l", Low = "rubble_s", Debris = "debris";
    // How much of a heap must lie where there is none yet, or they pile up in one spot.
    private const float FreshLarge = 0.55f, FreshLow = 0.2f;
    // The most of the room that winding ways may take. Past that the next one goes the shortest way to the others.
    private const float MostForWays = 0.4f;
    // The furthest a bend is from the straight line (m). Past that a long way is all detour.
    private const float FurthestBend = 5f;
    private const float DebrisEvery = 2.2f;

    /// <summary>The first catalog entry it needs that isn't there, or null.</summary>
    public static string Missing(LevelCatalog catalog) =>
        new[] { Large, Low, Debris }.FirstOrDefault(id => catalog.Find(id)?.Prefab == null);

    public static bool IsHeap(LevelItem item) => item.CatalogId is Large or Low;

    /// <summary>What fills the room, already taken on its floor. Without ids, which are the caller's to give.</summary>
    public static List<LevelItem> Fill(LevelRoomFloor floor, Arrangement how, System.Random dice, LevelCatalog catalog)
    {
        List<(Vector2 from, Vector2 to)> legs = LayWays(floor, how, dice);
        FloorBox[] clear = legs.Select(leg => FloorBox.Along(leg.from, leg.to, how.WayWidth * 0.5f)).ToArray();
        var made = new List<LevelItem>();
        var covered = new HashSet<int>();

        // From the walls inward, not quite in order, so the heaps don't stand in rows.
        List<Vector2> inward = floor.Cells.Select(floor.MiddleOf).Select(at => (at, off: floor.ToWall(at) + (float)dice.NextDouble() * 0.75f))
            .OrderBy(spot => spot.off).Select(spot => spot.at).ToList();
        Pile(Large, FreshLarge);
        Line();
        Pile(Low, FreshLow);

        bool right = false;
        foreach ((Vector2 from, Vector2 to) in legs)
            for (float along = DebrisEvery * 0.5f; along < Vector2.Distance(from, to); along += DebrisEvery, right = !right)
            {
                Vector2 ahead = (to - from).normalized, side = new Vector2(ahead.y, -ahead.x) * (right ? 1f : -1f);
                var debris = new LevelItem { CatalogId = Debris, Position = from + ahead * along + side * (how.WayWidth * 0.5f), Yaw = dice.Next(360) };
                if (floor.Take(new[] { debris }, out _)) made.Add(debris);
            }
        return made;

        void Pile(string id, float fresh)
        {
            Vector2 half = Half(id);
            float slim = Mathf.Min(half.x, half.y) + how.WayWidth * 0.5f;
            foreach (Vector2 at in inward)
            {
                float yaw = dice.Next(4) * 90f + (float)dice.NextDouble() * 24f - 12f;
                if (legs.Exists(leg => Vector2.Distance(OnLeg(leg, at), at) < slim)) continue;
                // Either way round: what won't go along a wall may go across a corner.
                if (!Heap(id, at, yaw, fresh)) Heap(id, at, yaw + 90f, fresh);
            }
        }

        // Low ones flush along the ways, or the gaps the large ones leave let a body cut every corner.
        void Line()
        {
            Vector2 half = Half(Low);
            foreach ((Vector2 from, Vector2 to) in legs)
            {
                Vector2 ahead = (to - from).normalized, aside = new(ahead.y, -ahead.x);
                float yaw = Mathf.Atan2(ahead.x, ahead.y) * Mathf.Rad2Deg + 90f;
                for (float along = 0f; along <= Vector2.Distance(from, to); along += half.x * 0.5f)
                    foreach (int side in new[] { -1, 1 })
                        Heap(Low, from + ahead * along + aside * (side * (how.WayWidth * 0.5f + half.y + 0.01f)), yaw, FreshLow);
            }
        }

        bool Heap(string id, Vector2 at, float yaw, float fresh)
        {
            var heap = new LevelItem { CatalogId = id, Position = at, Yaw = Mathf.Repeat(yaw, 360f), Mirror = dice.Next(2) == 1 };
            FloorBox box = FloorBox.Of(heap, catalog);
            if (Array.Exists(clear, way => box.Overlaps(way, 0f))) return false;
            List<int> under = floor.CellsUnder(box);
            if (under.Count(cell => !covered.Contains(cell)) < under.Count * fresh || !floor.Take(new[] { heap }, out _, rubble: true)) return false;
            covered.UnionWith(under);
            made.Add(heap);
            return true;
        }

        Vector2 Half(string id) => LevelGeometry.HalfSize(new LevelItem { CatalogId = id }, catalog);
    }

    // ---- The ways through

    private static List<(Vector2 from, Vector2 to)> LayWays(LevelRoomFloor floor, Arrangement how, System.Random dice)
    {
        var legs = new List<(Vector2 from, Vector2 to)>();
        var starts = new List<Vector2>();
        foreach (Way way in floor.Ways)
            if (way.IsEntrance && floor.NearestOpen(MiddleOf(floor, way), 1.5f) is Vector2 start) starts.Add(start);
        if (starts.Count == 0) return legs;

        List<Vector2> reached = floor.ReachedFrom(starts[0]), open = reached;
        Vector2 meeting;
        if (starts.Count == 1)
        {
            // One door: the far end, so there is somewhere to go.
            reached = reached.OrderByDescending(at => Vector2.Distance(at, starts[0])).ToList();
            meeting = reached[dice.Next(Mathf.Max(1, reached.Count / 12))];
        }
        else
        {
            float furthest = reached.Max(floor.ToWall);
            reached = reached.FindAll(at => floor.ToWall(at) >= furthest * 0.85f);
            meeting = reached[dice.Next(reached.Count)];
        }

        foreach (Vector2 start in starts)
        {
            Vector2 at = start, line = meeting - start;
            float taken = legs.Sum(leg => Vector2.Distance(leg.from, leg.to)) + line.magnitude;
            if (legs.Count > 0 && taken * how.WayWidth > floor.SquareMetres * MostForWays)
            {
                Join(start);
                continue;
            }
            // Closer together than that the bends run into one open space, and the way is straight again.
            int bends = Mathf.Min(how.Bends, Mathf.FloorToInt(line.magnitude / (how.WayWidth * 2f)));
            int side = 0;
            for (int i = 1; i <= bends; i++, side = -side)
            {
                Vector2 straight = start + line * (i / (bends + 1f)), across = new Vector2(line.y, -line.x).normalized;
                if (side == 0) side = FirstSide(straight, across);
                float room = RoomToward(floor, straight, across * side, how.WayWidth), other = RoomToward(floor, straight, across * -side, how.WayWidth);
                if (room < how.WayWidth && other > room) (room, side) = (other, -side);
                at = Go(at, straight + across * (side * room * (0.8f + 0.15f * (float)dice.NextDouble())));
            }
            Go(at, meeting);
        }

        // To what was there, by the shortest way from the ways there are.
        foreach (Way way in floor.Ways) if (!way.IsEntrance) Visit(MiddleOf(floor, way), 1.5f);
        foreach (FloorBox fixture in floor.Fixtures) Visit(fixture.Centre, fixture.Half.magnitude + 1f);
        return legs;

        Vector2 Go(Vector2 from, Vector2 to)
        {
            List<Vector2> path = floor.PathBetween(from, to);
            for (int i = 1; i < path.Count; i++) legs.Add((path[i - 1], path[i]));
            return path.Count > 0 ? path[path.Count - 1] : from;
        }

        void Visit(Vector2 what, float within)
        {
            // The nearest that can be walked to, which isn't always the nearest: there may be a pocket behind it. What
            // nobody could get to before the rubble gets no way now.
            List<Vector2> near = open.FindAll(at => Vector2.Distance(at, what) <= within);
            if (near.Count > 0) Join(near.OrderBy(at => Vector2.Distance(at, what)).First());
        }

        // Away from the ways there are, or two of them make one wide one, and else to where there is most room for it.
        int FirstSide(Vector2 from, Vector2 across)
        {
            float right = RoomToward(floor, from, across, how.WayWidth), left = RoomToward(floor, from, -across, how.WayWidth);
            float more = legs.Count > 0 ? Away(from + across * right) - Away(from - across * left) : right - left;
            return Mathf.Abs(more) < LevelPlan.Tick ? dice.Next(2) * 2 - 1 : more > 0f ? 1 : -1;
        }

        float Away(Vector2 from) => legs.Min(leg => Vector2.Distance(OnLeg(leg, from), from));

        void Join(Vector2 beside)
        {
            Vector2 nearest = legs.Count == 0 ? meeting : legs.Select(leg => OnLeg(leg, beside)).OrderBy(at => Vector2.Distance(at, beside)).First();
            if (Vector2.Distance(nearest, beside) > how.WayWidth * 0.5f) Go(beside, nearest);
        }
    }

    // How far off a point the way can still be, on open floor and half its own width from the walls.
    private static float RoomToward(LevelRoomFloor floor, Vector2 from, Vector2 direction, float width)
    {
        float off = 0f;
        while (off < FurthestBend && floor.IsOpen(from + direction * (off + LevelPlan.Tick)) && floor.ToWall(from + direction * (off + LevelPlan.Tick)) >= width * 0.5f)
            off += LevelPlan.Tick;
        return off;
    }

    private static Vector2 MiddleOf(LevelRoomFloor floor, Way way)
    {
        Vector2 sum = Vector2.zero;
        foreach (int cell in way.Cells) sum += floor.MiddleOf(cell);
        return sum / way.Cells.Count;
    }

    private static Vector2 OnLeg((Vector2 from, Vector2 to) leg, Vector2 at)
    {
        Vector2 along = leg.to - leg.from;
        return along == Vector2.zero ? leg.from : leg.from + along * Mathf.Clamp01(Vector2.Dot(at - leg.from, along) / along.sqrMagnitude);
    }
}
