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

/// <summary>What a plan's rooms and walls come to: outlines, runs of wall, who stands in which room. Changes nothing.</summary>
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

        var segments = new List<(int x, int z, bool alongX)>(Segments(plan));
        segments.Sort((a, b) =>
        {
            if (a.alongX != b.alongX) return a.alongX ? -1 : 1;
            int byLine = At(a).CompareTo(At(b));
            return byLine != 0 ? byLine : Along(a).CompareTo(Along(b));
        });

        var runs = new List<WallRun>();
        foreach ((int x, int z, bool alongX) segment in segments)
        {
            WallKind kind = kinds.TryGetValue(segment, out WallKind painted) ? painted : WallKind.Solid;
            Faces(plan, segment, out bool onVoid, out bool facesOutside);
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

    private static int At((int x, int z, bool alongX) segment) => segment.alongX ? segment.z : segment.x;
    private static int Along((int x, int z, bool alongX) segment) => segment.alongX ? segment.x : segment.z;

    private static void Faces(LevelPlan plan, (int x, int z, bool alongX) segment, out bool onVoid, out bool facesOutside)
    {
        float at = ToMetres(At(segment)), along = ToMetres(Along(segment)) + LevelPlan.Tick * 0.5f;
        LevelRoom low = RoomAt(plan, OnLine(segment.alongX, at - SideProbe, along));
        LevelRoom high = RoomAt(plan, OnLine(segment.alongX, at + SideProbe, along));
        onVoid = low == null || high == null;
        facesOutside = onVoid || low.Outside || high.Outside;
    }

    private static Vector2 OnLine(bool alongX, float at, float along) => alongX ? new Vector2(along, at) : new Vector2(at, along);

    /// <summary>The room whose floor holds the point (m), or null when none does.</summary>
    public static LevelRoom RoomAt(LevelPlan plan, Vector2 metres)
    {
        Vector2 ticks = metres / LevelPlan.Tick;
        foreach (LevelRoom room in plan.Rooms)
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
}
