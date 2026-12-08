using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What a step of walking came to. Blocked: no progress along the route for the agent's Stuck Time (someone in the way, a
/// prop that won't give); what that means is the caller's to decide.
/// </summary>
public enum NavResult { Moving, Arrived, Unreachable, Blocked }

/// <summary>What FindGroundNear found for a point: nothing, the point itself, one of the caller's preferred spots, or the
/// nearest reachable ground, which can lie past a wall from the point.</summary>
public enum GroundFound { None, Point, Preferred, Nearest }

/// <summary>
/// Walks an IPathAgent over the PathGrid it stands on: it plans, the agent steers. A chase follows the floor's shared
/// field toward the target (PathGrid.FieldToward); a walk to a point follows a field of the navigator's own. Either takes
/// a straight line instead when one is clear in cells and in shape. There are no silent fallbacks: a walk it can't make
/// stops the agent and warns why, once per distinct reason in an episode of failing (reasons taking turns, as sight
/// flickers between a chase and a walk, still warn once each), and any step taken ends that episode, so the next failure
/// warns again.
/// </summary>
public class GridNavigator
{
    private const float ArriveDistance = 0.5f;
    // The shape check of a clear line is cached this long while neither end moves more than ShapeShift: a chase asks
    // every physics step, and a cast per step per chaser buys nothing while nothing has moved.
    private const float ShapeInterval = 0.2f;
    private const float ShapeShift = 0.25f;
    private const float Progress = 0.1f;           // metres of route a walk must gain within Stuck Time, or it is blocked
    private const float NearestGroundReach = 5f;   // how far from an unreachable goal to look for ground to walk to instead
    private const float ApproachSameSpot = 0.5f;   // an approach spot this near the goal is the goal: nothing to warn about
    private const float ApproachReach = 1.5f;      // two sent to one spot block each other: close enough counts

    // What the last move followed, for the debug line.
    private enum Followed { Nothing, Line, Field }

    private readonly IPathAgent _agent;
    private readonly List<Vector3> _trace = new();
    private readonly HashSet<string> _warned = new();
    private Followed _followed;
    private Vector3 _lineEnd;
    private FlowField _field;

    // The walk to a point: a field of its own, flooded again when the point moves cell, the floor or rule changes, or the
    // walk resumes after a gap (a pause, a chase, a throw), since the agent is no longer where it left off.
    // One per rule, kept: calm walks and hunts take turns, and a new field is four arrays the size of the grid.
    private readonly FlowField[] _walkFields = new FlowField[2];
    private PathGrid _walkGrid;
    private FlowField _walkField;
    private PropRule _walkRule;
    private Vector2Int _walkCell;
    private float _lastWalk = float.NegativeInfinity;
    private float _bestRemaining;
    private float _progressAt;

    private bool _shapeOk;
    private float _shapeUntil = float.NegativeInfinity;
    private Vector3 _shapeFrom;
    private Vector3 _shapeTo;
    private PropRule _shapeRule;

    // A chase's approach: the ground nearest a goal with no path, found again when the goal changes cell.
    private bool _approachFound;
    private Vector2Int _approachGoalCell = new(int.MinValue, int.MinValue);
    private Vector3 _approachSpot;
    private bool _approachWarned;
    private bool _approached;   // this step's chase went to its approach

    public GridNavigator(IPathAgent agent) => _agent = agent;

    /// <summary>Why the last move came back Unreachable or Blocked, or a decision false: for the caller's log.</summary>
    public string FailureReason { get; private set; }

    /// <summary>The route being followed, from the agent, for debug drawing only (allocates). Null when standing.</summary>
    public Vector3[] Corners
    {
        get
        {
            Vector3 from = _agent.Body.position;
            switch (_followed)
            {
                case Followed.Line:
                    return new[] { from, _lineEnd };
                case Followed.Field:
                    _field.Trace(from, _trace);
                    return _trace.ToArray();
                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// One physics step of chasing a moving target along its floor's shared field, at `speed`, at time `now`. Arrived (and
    /// stopped) within ArriveDistance or in the goal cell; Unreachable (stopped, warned) when the agent or target is on no
    /// grid, on different floors, or no step leads there.
    /// </summary>
    public NavResult ChaseTo(Transform target, float speed, float now) => ChaseTo(target, speed, now, false);

    /// <summary>ChaseTo; with getClose, a target with no path to it is approached instead (see Approach).</summary>
    public NavResult ChaseTo(Transform target, float speed, float now, bool getClose)
    {
        Vector3 position = _agent.Body.position;
        PathGrid grid = PathGrid.At(position);
        // No position in the text: a shoved body's position changes every step, and each new text would warn again.
        if (grid == null) return Fail("is not on any PathGrid: standing still.");

        PathGrid targetGrid = PathGrid.At(target.position);
        if (targetGrid != grid)
            return Fail($"{target.name} is on another floor ({PathGrid.NameOf(targetGrid)}), not this one ({grid.name}): standing still.");

        _approached = false;
        NavResult result = Follow(grid, grid.FieldToward(target, _agent.PropRule), target.position, target.name, speed, now, getClose);
        // A chase that found its way again forgets the approach, so a later one looks afresh and warns again. Only here:
        // the approach's own walk follows too, and forgetting there would warn every step.
        if (!_approached)
        {
            _approachWarned = false;
            _approachGoalCell = new Vector2Int(int.MinValue, int.MinValue);
        }
        return result;
    }

    /// <summary>
    /// One physics step of walking to a fixed point at `speed`, at time `now`, on the navigator's own field. Arrived (and
    /// stopped) within ArriveDistance or in the goal cell; Unreachable (stopped, warned) off the grid, on another floor, or
    /// with no step there; Blocked when the route left to walk hasn't shrunk by Progress within the agent's Stuck Time.
    /// </summary>
    public NavResult WalkTo(Vector3 point, float speed, float now)
    {
        PropRule rule = _agent.PropRule;
        Vector3 position = _agent.Body.position;
        PathGrid grid = PathGrid.At(position);
        if (grid == null) return Fail("is not on any PathGrid: standing still.");

        // No point in the text: a point that creeps (a guess, a last sighting) would make each failure a new warning.
        PathGrid pointGrid = PathGrid.At(point);
        if (pointGrid != grid)
            return Fail($"the point it walks to is on another floor ({PathGrid.NameOf(pointGrid)}), not this one ({grid.name}): standing still.");

        bool resumed = now - _lastWalk > Time.fixedDeltaTime * 1.5f;
        _lastWalk = now;
        grid.WorldToCell(point, out Vector2Int cell);
        if (grid != _walkGrid)
        {
            _walkFields[0] = _walkFields[1] = null;
            _walkField = null;
            _walkGrid = grid;
        }
        if (_walkField == null || rule != _walkRule)
        {
            int slot = rule == PropRule.Forceful ? 1 : 0;
            _walkField = _walkFields[slot] ??= new FlowField(grid, rule, null);
            _walkRule = rule;
            resumed = true;
        }
        if (resumed || cell != _walkCell)
        {
            _walkField.Flood(point, grid.MaxFlowDistance);
            _walkCell = cell;
            _bestRemaining = float.PositiveInfinity;
            _progressAt = now;
        }

        NavResult result = Follow(grid, _walkField, point, "the point it walks to", speed, now, false);
        if (result != NavResult.Moving) return result;

        if (!_walkField.TryGetDistance(_agent.Body.position, now, out float remaining))
            remaining = VelocityUtil.FlatDistance(_agent.Body.position, point);
        if (remaining < _bestRemaining - Progress)
        {
            _bestRemaining = remaining;
            _progressAt = now;
        }
        else if (now - _progressAt >= _agent.StuckTime)
        {
            FailureReason = $"blocked: no progress for {_agent.StuckTime:0.#}s, {remaining:0.0}m short";
            return NavResult.Blocked;
        }
        return NavResult.Moving;
    }

    /// <summary>
    /// A walk to the area's centre, except that blocked anywhere inside the area counts as arrived (and stops): the area
    /// exists so a centre someone else stands on can't stall the walk.
    /// </summary>
    public NavResult WalkToArea(GridArea area, float speed, float now)
    {
        NavResult result = WalkTo(area.Centre, speed, now);
        if (result != NavResult.Blocked || !area.Contains(_agent.Body.position)) return result;
        _followed = Followed.Nothing;
        _agent.Stop();
        return NavResult.Arrived;
    }

    /// <summary>
    /// The ground nearest `point`, within NearestGroundReach, that the agent can reach: where to walk when the point itself
    /// has no way in. False when there is none.
    /// </summary>
    public bool TryNearestReachable(Vector3 point, out Vector3 spot)
    {
        spot = point;
        PathGrid grid = PathGrid.At(_agent.Body.position);
        return grid != null && grid.NearestReachable(_agent.Body.position, point, NearestGroundReach, _agent.PropRule, out spot);
    }

    /// <summary>
    /// Ground the agent can reach for a point, best first: the point itself; else, of `preferred` (ground the caller trusts
    /// to be on the point's side, such as cells a flood from the point reached), the reachable one nearest the point; else
    /// the reachable ground nearest it within NearestGroundReach as the crow flies, which can lie past a wall from the
    /// point, so the caller should check that one. None off the grid or with nothing in reach. A decision, not a step.
    /// </summary>
    public GroundFound FindGroundNear(Vector3 point, IReadOnlyList<Vector3> preferred, out Vector3 spot)
    {
        spot = point;
        PropRule rule = _agent.PropRule;
        Vector3 position = _agent.Body.position;
        PathGrid grid = PathGrid.At(position);
        if (grid == null) return GroundFound.None;
        if (grid.Reaches(position, point, rule)) return GroundFound.Point;

        bool found = false;
        float best = float.MaxValue;
        if (preferred != null)
        {
            for (int i = 0; i < preferred.Count; i++)
            {
                Vector3 candidate = preferred[i];
                float distance = VelocityUtil.FlatDistance(candidate, point);
                if (distance >= best || !grid.Reaches(position, candidate, rule)) continue;
                best = distance;
                spot = candidate;
                found = true;
            }
        }
        if (found) return GroundFound.Preferred;
        return grid.NearestReachable(position, point, NearestGroundReach, rule, out spot) ? GroundFound.Nearest : GroundFound.None;
    }

    /// <summary>
    /// A random stand point in an area for the agent to wander to, at least minDistance from where it stands (see
    /// PathGrid.RandomSpotInArea). Careful whatever the agent's rule: it is ground to stand on, never inside a crate.
    /// False, with FailureReason, when there is none.
    /// </summary>
    public bool PickSpotInArea(GridArea area, float minDistance, out Vector3 spot)
    {
        spot = area.Centre;
        PathGrid grid = PathGrid.At(area.Centre);
        if (grid == null)
        {
            FailureReason = "the area is not on any PathGrid";
            return false;
        }
        if (grid.RandomSpotInArea(area, _agent.Body.position, minDistance, PropRule.Careful, out spot)) return true;
        FailureReason = $"no walkable ground in the area {minDistance:0.#}m or more from where it stands";
        return false;
    }

    /// <summary>
    /// For giving ground: of the spots `step` metres away in the grid's eight directions, the one with a clear line from
    /// the agent that is farthest from awayFrom. False when none gets farther than where the agent stands: cornered.
    /// </summary>
    public bool TryFindSpotAway(Vector3 awayFrom, float step, out Vector3 spot)
    {
        Vector3 position = _agent.Body.position;
        spot = position;
        PathGrid grid = PathGrid.At(position);
        if (grid == null) return false;

        float farthest = VelocityUtil.FlatDistance(position, awayFrom);
        bool found = false;
        foreach (Vector2Int direction in PathGrid.Steps)
        {
            Vector3 candidate = position + new Vector3(direction.x, 0f, direction.y).normalized * step;
            if (!grid.HasLineOfSight(position, candidate, 1, _agent.PropRule)) continue;
            float distance = VelocityUtil.FlatDistance(candidate, awayFrom);
            if (distance <= farthest) continue;
            farthest = distance;
            spot = candidate;
            found = true;
        }
        return found;
    }

    // The line-then-field steering a chase and a walk share, toward `goal` on `field`.
    private NavResult Follow(PathGrid grid, FlowField field, Vector3 goal, string goalName, float speed, float now, bool getClose)
    {
        PropRule rule = _agent.PropRule;
        Vector3 position = _agent.Body.position;
        float distance = VelocityUtil.FlatDistance(position, goal);
        if (distance <= ArriveDistance || field.IsAtGoal(position, now))
        {
            _followed = Followed.Nothing;
            _warned.Clear();
            _agent.Stop();
            return NavResult.Arrived;
        }

        // The straight segment is the shortest path: its cells first, then its real shape.
        if (grid.HasClearLine(position, goal, rule) && ClearShape(grid, position, goal, rule, now))
        {
            _lineEnd = goal;
            Steer(Followed.Line, goal, speed, true, distance);
            return NavResult.Moving;
        }

        if (!field.TryGetStep(position, now, out Vector3 steer, out bool atGoal))
        {
            if (getClose) return Approach(grid, goal, goalName, speed, now);
            return Fail($"no path to {goalName} on {grid.name} (walled off, or past Max Flow Distance): standing still.");
        }

        _field = field;
        Steer(Followed.Field, steer, speed, atGoal, atGoal ? distance : float.PositiveInfinity);
        return NavResult.Moving;
    }

    // A rule and not a silent fallback, so it warns: a hunter with no path to a target walks to the ground they can reach
    // nearest it. A body can stand where the grid has no way in (tight behind a crate), and standing still until their
    // timer ran out lost her while she hadn't moved. Only for a hunt: a walk to a post still stops and says so.
    private NavResult Approach(PathGrid grid, Vector3 goal, string goalName, float speed, float now)
    {
        _approached = true;
        grid.WorldToCell(goal, out Vector2Int goalCell);
        if (goalCell != _approachGoalCell)
        {
            _approachGoalCell = goalCell;
            _approachFound = TryNearestReachable(goal, out _approachSpot);
        }
        if (!_approachFound)
            return Fail($"no path to {goalName} on {grid.name}, and no ground it can reach within {NearestGroundReach:0.#} m of it: standing still.");

        bool sameSpot = VelocityUtil.FlatDistance(goal, _approachSpot) < ApproachSameSpot
            || (grid.WorldToCell(_approachSpot, out Vector2Int spotCell) && spotCell == goalCell);
        if (!_approachWarned && !sameSpot)
        {
            Debug.LogWarning($"{_agent.Body.name}: no path to {goalName} on {grid.name} (too tight for the grid, or walled off), so it goes as near as it can get, {VelocityUtil.FlatDistance(goal, _approachSpot):0.#} m from it.", _agent.Body);
            _approachWarned = true;
        }

        NavResult result = WalkToArea(GridArea.Circle(_approachSpot, ApproachReach), speed, now);
        // Blocked is someone standing in the way: the walk has already steered, and stopping would freeze them after the
        // blocker moved. The hunt's own timers bound it. Unreachable has already warned and stopped.
        return result == NavResult.Blocked ? NavResult.Moving : result;
    }

    private bool ClearShape(PathGrid grid, Vector3 from, Vector3 to, PropRule rule, float now)
    {
        bool fresh = now < _shapeUntil && rule == _shapeRule
            && VelocityUtil.FlatDistance(from, _shapeFrom) < ShapeShift && VelocityUtil.FlatDistance(to, _shapeTo) < ShapeShift;
        if (fresh) return _shapeOk;

        _shapeOk = grid.HasClearShape(from, to, rule);
        _shapeUntil = now + ShapeInterval;
        _shapeFrom = from;
        _shapeTo = to;
        _shapeRule = rule;
        return _shapeOk;
    }

    private void Steer(Followed followed, Vector3 target, float speed, bool mustReach, float stopIn)
    {
        _followed = followed;
        _warned.Clear();
        _agent.MoveToward(target, speed, mustReach, stopIn);
    }

    // Stops the agent and warns, once per distinct reason in this episode, not once per physics step.
    private NavResult Fail(string why)
    {
        _followed = Followed.Nothing;
        _agent.Stop();
        FailureReason = why;
        if (_warned.Add(why)) Debug.LogWarning($"{_agent.Body.name}: {why}", _agent.Body);
        return NavResult.Unreachable;
    }
}
