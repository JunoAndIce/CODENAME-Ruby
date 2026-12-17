using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What one room search covers, built round one spot (spec 2026-12-16-searches-without-jobs, "What a room search
/// covers"). A spot in a room holding no rooms searches that room whole and nothing outside it. Anywhere else it
/// searches the ground within the radius, and the flood stops at the doorway of every room holding no rooms: walking
/// through one would send a corridor's searcher through every office along it. A room a wall splits in two is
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

        Func<Vector3, bool> inside = _room != null ? _room.Contains : p => circle.Contains(p) && _leafRoomAt(p) == null;
        if (!_floor.CollectGround(start, _floor.CellSize, inside, PropRule.Careful, Reached)) return;

        Kept.Clear();
        int stride = _floor.StrideFor(PointSpacing);
        foreach (Vector3 cellPoint in Reached)
        {
            if (_floor.WorldToCell(cellPoint, out Vector2Int cell)) _reached.Add(cell);
            Keep(cellPoint, stride);
        }

        // A small room whose open ground misses the points' lattice (a strip one cell wide) would be searched with
        // nothing in it to clear. Where the flood started stands in, so someone has to see into it.
        if (_ground.Count == 0 && _floor.WorldToCell(start, out Vector2Int keep) && Kept.Add(keep)) _ground.Add(start);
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

    /// <summary>The room searched whole, alone in the list, or none when the spot is outside every room holding no rooms.</summary>
    public IReadOnlyList<Room> Rooms => _rooms;

    /// <summary>The points to clear, about a metre apart.</summary>
    public IReadOnlyList<Vector3> Ground => _ground;

    /// <summary>False on no grid, or with nothing open round the spot: the searchers have nothing to clear.</summary>
    public bool HasGround => _ground.Count > 0;

    /// <summary>
    /// Inside the spot's room, or, outside rooms, within the circle and in no room holding no rooms, which the flood
    /// stopped at; and on ground the flood reached, judged by the open cell nearest the point, as a walker standing
    /// there would snap. Floors are independent, so a point on another floor is never in the area, and with the spot on
    /// no grid nothing is. With no ground reached, nothing is either.
    /// </summary>
    public bool Contains(Vector3 point)
    {
        if (_floor == null || PathGrid.At(point) != _floor) return false;
        bool inShape = _room != null
            ? _room.Contains(point)
            : VelocityUtil.FlatDistance(point, _place) <= _radius && _leafRoomAt(point) == null;
        return inShape && WasReached(point);
    }

    // A point hugging a wall stands in a cell the margin blocks, so it is judged by the open cell it would snap to.
    private bool WasReached(Vector3 point) =>
        _floor.WorldToCell(point, out Vector2Int raw)
        && _floor.NearestWalkable(raw, PathGrid.SnapRadius, PropRule.Careful, out Vector2Int cell)
        && _reached.Contains(cell);

    /// <summary>Inside the room searched whole. False outside rooms, off the area's floor, or on no grid.</summary>
    public bool InRoom(Vector3 point) => RoomOf(point) != null;

    /// <summary>The room searched whole when it holds the point, or null (open ground, outside the area, or on no grid).</summary>
    public Room RoomOf(Vector3 point) => _room != null && Contains(point) ? _room : null;
}
