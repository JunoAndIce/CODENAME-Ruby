using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What one room search covers, built round one spot (spec 2026-12-16-searches-without-jobs, "What a room search
/// covers"). A spot in a room holding no rooms searches that room whole. Anywhere else it searches the ground within
/// the radius. Either way the flood stops at the doorway of every room holding no rooms, and a side room whose doorway
/// lies within the radius of the spot is searched whole too: someone lost by a cell door may have ducked through it,
/// while walking through every doorway would send a corridor's searcher through every office along it. A room a wall splits in two is
/// searched in the part the spot is in, since the flood never crosses a wall, and only ground the flood reached is in the
/// area: a parallel corridor behind a wall, though within the circle, is somewhere else.
///
/// Built once when the search starts and never grows, so a search floods once, never per step or per searcher. A
/// plain class.
/// </summary>
public class SearchArea
{
    private const float PointSpacing = 1f;   // metres between points to clear: finer costs rays and looks no different

    // Scratch for building, shared by every area: one is built at a time, on the main thread.
    private static readonly List<Vector3> Reached = new();          // every cell the flood reached
    private static readonly HashSet<Vector2Int> Kept = new();       // cells already made points, so each is kept once
    private static readonly Dictionary<Room, Vector3> SideDoors = new(); // side rooms the flood met, at the door nearest the spot

    private readonly List<Room> _rooms = new();
    private readonly List<Vector3> _ground = new();
    private readonly HashSet<Vector2Int> _reached = new();   // every cell the flood reached, which Contains reads
    private readonly Vector3 _place;
    private readonly float _radius;
    private readonly PathGrid _floor;
    private readonly Func<Vector3, Room> _leafRoomAt;   // the room holding no rooms at a point, which Contains reads
    private readonly Room _room;                        // the room the spot is in, or null outside rooms

    /// <summary>
    /// One spot's area (see the class comment): its room holding no rooms whole, or the ground within `radius` of it up
    /// to the doorways of such rooms. `leafRoomAt` gives the room holding no rooms at a point on its own floor, or null
    /// (Intel.LeafRoomAt). On no grid, or with no open ground, it has no ground, and the coverage built on it warns.
    /// </summary>
    public SearchArea(Vector3 spot, float radius, Func<Vector3, Room> leafRoomAt)
    {
        _leafRoomAt = leafRoomAt;
        _place = spot;
        _radius = radius;
        _floor = PathGrid.At(spot);
        if (_floor == null) return;

        _room = leafRoomAt(spot);
        if (_room != null) _rooms.Add(_room);
        Flood(spot, radius);
    }

    // Inside the spot's own room, or, outside rooms, within the circle and in no room holding no rooms.
    private bool InMainShape(Vector3 point) => _room != null
        ? _room.Contains(point)
        : VelocityUtil.FlatDistance(point, _place) <= _radius && _leafRoomAt(point) == null;

    // The start is the open cell nearest the spot: one in a room must be inside it, or the flood would hold the room's
    // walls between it and every cell it is meant to reach.
    private void Flood(Vector3 spot, float radius)
    {
        GridArea circle = GridArea.Circle(spot, radius);
        if (!_floor.ResolveArea(circle, spot, PropRule.Careful, out _, out Vector3 start)) return;
        if (_room != null && !_room.Contains(start))
        {
            Debug.LogWarning($"A search of {_room.Name} at {spot} has no open ground in the room near the spot: the nearest, {start}, is outside it. The search has no ground to clear.", _room);
            return;
        }

        // The flood only asks about cells a walker can step to, so a refused one in another room is its doorway.
        SideDoors.Clear();
        bool Inside(Vector3 p)
        {
            if (InMainShape(p)) return true;
            Room side = _leafRoomAt(p);
            float distance = VelocityUtil.FlatDistance(p, _place);
            if (side != null && side != _room && distance <= _radius
                && (!SideDoors.TryGetValue(side, out Vector3 door) || distance < VelocityUtil.FlatDistance(door, _place)))
                SideDoors[side] = p;
            return false;
        }

        Kept.Clear();
        int stride = _floor.StrideFor(PointSpacing);
        if (!_floor.CollectGround(start, _floor.CellSize, Inside, PropRule.Careful, Reached)) return;
        TakeReached(stride);

        // Collected first, flooded after: one scratch flood at a time. Each side room is searched whole from its door.
        var sides = new List<KeyValuePair<Room, Vector3>>(SideDoors);
        SideDoors.Clear();
        foreach (KeyValuePair<Room, Vector3> side in sides)
        {
            if (!_floor.CollectGround(side.Value, _floor.CellSize, side.Key.Contains, PropRule.Careful, Reached))
            {
                Debug.LogWarning($"A search at {spot} met the doorway of {side.Key.Name} at {side.Value} but couldn't flood the room from there: it isn't searched.", side.Key);
                continue;
            }
            _rooms.Add(side.Key);
            TakeReached(stride);
        }

        // A small room whose open ground misses the points' lattice (a strip one cell wide) would be searched with
        // nothing in it to clear. Where the flood started stands in, so someone has to see into it.
        if (_ground.Count == 0 && _floor.WorldToCell(start, out Vector2Int keep) && Kept.Add(keep)) _ground.Add(start);
    }

    // The scratch flood's cells into the area: every one reached, and those on the lattice as points to clear.
    private void TakeReached(int stride)
    {
        foreach (Vector3 cellPoint in Reached)
        {
            if (_floor.WorldToCell(cellPoint, out Vector2Int cell)) _reached.Add(cell);
            Keep(cellPoint, stride);
        }
        Reached.Clear();
    }

    // A point to clear when its cell is on the points' lattice and not already kept.
    private void Keep(Vector3 cellPoint, int stride)
    {
        if (!_floor.WorldToCell(cellPoint, out Vector2Int cell)) return;
        if (cell.x % stride != 0 || cell.y % stride != 0) return;
        if (Kept.Add(cell)) _ground.Add(cellPoint);
    }

    /// <summary>The spot the search is built round.</summary>
    public Vector3 Place => _place;
    /// <summary>The circle's radius, Search Area Radius when it was flooded. Only bounds the search outside rooms.</summary>
    public float Radius => _radius;
    /// <summary>The room holding no rooms that the spot is in, or null outside rooms (the area is then a circle).</summary>
    public Room SpotRoom => _room;
    /// <summary>The floor the spot is on, or null when it is on no grid.</summary>
    public PathGrid Floor => _floor;

    /// <summary>
    /// Whether a point is on the area's floor, with the floor it is on (null for none) for the caller's message. False
    /// when either is on no grid: floors are independent, so a search never reaches another, and nothing off a grid can
    /// be walked to.
    /// </summary>
    public bool IsOnFloor(Vector3 point, out PathGrid floor)
    {
        floor = PathGrid.At(point);
        return floor != null && floor == _floor;
    }

    /// <summary>
    /// The rooms searched whole: the spot's own first when it is in one, then each side room whose doorway lies within the
    /// radius of the spot. Empty when the spot is outside rooms and no doorway is that near.
    /// </summary>
    public IReadOnlyList<Room> Rooms => _rooms;

    /// <summary>The points to clear, about a metre apart.</summary>
    public IReadOnlyList<Vector3> Ground => _ground;

    /// <summary>False on no grid, or with nothing open round the spot: the searchers have nothing to clear.</summary>
    public bool HasGround => _ground.Count > 0;

    /// <summary>
    /// Inside the spot's room, or, outside rooms, within the circle and in no room holding no rooms; or inside a side
    /// room searched whole; and on ground the flood reached, judged by the open cell nearest the point, as a walker standing
    /// there would snap. Floors are independent, so a point on another floor is never in the area, and with the spot on
    /// no grid nothing is. With no ground reached, nothing is either.
    /// </summary>
    public bool Contains(Vector3 point)
    {
        if (_floor == null || PathGrid.At(point) != _floor) return false;
        return (InMainShape(point) || SideRoomOf(point) != null) && WasReached(point);
    }

    // A point hugging a wall stands in a cell the margin blocks, so it is judged by the open cell it would snap to.
    private bool WasReached(Vector3 point) =>
        _floor.WorldToCell(point, out Vector2Int raw)
        && _floor.NearestWalkable(raw, PathGrid.SnapRadius, PropRule.Careful, out Vector2Int cell)
        && _reached.Contains(cell);

    /// <summary>Inside a room searched whole. False on open ground, off the area's floor, or on no grid.</summary>
    public bool InRoom(Vector3 point) => RoomOf(point) != null;

    /// <summary>The room searched whole that holds the point, or null (open ground, outside the area, or on no grid).</summary>
    public Room RoomOf(Vector3 point)
    {
        if (!Contains(point)) return null;
        if (_room != null && _room.Contains(point)) return _room;
        return SideRoomOf(point);
    }

    // The side room holding the point, or null. The spot's own room is first in the list and never a side room.
    private Room SideRoomOf(Vector3 point)
    {
        for (int i = _room != null ? 1 : 0; i < _rooms.Count; i++)
            if (_rooms[i].Contains(point)) return _rooms[i];
        return null;
    }
}
