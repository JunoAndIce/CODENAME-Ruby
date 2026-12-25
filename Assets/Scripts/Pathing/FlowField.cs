using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Dijkstra from one goal over a PathGrid under one PropRule, read by any number of walkers: each asks for the step from
/// where it stands. Routes pay the grid's step costs (wall penalty, skin, shove), but the flood is bounded by plain path
/// length, never the penalised cost, so wall costs can't shorten how far a chase reaches or drop a far doorway off it.
///
/// Floods are lazy. Flood plants the goal; each read settles cells, in cost order, until the cell it asks about is final,
/// and keeps the frontier for the next read. A settled cost is final and every cheaper cell is settled too, which is all a
/// descent reads, so answers are exactly a full flood's while the grid is unchanged since the flood. A read of a cell in
/// another connected area fails at once instead of running the frontier out.
///
/// With a target, the field follows it: it re-floods when the target changes cell or the rule's grid version changes, at
/// most every RefreshInterval, so a sprinting target or a shower of settling props can't flood every step.
/// </summary>
public class FlowField
{
    private const int LookAhead = 8;           // cells looked ahead along the descent for a straight shortcut
    private const float RefreshInterval = 0.2f;
    private const int TraceLimit = 1024;

    private readonly PathGrid _grid;
    private readonly PropRule _rule;
    private readonly Transform _target;
    private readonly int[] _cost;
    private readonly int[] _length;            // plain path length along the cheapest route found: what the bound limits
    private readonly int[] _stamp;             // a cost is this flood's only when its stamp is (it may still drop)
    private readonly int[] _settled;           // this flood's once the cost is final
    private readonly CellHeap _open = new();   // the frontier, kept between reads
    private readonly Vector3[] _stepPoints = new Vector3[LookAhead];
    private readonly Vector2Int[] _stepCells = new Vector2Int[LookAhead];
    private int _generation;
    private int _maxLength;
    private bool _flooded;
    private bool _hasGoal;
    private Vector2Int _goalCell;
    private Vector2Int _floodedFrom;
    private Vector3 _floodedGoal;
    private float _floodedMax;
    private bool _avoidWalls = true;
    private int _floodedVersion;
    private float _nextRefresh = float.NegativeInfinity;
    // Where the flood starts: the goal's cell, or for a sound on a body every cell round it. A read is answered only in a
    // connected area one of them stands in, so the list keeps one start per area.
    private readonly List<(int Cell, int Length)> _seeds = new();
    private readonly List<int> _startAreas = new();

    /// <summary>A field over the grid under the rule. With a target it floods toward it and follows it; without one it
    /// waits for Flood, and floods its goal again when the grid changes.</summary>
    public FlowField(PathGrid grid, PropRule rule, Transform target)
    {
        _grid = grid;
        _rule = rule;
        _target = target;
        int count = grid.CellCount;
        _cost = new int[count];
        _length = new int[count];
        _stamp = new int[count];
        _settled = new int[count];
    }

    /// <summary>Bumped by every flood: a holder of a shared field tells by it whether someone else flooded since.</summary>
    public int Generation => _generation;

    /// <summary>False when the last flood found no walkable ground near its goal, so it reaches nothing.</summary>
    public bool HasGoal => _hasGoal;

    /// <summary>The body a sound's flood got down off, when its source sat on or in one with no floor a snap away; null
    /// when it started on the floor.</summary>
    public Collider Carrier { get; private set; }

    /// <summary>
    /// Floods again if the target changed cell or the grid changed, on the same throttle as the route reads. The plain
    /// TryGetDistance never re-floods, so a caller that only measures asks for this first.
    /// </summary>
    public void Refresh(float now) => RefreshIfStale(now);

    /// <summary>
    /// Plants the goal, snapped to walkable ground nearby, bounded at maxDistance metres of plain path. The reads spread it.
    /// A goal with no walkable ground near it reaches nothing.
    /// </summary>
    public void Flood(Vector3 goal, float maxDistance) => Flood(goal, maxDistance, true);

    /// <summary>
    /// Flood, choosing whether routes keep off walls. Without, the field measures how far sound travels, which hearing and
    /// speech need so a corridor never sounds farther than it is; it is never followed as a route. Such a field's source,
    /// on or in a body with no floor a snap away (the whip landing on a crate's node, a crate dropped on another), starts
    /// from every walkable cell round the body at the length of the way down to it (`PathGrid.GroundRound`), so it is
    /// heard all round and the way down comes off its range. A route has one goal to stop at, so a route's goal never does.
    /// </summary>
    public void Flood(Vector3 goal, float maxDistance, bool avoidWalls)
    {
        _avoidWalls = avoidWalls;
        _flooded = true;
        _floodedGoal = goal;
        _floodedMax = maxDistance;
        _floodedVersion = _grid.VersionFor(_rule);
        _generation++;   // invalidates every cost from the last flood without clearing the arrays
        _open.Clear();

        _startAreas.Clear();
        Carrier = null;
        _maxLength = Mathf.RoundToInt(maxDistance / _grid.CellSize * PathGrid.StraightCost);
        _grid.WorldToCell(goal, out _floodedFrom);
        _hasGoal = _grid.NearestWalkable(_floodedFrom, PathGrid.SnapRadius, _rule, out _goalCell);
        if (_hasGoal)
        {
            Plant(_grid.Index(_goalCell), 0);
            return;
        }
        if (avoidWalls || !_grid.GroundRound(goal, _maxLength, _rule, _seeds, out Collider carrier)) return;

        _hasGoal = true;
        Carrier = carrier;
        int nearest = int.MaxValue;
        foreach ((int cell, int length) in _seeds)
        {
            Plant(cell, length);
            if (length >= nearest) continue;
            nearest = length;
            _goalCell = _grid.CellOf(cell);
        }
    }

    // One start, `length` already behind it, and the first in its connected area to count for the area check.
    private void Plant(int cell, int length)
    {
        SetCost(cell, length);
        _length[cell] = length;
        _open.Push(cell, length);
        foreach (int start in _startAreas)
            if (_grid.SameArea(start, cell, _rule)) return;
        _startAreas.Add(cell);
    }

    /// <summary>True when the position stands in the goal's cell: as close as the grid can bring it.</summary>
    public bool IsAtGoal(Vector3 position, float now)
    {
        RefreshIfStale(now);
        return _hasGoal && _grid.WorldToCell(position, out Vector2Int cell) && cell == _goalCell;
    }

    /// <summary>
    /// Where a walker at `from` should steer next. It follows the field downhill, then looks up to LookAhead cells along
    /// the descent and aims at the furthest in line of sight, so walkers go in straight lines instead of an eight-way
    /// staircase. The line keeps the lowest clearance the descent had, so where it had room the shortcut keeps the margin,
    /// and through a narrow gap only what the gap allows. The aimed-at point is then checked against real shapes, stepping
    /// back along the accepted points while it fails; the first step is always taken, as the walker itself may stand in a
    /// blocked cell. False when `from` is off the field: walled off, or past the bound. atGoal is true when the step is
    /// the goal cell: the descent ends there and the point stops rolling ahead, so the walker must treat it as a point to
    /// reach or a fast one could orbit it.
    /// </summary>
    public bool TryGetStep(Vector3 from, float now, out Vector3 steer, out bool atGoal)
    {
        RefreshIfStale(now);
        steer = from;
        atGoal = false;
        if (!TryGetStartCell(from, out Vector2Int cell)) return false;

        steer = _grid.StandPoint(cell, _rule);
        int lowest = int.MaxValue;
        int accepted = 0;
        Vector2Int walked = cell;
        for (int i = 0; i < LookAhead && Descend(walked, out Vector2Int next); i++)
        {
            Vector3 point = _grid.StandPoint(next, _rule);
            lowest = Mathf.Min(lowest, _grid.Clearance(next, _rule));
            if (i > 0 && !_grid.HasLineOfSight(from, point, Mathf.Min(_grid.MarginCells + 1, lowest), _rule)) break;
            _stepPoints[accepted] = point;
            _stepCells[accepted] = next;
            accepted++;
            walked = next;
        }

        // One cast while it holds, not one per candidate.
        while (accepted > 1 && !_grid.HasClearShape(from, _stepPoints[accepted - 1], _rule)) accepted--;
        if (accepted > 0)
        {
            steer = _stepPoints[accepted - 1];
            cell = _stepCells[accepted - 1];
        }
        atGoal = cell == _goalCell;
        return true;
    }

    /// <summary>
    /// The whole downhill route from `from` to the goal, into a list it clears first: `from`, then the stand point of each
    /// cell down to the goal's. For drawing, and for a point part way along the way.
    /// </summary>
    public void Trace(Vector3 from, List<Vector3> points)
    {
        points.Clear();
        points.Add(from);
        if (!TryGetStartCell(from, out Vector2Int cell)) return;
        for (int i = 0; i < TraceLimit && Descend(cell, out cell); i++)
            points.Add(_grid.StandPoint(cell, _rule));
    }

    /// <summary>
    /// The plain path length (m) from `from` to the goal along the cheapest route: how far a walker still has to go, which
    /// a detour round a wall doesn't hide the way a straight-line distance would. False when `from` is off the field.
    /// </summary>
    public bool TryGetDistance(Vector3 from, float now, out float metres)
    {
        RefreshIfStale(now);
        return TryGetDistance(from, out metres);
    }

    /// <summary>
    /// TryGetDistance on the last flood as it stands, never flooding again: for a field flooded just now to measure many
    /// points from one place (hearing, speech, cover).
    /// </summary>
    public bool TryGetDistance(Vector3 from, out float metres)
    {
        metres = 0f;
        if (!TryGetStartCell(from, out Vector2Int cell)) return false;
        metres = MetresOf(_grid.Index(cell));
        return true;
    }

    /// <summary>
    /// Spreads the whole bounded flood and lists the stand point of every cell it reached, into a list it clears first.
    /// It walks every cell of the grid, so callers ask once per flood, never per step.
    /// </summary>
    public void CollectReached(List<Vector3> points)
    {
        points.Clear();
        if (!_hasGoal) return;
        Spread(-1);
        for (int i = 0; i < _settled.Length; i++)
            if (_settled[i] == _generation) points.Add(_grid.StandPoint(_grid.CellOf(i), _rule));
    }

    /// <summary>CollectReached, with each point's plain path metres from the goal in `metres`, which it clears too.</summary>
    public void CollectReached(List<Vector3> points, List<float> metres)
    {
        metres.Clear();
        CollectReached(points);
        if (points.Count == 0) return;
        for (int i = 0; i < _settled.Length; i++)
            if (_settled[i] == _generation) metres.Add(MetresOf(i));
    }

    private float MetresOf(int index) => _length[index] / (float)PathGrid.StraightCost * _grid.CellSize;

    private void RefreshIfStale(float now)
    {
        if (_target == null)
        {
            // A planted goal stays put, but the floor under the route can change: a crate shutting the doorway.
            if (!_flooded || _floodedVersion == _grid.VersionFor(_rule) || now < _nextRefresh) return;
            _nextRefresh = now + RefreshInterval;
            Flood(_floodedGoal, _floodedMax, _avoidWalls);
            return;
        }
        if (!_flooded)
        {
            Flood(_target.position, _grid.MaxFlowDistance);
            return;
        }
        bool targetMoved = _grid.WorldToCell(_target.position, out Vector2Int cell) && cell != _floodedFrom;
        bool gridChanged = _floodedVersion != _grid.VersionFor(_rule);
        if ((!targetMoved && !gridChanged) || now < _nextRefresh) return;

        _nextRefresh = now + RefreshInterval;
        Flood(_target.position, _floodedMax);
    }

    // The walker's cell, snapped to walkable ground as a goal is, and settled. False when off the field.
    private bool TryGetStartCell(Vector3 from, out Vector2Int cell)
    {
        cell = default;
        if (!_hasGoal || !_grid.WorldToCell(from, out Vector2Int raw)) return false;
        return _grid.NearestWalkable(raw, PathGrid.SnapRadius, _rule, out cell) && Settle(_grid.Index(cell));
    }

    // Spreads the flood until `index` is settled or the frontier runs out. A grid change between reads is read by the
    // cells settled after it, as a full flood would read it at its next refresh.
    private bool Settle(int index)
    {
        if (_settled[index] == _generation) return true;
        // Walled off from the goal: no flood reaches it. Only while the grid is as it was at the flood, or a crate landing
        // on the goal before the throttled re-flood would turn away a reader the flood still reaches.
        if (_floodedVersion == _grid.VersionFor(_rule) && !InStartArea(index)) return false;
        Spread(index);
        return _settled[index] == _generation;
    }

    // Settles cells in cost order until `until` is settled or the frontier runs out; -1 runs it out.
    private void Spread(int until)
    {
        PropLayer layer = _grid.Layer(_rule);
        byte[] moves = layer.Moves;
        int[] stepCosts = layer.StepCosts;
        int[] offsets = _grid.StepOffsets;
        while (_open.TryPop(out int current, out int cost))
        {
            if (_settled[current] == _generation || cost > _cost[current]) continue;   // stale or already final
            _settled[current] = _generation;

            int legal = moves[current];
            int length = _length[current];
            for (int k = 0; k < 8; k++)
            {
                if ((legal & (1 << k)) == 0) continue;
                int next = current + offsets[k];
                int step = k < 4 ? PathGrid.StraightCost : PathGrid.DiagonalCost;   // Steps: straights first
                int nextLength = length + step;
                int nextCost = cost + step + (_avoidWalls ? stepCosts[next] : 0);
                if (nextLength > _maxLength || (_stamp[next] == _generation && _cost[next] <= nextCost)) continue;
                SetCost(next, nextCost);
                _length[next] = nextLength;
                _open.Push(next, nextCost);
            }
            if (current == until) return;
        }
    }

    // Steepest descent: the settled neighbour it can step to with the lowest cost, if it beats this cell's.
    private bool Descend(Vector2Int cell, out Vector2Int next)
    {
        next = cell;
        int from = _grid.Index(cell);
        int best = _cost[from];
        int legal = _grid.Layer(_rule).Moves[from];
        int[] offsets = _grid.StepOffsets;
        for (int k = 0; k < 8; k++)
        {
            if ((legal & (1 << k)) == 0) continue;
            int index = from + offsets[k];
            if (_settled[index] != _generation || _cost[index] >= best) continue;
            best = _cost[index];
            next = cell + PathGrid.Steps[k];
        }
        return next != cell;
    }

    private bool InStartArea(int index)
    {
        foreach (int start in _startAreas)
            if (_grid.SameArea(index, start, _rule)) return true;
        return false;
    }

    private void SetCost(int index, int cost)
    {
        _cost[index] = cost;
        _stamp[index] = _generation;
    }
}
