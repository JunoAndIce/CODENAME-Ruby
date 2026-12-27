using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>A place in a room that must stay reachable from the others: a doorway, an open side, a post or a marker.</summary>
internal sealed class Way
{
    public readonly string Name;
    public readonly LevelOpening Opening;
    /// <summary>The cells of it that lie in the room.</summary>
    public readonly List<int> Cells = new();

    public Way(string name, LevelOpening opening = null)
    {
        Name = name;
        Opening = opening;
    }
}

/// <summary>A stretch of a room's wall with no doorway in it, seen from the side the room is on. In ticks.</summary>
internal readonly struct WallStretch
{
    public readonly bool AlongX;
    public readonly int At, From, To;
    /// <summary>1 where the room is on the high side of the wall, -1 where it is on the low one.</summary>
    public readonly int Side;
    /// <summary>The room's face of the wall (m), on the axis across it.</summary>
    public readonly float Face;

    public WallStretch(bool alongX, int at, int from, int to, int side, float face) =>
        (AlongX, At, From, To, Side, Face) = (alongX, at, from, to, side, face);

    /// <summary>The quarter turns, clockwise, that put a back to the south against it.</summary>
    public int Turns => AlongX ? Side > 0 ? 0 : 2 : Side > 0 ? 1 : 3;
}

/// <summary>
/// One room's floor as something can still be stood on it: its walls, what is in it, and the ways through it. It answers
/// from the plan alone, so a room can be dressed without building it, and it never changes the plan.
/// </summary>
internal sealed class LevelRoomFloor
{
    // How deep a clear space every opening keeps in front of it (m). The problems list looks half as deep.
    private const float DoorwayDepth = 1f;
    // Half the narrowest way that counts as open (m), with room to spare for a chase.
    private const float Roomy = 0.5f;
    // Half the narrowest the grid lets a body through (m). A way that tight already is kept too, and not made worse.
    private const float Tight = 0.35f;
    // What things side by side may share, as in the problems list.
    private const float Skin = 0.02f;
    // How near a post or marker the ground counts as being at it (m).
    private const float AtPost = 0.75f;

    // The room's floor seen four ways, the strictest first: what is shut to a wide body and to a slim one, with the loose
    // things that were there counted as in the way, and without, since an enemy shoves the light ones.
    private const int Views = 4;
    private static readonly float[] Radius = { Roomy, Roomy, Tight, Tight };
    private static readonly bool[] CountsLoose = { true, false, true, false };

    private readonly LevelPlan _plan;
    private readonly LevelRoom _room;
    private readonly LevelCatalog _catalog;
    private readonly RectInt _bounds;
    private readonly bool[] _inRoom;
    private readonly bool[][] _shut = new bool[Views][];
    private readonly List<FloorBox> _walls = new(), _solids = new(), _kept = new();
    private readonly List<(FloorBox box, Way way)> _doorways = new();
    private readonly List<Way> _ways = new();
    // Ways that could be walked between when the room was as it is in the plan, and in which view.
    private readonly List<(int view, List<Way> ways)> _joined = new();
    private readonly Dictionary<string, (bool solid, bool loose)> _hefts = new();

    private readonly int[] _seen;
    private int _look;
    private readonly int[] _queue;
    private readonly List<(int view, int cell)> _justShut = new();

    public IReadOnlyList<Way> Ways => _ways;
    public readonly List<WallStretch> Stretches = new();
    /// <summary>The cells of the room, by index.</summary>
    public readonly List<int> Cells = new();
    public float SquareMetres => Cells.Count * LevelPlan.Tick * LevelPlan.Tick;

    public LevelRoomFloor(LevelPlan plan, LevelRoom room, LevelCatalog catalog)
    {
        (_plan, _room, _catalog) = (plan, room, catalog);
        Vector2Int low = new(room.Rects.Min(r => r.xMin), room.Rects.Min(r => r.yMin)), high = new(room.Rects.Max(r => r.xMax), room.Rects.Max(r => r.yMax));
        _bounds = new RectInt(low, high - low);
        int cells = _bounds.width * _bounds.height;
        _inRoom = new bool[cells];
        foreach (RectInt rect in room.Rects)
            for (int z = rect.yMin; z < rect.yMax; z++)
                for (int x = rect.xMin; x < rect.xMax; x++) _inRoom[IndexOf(x, z)] = true;
        for (int i = 0; i < cells; i++) if (_inRoom[i]) Cells.Add(i);
        for (int view = 0; view < Views; view++) _shut[view] = new bool[cells];
        _seen = new int[cells];
        _queue = new int[cells];

        foreach (WallRun run in LevelDrawing.Runs(plan)) AddWall(run);
        foreach (LevelEnemy enemy in plan.Enemies) AddPost(enemy);
        foreach (LevelMarker marker in plan.Markers) AddPlace(marker.Position, "a marker");
        foreach (LevelItem item in plan.Items)
        {
            (bool solid, bool loose) = HeftOf(item);
            if (solid) AddSolid(FloorBox.Of(item, catalog), loose);
        }
        _justShut.Clear();
        for (int view = 0; view < Views; view++) FindJoined(view);
    }

    // ---- Cells

    private int IndexOf(int x, int z) => (z - _bounds.yMin) * _bounds.width + x - _bounds.xMin;
    private bool HasCell(int x, int z) => _bounds.Contains(new Vector2Int(x, z)) && _inRoom[IndexOf(x, z)];

    /// <summary>The middle of a cell (m).</summary>
    public Vector2 MiddleOf(int cell) =>
        new Vector2(_bounds.xMin + cell % _bounds.width + 0.5f, _bounds.yMin + cell / _bounds.width + 0.5f) * LevelPlan.Tick;

    /// <summary>From a point to the nearest wall or open side of the room (m).</summary>
    public float ToWall(Vector2 at)
    {
        float nearest = float.MaxValue;
        foreach (FloorBox wall in _walls) nearest = Mathf.Min(nearest, wall.DistanceTo(at));
        return nearest;
    }

    // ---- What is there

    private void AddWall(WallRun run)
    {
        bool open = LevelGeometry.LetsBodiesThrough(run.Kind);
        float half = PoliceStationBuilder.ThicknessOf(run.Kind) * 0.5f, line = LevelGeometry.ToMetres(run.At);
        bool Beside(int along, int side) => run.AlongX ? HasCell(along, side > 0 ? run.At : run.At - 1) : HasCell(side > 0 ? run.At : run.At - 1, along);
        // In the parts that this room sees the same way: a long wall runs on past it.
        for (int from = run.From, to; from < run.To; from = to)
        {
            bool low = Beside(from, -1), high = Beside(from, 1);
            for (to = from + 1; to < run.To && Beside(to, -1) == low && Beside(to, 1) == high;) to++;
            // An open wall drawn through the middle of the room is nothing at all.
            if (!low && !high || open && low && high) continue;

            List<LevelOpening> gaps = open ? new List<LevelOpening>()
                : _plan.Openings.FindAll(o => o.AlongX == run.AlongX && o.At == run.At && o.From < to && o.To > from).OrderBy(o => o.From).ToList();
            _walls.Add(BoxOf(run.AlongX, line, half, from, to));
            foreach (int side in new[] { -1, 1 })
            {
                if (!(side < 0 ? low : high)) continue;
                string direction = low && high ? "inner" : run.AlongX ? side < 0 ? "north" : "south" : side < 0 ? "east" : "west";
                if (open) AddWay(new Way($"open {direction} side"), run.AlongX, run.At, from, to, side, 1);
                foreach (LevelOpening gap in gaps)
                {
                    var way = new Way($"{direction} {LevelProblems.Name(gap.Kind)}", gap);
                    int depth = LevelGeometry.ToTicks(DoorwayDepth);
                    AddWay(way, run.AlongX, run.At, gap.From, gap.To, side, depth);
                    int near = side < 0 ? run.At - depth : run.At;
                    _doorways.Add((run.AlongX ? BoxOf(gap.From, near, gap.To, near + depth) : BoxOf(near, gap.From, near + depth, gap.To), way));
                }
            }
            if (open) continue;

            int start = from;
            foreach ((int gapFrom, int gapTo) in gaps.Select(o => (o.From, o.To)).Append((to, to)))
            {
                if (gapFrom > start)
                {
                    Shut(BoxOf(run.AlongX, line, half, start, gapFrom), false);
                    if (low) Stretches.Add(new WallStretch(run.AlongX, run.At, start, gapFrom, -1, line - half));
                    if (high) Stretches.Add(new WallStretch(run.AlongX, run.At, start, gapFrom, 1, line + half));
                }
                start = Mathf.Max(start, gapTo);
            }
        }
    }

    private static FloorBox BoxOf(bool alongX, float line, float half, int from, int to)
    {
        float middle = (from + to) * 0.5f * LevelPlan.Tick, reach = (to - from) * 0.5f * LevelPlan.Tick;
        return alongX ? new FloorBox(new Vector2(middle, line), new Vector2(reach, half)) : new FloorBox(new Vector2(line, middle), new Vector2(half, reach));
    }

    private static FloorBox BoxOf(int x1, int z1, int x2, int z2) =>
        new(new Vector2(x1 + x2, z1 + z2) * (LevelPlan.Tick * 0.5f), new Vector2(x2 - x1, z2 - z1) * (LevelPlan.Tick * 0.5f));

    private void AddWay(Way way, bool alongX, int at, int from, int to, int side, int depth)
    {
        for (int along = from; along < to; along++)
            for (int off = 0; off < depth; off++)
            {
                int across = side < 0 ? at - 1 - off : at + off;
                (int x, int z) = alongX ? (along, across) : (across, along);
                if (HasCell(x, z)) way.Cells.Add(IndexOf(x, z));
            }
        if (way.Cells.Count > 0) _ways.Add(way);
    }

    private void AddPost(LevelEnemy enemy)
    {
        AddPlace(enemy.Position, "an enemy's post");
        for (int i = 0; i < enemy.Route.Count; i++)
        {
            AddPlace(enemy.Route[i], "an enemy's route");
            _kept.Add(FloorBox.Along(i == 0 ? enemy.Position : enemy.Route[i - 1], enemy.Route[i], Tight));
        }
    }

    private void AddPlace(Vector2 at, string name)
    {
        if (LevelGeometry.RoomAt(_plan, at) != _room) return;
        _kept.Add(new FloorBox(at, Vector2.one * LevelGeometry.PostRadius));
        var way = new Way(name);
        way.Cells.AddRange(Cells.Where(cell => Vector2.Distance(MiddleOf(cell), at) < AtPost));
        _ways.Add(way);
    }

    private (bool solid, bool loose) HeftOf(LevelItem item)
    {
        if (_hefts.TryGetValue(item.CatalogId, out (bool, bool) known)) return known;
        CatalogEntry entry = _catalog.Find(item.CatalogId);
        // One that is gone from the catalog may be anything, so nothing goes on it.
        if (entry == null || entry.Prefab == null) return _hefts[item.CatalogId] = (true, false);
        ItemHeft heft = LevelCatalog.Describe(entry.Prefab).heft;
        return _hefts[item.CatalogId] = (heft != ItemHeft.Decor, heft == ItemHeft.Loose);
    }

    private void AddSolid(FloorBox box, bool loose)
    {
        _solids.Add(box);
        Shut(box, loose);
    }

    // Marks the cells a body's middle can't be in any more, and notes which those are.
    private void Shut(FloorBox box, bool loose)
    {
        Vector2 reach = box.Reach + Vector2.one * Roomy;
        Vector2Int low = Vector2Int.FloorToInt((box.Centre - reach) / LevelPlan.Tick), high = Vector2Int.CeilToInt((box.Centre + reach) / LevelPlan.Tick);
        for (int z = Mathf.Max(low.y, _bounds.yMin); z < Mathf.Min(high.y, _bounds.yMax); z++)
            for (int x = Mathf.Max(low.x, _bounds.xMin); x < Mathf.Min(high.x, _bounds.xMax); x++)
            {
                int cell = IndexOf(x, z);
                if (!_inRoom[cell]) continue;
                float distance = box.DistanceTo(MiddleOf(cell));
                for (int view = 0; view < Views; view++)
                {
                    if (distance >= Radius[view] || loose && !CountsLoose[view] || _shut[view][cell]) continue;
                    _shut[view][cell] = true;
                    _justShut.Add((view, cell));
                }
            }
    }

    // ---- The ways through

    private void FindJoined(int view)
    {
        var left = new List<Way>(_ways);
        while (left.Count > 0)
        {
            Flood(view, left[0]);
            List<Way> together = left.FindAll(way => way == left[0] || Reached(way));
            left.RemoveAll(together.Contains);
            // Joined in a stricter view is joined in this one, for as long as that one holds.
            if (together.Count > 1 && !_joined.Any(known => together.All(known.ways.Contains))) _joined.Add((view, together));
        }
    }

    private bool Reached(Way way)
    {
        foreach (int cell in way.Cells) if (_seen[cell] == _look) return true;
        return false;
    }

    private void Flood(int view, Way from)
    {
        _look++;
        bool[] shut = _shut[view];
        int head = 0, tail = 0, width = _bounds.width;
        void Step(int cell)
        {
            if (_seen[cell] == _look || shut[cell] || !_inRoom[cell]) return;
            _seen[cell] = _look;
            _queue[tail++] = cell;
        }
        foreach (int cell in from.Cells) Step(cell);
        while (head < tail)
        {
            int cell = _queue[head++], x = cell % width;
            if (x > 0) Step(cell - 1);
            if (x < width - 1) Step(cell + 1);
            if (cell >= width) Step(cell - width);
            if (cell < _inRoom.Length - width) Step(cell + width);
        }
    }

    // The first way that was joined to others and isn't any more, or null.
    private Way FindParted()
    {
        foreach ((int view, List<Way> ways) in _joined)
        {
            Flood(view, ways[0]);
            foreach (Way way in ways)
                if (!Reached(way)) return way;
        }
        return null;
    }

    // ---- Putting something there

    /// <summary>
    /// Stands things on the floor together, or none of them and says why. They may touch each other. A `why` in the
    /// doorway's name means there was room, but not without shutting a way through.
    /// </summary>
    public bool Take(IEnumerable<LevelItem> items, out string why)
    {
        why = NoRoom;
        var solids = new List<FloorBox>();
        foreach (LevelItem item in items)
        {
            FloorBox box = FloorBox.Of(item, _catalog);
            if (!IsOnTheFloor(box)) return false;
            if (!HeftOf(item).solid) continue;
            foreach (FloorBox there in _solids) if (box.Overlaps(there, Skin)) return false;
            foreach (FloorBox kept in _kept) if (box.Overlaps(kept, Skin)) return false;
            solids.Add(box);
        }
        foreach (FloorBox box in solids)
            foreach ((FloorBox clear, Way way) in _doorways)
                if (box.Overlaps(clear, Skin)) return Refuse(out why, $"they would block the {way.Name}");

        why = null;
        if (solids.Count == 0) return true;
        _justShut.Clear();
        foreach (FloorBox box in solids) Shut(box, false);
        if (FindParted() is Way parted)
        {
            foreach ((int view, int cell) in _justShut) _shut[view][cell] = false;
            return Refuse(out why, $"they would block the way to {(parted.Opening != null || parted.Name.StartsWith("open ") ? "the " : "")}{parted.Name}");
        }
        _solids.AddRange(solids);
        return true;
    }

    internal const string NoRoom = "there is no room for them";

    // Clear of every wall, doorways and open sides among them, so all of it is on the side its middle is.
    private bool IsOnTheFloor(in FloorBox box)
    {
        Vector2 ticks = box.Centre / LevelPlan.Tick;
        if (!HasCell(Mathf.FloorToInt(ticks.x), Mathf.FloorToInt(ticks.y))) return false;
        foreach (FloorBox wall in _walls) if (box.Overlaps(wall, Skin)) return false;
        return true;
    }

    private static bool Refuse(out string why, string because)
    {
        why = because;
        return false;
    }
}
