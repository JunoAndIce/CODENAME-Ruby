using System.Collections.Generic;
using UnityEngine;

/// <summary>How placing and moving round a position: to the half metre, to a quarter (one tick), or not at all.</summary>
public enum SnapMode { Half, Quarter, Free }

/// <summary>A straight stretch of wall of one kind, in ticks, before any opening is cut into it.</summary>
public readonly struct WallRun
{
    public readonly bool AlongX;
    public readonly int At, From, To;
    public readonly WallKind Kind;
    /// <summary>One side has no room at all.</summary>
    public readonly bool OnVoid;
    /// <summary>One side has no room, or an outside one: a wall of the building's own face.</summary>
    public readonly bool FacesOutside;

    public WallRun(bool alongX, int at, int from, int to, WallKind kind, bool onVoid, bool facesOutside)
    {
        AlongX = alongX;
        At = at;
        From = from;
        To = to;
        Kind = kind;
        OnVoid = onVoid;
        FacesOutside = facesOutside;
    }
}

/// <summary>What keeps an opening from being one gap in one stretch of wall, which is all the builder can cut.</summary>
internal enum OpeningFault { None, NoWall, TwoKinds, WallEndsInIt }

/// <summary>What a plan's rooms and walls come to: outlines, runs of wall, who stands in which room, what a click takes. Changes nothing.</summary>
public static class LevelGeometry
{
    // How far off a wall's middle its two sides are looked at (m): past the wall's own thickness, well inside a room.
    private const float SideProbe = 0.3f;

    public static float Snap(float metres, SnapMode mode) => mode switch
    {
        SnapMode.Half => RoundUpAtHalf(metres * 2f) / 2f,
        SnapMode.Quarter => RoundUpAtHalf(metres / LevelPlan.Tick) * LevelPlan.Tick,
        _ => metres,
    };

    /// <summary>A kind of wall anyone walks straight through, so there is nothing to cut a doorway in.</summary>
    public static bool LetsBodiesThrough(WallKind kind) => kind is WallKind.Open or WallKind.Shattered;

    public static int ToTicks(float metres) => (int)RoundUpAtHalf(metres / LevelPlan.Tick);
    public static float ToMetres(int ticks) => ticks * LevelPlan.Tick;

    // Mathf.Round takes a half to the even number, so a drag would step unevenly.
    private static float RoundUpAtHalf(float value) => Mathf.Floor(value + 0.5f);

    /// <summary>Every tick of wall in the plan, each once: the rooms' outlines and the free walls.</summary>
    public static HashSet<(int x, int z, bool alongX)> Segments(LevelPlan plan) => Segments(plan.Rooms, plan.Walls);

    internal static HashSet<(int x, int z, bool alongX)> Segments(IEnumerable<LevelRoom> rooms, IEnumerable<LevelWall> walls)
    {
        var segments = new HashSet<(int, int, bool)>();
        foreach (LevelRoom room in rooms) AddOutline(room, segments);
        foreach (LevelWall wall in walls)
            for (int i = wall.From; i < wall.To; i++)
                segments.Add(wall.AlongX ? (i, wall.At, true) : (wall.At, i, false));
        return segments;
    }

    // A tick of a rectangle's edge with the room's own floor on both sides is inside the room, which is why an L has no
    // wall across it.
    private static void AddOutline(LevelRoom room, HashSet<(int, int, bool)> segments)
    {
        foreach (RectInt rect in room.Rects)
        {
            for (int x = rect.xMin; x < rect.xMax; x++)
            {
                if (!HasCell(room, x, rect.yMin - 1)) segments.Add((x, rect.yMin, true));
                if (!HasCell(room, x, rect.yMax)) segments.Add((x, rect.yMax, true));
            }
            for (int z = rect.yMin; z < rect.yMax; z++)
            {
                if (!HasCell(room, rect.xMin - 1, z)) segments.Add((rect.xMin, z, false));
                if (!HasCell(room, rect.xMax, z)) segments.Add((rect.xMax, z, false));
            }
        }
    }

    private static bool HasCell(LevelRoom room, int x, int z)
    {
        foreach (RectInt rect in room.Rects)
            if (x >= rect.xMin && x < rect.xMax && z >= rect.yMin && z < rect.yMax) return true;
        return false;
    }

    /// <summary>The walls as runs: neighbouring segments on one line join while their kind and what they face stay the same.</summary>
    public static List<WallRun> Runs(LevelPlan plan)
    {
        var kinds = new Dictionary<(int, int, bool), WallKind>();
        foreach (WallPaint paint in plan.Paints) kinds[(paint.X, paint.Z, paint.AlongX)] = paint.Kind;

        var runs = new List<WallRun>();
        foreach ((int x, int z, bool alongX) segment in InOrder(Segments(plan)))
        {
            WallKind kind = kinds.TryGetValue(segment, out WallKind painted) ? painted : WallKind.Solid;
            Faces(plan.Rooms, segment, out bool onVoid, out bool facesOutside);
            int at = At(segment), along = Along(segment);
            if (runs.Count > 0)
            {
                WallRun last = runs[runs.Count - 1];
                if (last.AlongX == segment.alongX && last.At == at && last.To == along
                    && last.Kind == kind && last.OnVoid == onVoid && last.FacesOutside == facesOutside)
                {
                    runs[runs.Count - 1] = new WallRun(last.AlongX, at, last.From, along + 1, kind, onVoid, facesOutside);
                    continue;
                }
            }
            runs.Add(new WallRun(segment.alongX, at, along, along + 1, kind, onVoid, facesOutside));
        }
        return runs;
    }

    /// <summary>
    /// Whether an opening could be cut among these walls, and the kind it is in: the same question the runs answer, for
    /// walls that aren't in a plan yet. One in a wall that is open already has nothing to be cut in, so only its kind counts.
    /// </summary>
    internal static OpeningFault FaultOf(LevelOpening opening, IReadOnlyList<LevelRoom> rooms, HashSet<(int x, int z, bool alongX)> walls,
        Dictionary<(int x, int z, bool alongX), WallKind> kinds, out WallKind kind)
    {
        WallKind KindAt((int, int, bool) segment) => kinds.TryGetValue(segment, out WallKind painted) ? painted : WallKind.Solid;
        (int x, int z, bool alongX) Tick(int along) => opening.AlongX ? (along, opening.At, true) : (opening.At, along, false);

        kind = KindAt(Tick(opening.From));
        for (int i = opening.From; i < opening.To; i++)
            if (!walls.Contains(Tick(i))) return OpeningFault.NoWall;
        for (int i = opening.From; i < opening.To; i++)
            if (KindAt(Tick(i)) != kind) return OpeningFault.TwoKinds;
        if (LetsBodiesThrough(kind)) return OpeningFault.None;

        Faces(rooms, Tick(opening.From), out bool onVoid, out bool facesOutside);
        for (int i = opening.From + 1; i < opening.To; i++)
        {
            Faces(rooms, Tick(i), out bool thisOnVoid, out bool thisFacesOutside);
            if (thisOnVoid != onVoid || thisFacesOutside != facesOutside) return OpeningFault.WallEndsInIt;
            foreach (int side in new[] { opening.At - 1, opening.At })
            {
                (int, int, bool) meeting = opening.AlongX ? (i, side, false) : (side, i, true);
                if (walls.Contains(meeting) && !LetsBodiesThrough(KindAt(meeting))) return OpeningFault.WallEndsInIt;
            }
        }
        return OpeningFault.None;
    }

    /// <summary>The wall nearest a point, within `reach` (m), and only those running one way when asked.</summary>
    internal static bool WallNear(IEnumerable<WallRun> runs, Vector2 at, float reach, bool? alongX, out WallRun wall)
    {
        wall = default;
        float nearest = reach;
        bool found = false;
        foreach (WallRun run in runs)
        {
            if (alongX.HasValue && run.AlongX != alongX) continue;
            float along = run.AlongX ? at.x : at.y;
            Vector2 closest = OnLine(run.AlongX, ToMetres(run.At), Mathf.Clamp(along, ToMetres(run.From), ToMetres(run.To)));
            float distance = Vector2.Distance(at, closest);
            if (distance > nearest || found && distance == nearest) continue;
            nearest = distance;
            wall = run;
            found = true;
        }
        return found;
    }

    /// <summary>The opening in a wall that far along it (m), or null where there is none.</summary>
    internal static LevelOpening OpeningOn(LevelPlan plan, WallRun wall, float along) => plan.Openings.Find(opening =>
        opening.AlongX == wall.AlongX && opening.At == wall.At && along >= ToMetres(opening.From) && along <= ToMetres(opening.To));

    // Line by line and along each, so that a segment follows the one it joins.
    private static List<(int x, int z, bool alongX)> InOrder(HashSet<(int x, int z, bool alongX)> segments)
    {
        var ordered = new List<(int x, int z, bool alongX)>(segments);
        ordered.Sort((a, b) =>
        {
            if (a.alongX != b.alongX) return a.alongX ? -1 : 1;
            int byLine = At(a).CompareTo(At(b));
            return byLine != 0 ? byLine : Along(a).CompareTo(Along(b));
        });
        return ordered;
    }

    /// <summary>A room's outline as straight lines (m).</summary>
    internal static List<(Vector2 from, Vector2 to)> Outline(LevelRoom room)
    {
        var segments = new HashSet<(int, int, bool)>();
        AddOutline(room, segments);
        var lines = new List<(Vector2 from, Vector2 to)>();
        foreach ((int x, int z, bool alongX) segment in InOrder(segments))
        {
            Vector2 from = new(ToMetres(segment.x), ToMetres(segment.z));
            Vector2 to = from + (segment.alongX ? Vector2.right : Vector2.up) * LevelPlan.Tick;
            bool joins = lines.Count > 0 && lines[lines.Count - 1].to == from
                && (segment.alongX ? lines[lines.Count - 1].from.y == from.y : lines[lines.Count - 1].from.x == from.x);
            if (joins) lines[lines.Count - 1] = (lines[lines.Count - 1].from, to);
            else lines.Add((from, to));
        }
        return lines;
    }

    private static int At((int x, int z, bool alongX) segment) => segment.alongX ? segment.z : segment.x;
    private static int Along((int x, int z, bool alongX) segment) => segment.alongX ? segment.x : segment.z;

    private static void Faces(IReadOnlyList<LevelRoom> rooms, (int x, int z, bool alongX) segment, out bool onVoid, out bool facesOutside)
    {
        float at = ToMetres(At(segment)), along = ToMetres(Along(segment)) + LevelPlan.Tick * 0.5f;
        LevelRoom low = RoomAt(rooms, OnLine(segment.alongX, at - SideProbe, along));
        LevelRoom high = RoomAt(rooms, OnLine(segment.alongX, at + SideProbe, along));
        onVoid = low == null || high == null;
        facesOutside = onVoid || low.Outside || high.Outside;
    }

    private static Vector2 OnLine(bool alongX, float at, float along) => alongX ? new Vector2(along, at) : new Vector2(at, along);

    /// <summary>The room whose floor holds the point (m), or null when none does.</summary>
    public static LevelRoom RoomAt(LevelPlan plan, Vector2 metres) => RoomAt(plan.Rooms, metres);

    private static LevelRoom RoomAt(IReadOnlyList<LevelRoom> rooms, Vector2 metres)
    {
        Vector2 ticks = metres / LevelPlan.Tick;
        foreach (LevelRoom room in rooms)
            foreach (RectInt rect in room.Rects)
                if (ticks.x >= rect.xMin && ticks.x < rect.xMax && ticks.y >= rect.yMin && ticks.y < rect.yMax) return room;
        return null;
    }

    /// <summary>Whether a rectangle would lie over another room's floor. Sharing an edge isn't lying over it.</summary>
    public static bool Overlaps(LevelPlan plan, RectInt rect, int ignoreRoomId, out LevelRoom other)
    {
        foreach (LevelRoom room in plan.Rooms)
        {
            if (room.Id == ignoreRoomId) continue;
            foreach (RectInt held in room.Rects)
            {
                if (!rect.Overlaps(held)) continue;
                other = room;
                return true;
            }
        }
        other = null;
        return false;
    }

    /// <summary>The rectangle (ticks) that holds everything in the plan. Empty for an empty plan.</summary>
    public static RectInt Bounds(LevelPlan plan)
    {
        int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
        void Take(int x1, int z1, int x2, int z2)
        {
            minX = Mathf.Min(minX, x1);
            minZ = Mathf.Min(minZ, z1);
            maxX = Mathf.Max(maxX, x2);
            maxZ = Mathf.Max(maxZ, z2);
        }
        void TakePoint(Vector2 metres)
        {
            Vector2 ticks = metres / LevelPlan.Tick;
            Take(Mathf.FloorToInt(ticks.x), Mathf.FloorToInt(ticks.y), Mathf.CeilToInt(ticks.x), Mathf.CeilToInt(ticks.y));
        }

        foreach (LevelRoom room in plan.Rooms)
            foreach (RectInt rect in room.Rects) Take(rect.xMin, rect.yMin, rect.xMax, rect.yMax);
        foreach (LevelWall wall in plan.Walls)
        {
            if (wall.AlongX) Take(wall.From, wall.At, wall.To, wall.At);
            else Take(wall.At, wall.From, wall.At, wall.To);
        }
        foreach (LevelItem item in plan.Items) TakePoint(item.Position);
        foreach (LevelEnemy enemy in plan.Enemies)
        {
            TakePoint(enemy.Position);
            foreach (Vector2 point in enemy.Route) TakePoint(point);
        }
        foreach (LevelMarker marker in plan.Markers) TakePoint(marker.Position);
        return minX > maxX ? default : new RectInt(minX, minZ, maxX - minX, maxZ - minZ);
    }

    // ---------------------------------------------------------------- picking and dragging

    // How near a post or a marker's middle a click must be (m): about as wide as they're drawn.
    internal const float PostRadius = 0.5f;
    // The square drawn and picked for an item whose catalog entry is gone, so it can still be found and deleted (m).
    private const float LostItemSize = 0.5f;

    /// <summary>
    /// What a click takes: the small things on top of the large ones. A wall here is one drawn on its own; a room's
    /// outline belongs to the room.
    /// </summary>
    public static bool Pick(LevelPlan plan, LevelCatalog catalog, Vector2 at, float tolerance, out LevelRef hit)
    {
        LevelRef? best = null;
        float least = float.MaxValue;
        void Offer(LevelElement kind, int id, float measure, bool taken)
        {
            if (!taken || measure >= least) return;
            best = new LevelRef(kind, id);
            least = measure;
        }

        foreach (LevelMarker marker in plan.Markers)
            Offer(LevelElement.Marker, marker.Id, Vector2.Distance(at, marker.Position), Vector2.Distance(at, marker.Position) <= PostRadius);
        if (best == null)
            foreach (LevelEnemy enemy in plan.Enemies)
                Offer(LevelElement.Enemy, enemy.Id, Vector2.Distance(at, enemy.Position), Vector2.Distance(at, enemy.Position) <= PostRadius);
        if (best == null)
            foreach (LevelItem item in plan.Items)
            {
                // The smallest under the click, or a cup on a table could never be taken.
                Vector2 half = HalfSize(item, catalog);
                Offer(LevelElement.Item, item.Id, half.x * half.y, Covers(item, catalog, at));
            }
        if (best == null)
            foreach (LevelOpening opening in plan.Openings)
            {
                float away = DistanceToLine(at, opening.AlongX, opening.At, opening.From, opening.To);
                Offer(LevelElement.Opening, opening.Id, away, away <= tolerance);
            }
        if (best == null)
            foreach (LevelWall wall in plan.Walls)
            {
                float away = DistanceToLine(at, wall.AlongX, wall.At, wall.From, wall.To);
                Offer(LevelElement.Wall, wall.Id, away, away <= tolerance);
            }
        if (best == null && RoomAt(plan, at) is LevelRoom room) best = new LevelRef(LevelElement.Room, room.Id);

        hit = best ?? default;
        return best != null;
    }

    /// <summary>Everything whose anchor lies in an area (m).</summary>
    public static List<LevelRef> BoxSelect(LevelPlan plan, Rect area)
    {
        var taken = new List<LevelRef>();
        foreach (LevelRef element in Everything(plan))
            if (Anchor(plan, element) is Vector2 at && area.Contains(at)) taken.Add(element);
        return taken;
    }

    internal static IEnumerable<LevelRef> Everything(LevelPlan plan)
    {
        foreach (LevelRoom room in plan.Rooms) yield return new LevelRef(LevelElement.Room, room.Id);
        foreach (LevelWall wall in plan.Walls) yield return new LevelRef(LevelElement.Wall, wall.Id);
        foreach (LevelOpening opening in plan.Openings) yield return new LevelRef(LevelElement.Opening, opening.Id);
        foreach (LevelItem item in plan.Items) yield return new LevelRef(LevelElement.Item, item.Id);
        foreach (LevelEnemy enemy in plan.Enemies) yield return new LevelRef(LevelElement.Enemy, enemy.Id);
        foreach (LevelMarker marker in plan.Markers) yield return new LevelRef(LevelElement.Marker, marker.Id);
    }

    /// <summary>The one point (m) an element counts as being at: a room's is its first rectangle's centre. Null when it is no longer in the plan.</summary>
    internal static Vector2? Anchor(LevelPlan plan, LevelRef element)
    {
        switch (element.Kind)
        {
            case LevelElement.Room: return plan.Rooms.Find(e => e.Id == element.Id) is { Rects: { Count: > 0 } } room ? room.Rects[0].center * LevelPlan.Tick : null;
            case LevelElement.Wall: return plan.Walls.Find(e => e.Id == element.Id) is LevelWall wall ? Middle(wall.AlongX, wall.At, wall.From, wall.To) : null;
            case LevelElement.Opening: return plan.Openings.Find(e => e.Id == element.Id) is LevelOpening door ? Middle(door.AlongX, door.At, door.From, door.To) : null;
            case LevelElement.Item: return plan.Items.Find(e => e.Id == element.Id)?.Position;
            case LevelElement.Enemy: return plan.Enemies.Find(e => e.Id == element.Id)?.Position;
            case LevelElement.Marker: return plan.Markers.Find(e => e.Id == element.Id)?.Position;
            default: throw new System.ArgumentOutOfRangeException(nameof(element), element.Kind, "No anchor is written for this kind.");
        }
    }

    private static Vector2 Middle(bool alongX, int at, int from, int to) => OnLine(alongX, ToMetres(at), (from + to) * 0.5f * LevelPlan.Tick);

    /// <summary>A point along a wall's line (m), given in ticks.</summary>
    internal static Vector2 EndOf(bool alongX, int at, int along) => OnLine(alongX, ToMetres(at), ToMetres(along));

    /// <summary>An item's outline on the floor (m), corner by corner.</summary>
    internal static Vector2[] Outline(LevelItem item, LevelCatalog catalog)
    {
        Vector2 half = HalfSize(item, catalog);
        float yaw = YawOf(item, catalog);
        return new[]
        {
            item.Position + Turned(new Vector2(-half.x, -half.y), yaw), item.Position + Turned(new Vector2(-half.x, half.y), yaw),
            item.Position + Turned(new Vector2(half.x, half.y), yaw), item.Position + Turned(new Vector2(half.x, -half.y), yaw),
        };
    }

    /// <summary>Whether a point (m) is over the item, seen from above.</summary>
    internal static bool Covers(LevelItem item, LevelCatalog catalog, Vector2 at)
    {
        Vector2 half = HalfSize(item, catalog), off = Turned(at - item.Position, -YawOf(item, catalog));
        return Mathf.Abs(off.x) <= half.x && Mathf.Abs(off.y) <= half.y;
    }

    /// <summary>How high above the item's foot small things stand on it (m), or 0 when nothing can.</summary>
    internal static float TopOf(LevelItem item, LevelCatalog catalog) =>
        (catalog.Find(item.CatalogId)?.TopHeight ?? 0f) * item.Scale.y;

    // The builder stands an item with its footprint's middle on its position, so only the size and the turn matter.
    internal static Vector2 HalfSize(LevelItem item, LevelCatalog catalog)
    {
        CatalogEntry entry = catalog != null ? catalog.Find(item.CatalogId) : null;
        if (entry == null || entry.Prefab == null) return Vector2.one * (LostItemSize * 0.5f);
        Vector3 half = LevelCatalog.Footprint(entry.Prefab).extents;
        return new Vector2(half.x * Mathf.Abs(item.Scale.x), half.z * Mathf.Abs(item.Scale.z));
    }

    // As the builder turns it.
    internal static float YawOf(LevelItem item, LevelCatalog catalog)
    {
        float offset = (catalog != null ? catalog.Find(item.CatalogId) : null)?.YawOffset ?? 0f;
        return item.Yaw + (item.Mirror ? -offset : offset);
    }

    /// <summary>A vector on the floor turned by a yaw, clockwise from above.</summary>
    internal static Vector2 Turned(Vector2 vector, float yaw)
    {
        float sin = Mathf.Sin(yaw * Mathf.Deg2Rad), cos = Mathf.Cos(yaw * Mathf.Deg2Rad);
        return new Vector2(vector.x * cos + vector.y * sin, vector.y * cos - vector.x * sin);
    }

    private static float DistanceToLine(Vector2 at, bool alongX, int line, int from, int to)
    {
        float along = alongX ? at.x : at.y, off = (alongX ? at.y : at.x) - ToMetres(line);
        return new Vector2(along - Mathf.Clamp(along, ToMetres(from), ToMetres(to)), off).magnitude;
    }

    /// <summary>
    /// How far a drag carries the selection, so that `anchor`, where the dragged thing stood, lands on the grid. Anything
    /// kept in ticks can't move freely, and what moves with it goes exactly as far.
    /// </summary>
    public static void DragStep(Vector2 anchor, Vector2 drag, SnapMode mode, bool onTicks, out Vector2Int ticks, out Vector2 metres)
    {
        if (onTicks && mode == SnapMode.Free) mode = SnapMode.Quarter;
        Vector2 to = anchor + drag;
        metres = new Vector2(Snap(to.x, mode), Snap(to.y, mode)) - anchor;
        ticks = new Vector2Int(ToTicks(metres.x), ToTicks(metres.y));
        if (onTicks) metres = (Vector2)ticks * LevelPlan.Tick;
    }
}
