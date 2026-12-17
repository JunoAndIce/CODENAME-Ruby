using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What a Search's team hasn't looked at yet: the points of its area (SearchArea), about a metre apart.
/// Any member seeing a point clears it for all of them, and each heads for the nearest point nobody else
/// has claimed, so they spread out and go round behind things instead of pacing random spots. A point
/// nobody can clear (no path there, or reached without being seen) is dropped with a warning, because the
/// search only ends once every point is gone and one held for good would keep the team there for good. A
/// blocked walk only defers its point, until it has been blocked MaxBlocks times.
/// Held by the job (GroupJob.Coverage), because the whole team shares it, and built the first time
/// someone asks. The area has already flooded, so building this only copies its points, and when the area
/// grows afterwards its new points are copied in (AddGround). A plain class
/// that reads nothing but what it's given.
/// </summary>
public class SearchCoverage
{
    private const int MaxRaysPerLook = 32;      // sight rays one member may spend per scan, so a big open room can't spike a frame
    private const float ClaimSpacing = 2f;      // two members don't head for points this close together
    private const int RecheckTries = 6;         // random points a re-check draws, keeping the farthest that qualifies
    private const float MinRecheckDistance = 1f; // a re-check never picks a spot this near them, so a tiny area can't have them re-picking where they stand every step
    private const int MaxBlocks = 3;            // walks to one point blocked this many times in all, by anyone, and it is dropped

    private readonly SearchArea _area;
    private readonly List<Vector3> _unseen = new();
    private readonly Dictionary<EnemyController, Vector3> _claims = new();
    // Times a walk to each unseen point has been blocked. Points come from one list and are compared exactly.
    private readonly Dictionary<Vector3, int> _blocks = new();
    // The point each member was last blocked on, kept for their next pick only: handed straight back to them, the
    // obstacle that blocked them is still there, and a run of instant blocks would drop it after one real one.
    private readonly Dictionary<EnemyController, Vector3> _lastBlocked = new();
    // The marked room of each member's last claim, so they finish it before the nearest point elsewhere draws them out.
    private readonly Dictionary<EnemyController, Room> _clearing = new();
    private float _span;
    private readonly HashSet<EnemyController> _warnedNoGrid = new();
    private int _nextToTest;

    /// <summary>
    /// Time.time when this was built (when the first member reached the search's source, or they began looking
    /// again after a gunshot), when the area last grew into it (AddGround), or when the first member reached a
    /// source a serious thing moved the job to (RestartMinimum). Search Minimum Time counts from
    /// here, so new ground gets the minimum's look too (spec: "Search Minimum Time starts over from when they
    /// are added").
    /// </summary>
    public float StartedAt { get; private set; } = Time.time;

    /// <summary>Everything in the area. With no ground there it warns, and the team looks about for Search Minimum Time and then stands down.</summary>
    public SearchCoverage(SearchArea area, Object context)
    {
        _area = area;
        if (!area.HasGround)
        {
            Debug.LogWarning($"A search at {area.Place} has no ground to clear (on no PathGrid, or nothing open within {area.Radius:0.#} m): its team looks about where they are for Search Minimum Time and then stand down.", context);
            return;
        }

        _unseen.AddRange(area.Ground);
        _span = SpanOf(area.Ground);
    }

    /// <summary>
    /// The area has grown (GroupJob.GrowAt, or a merge keeping both areas): its new points join what is left
    /// to clear, and Search Minimum Time starts over, so the search runs on until they are seen and the new
    /// ground gets its look. A point already unseen isn't added twice. Nothing new to clear restarts nothing.
    /// The points must be the area's own (they are added to it first); this only copies them.
    /// </summary>
    public void AddGround(IReadOnlyList<Vector3> points)
    {
        int before = _unseen.Count;
        for (int i = 0; i < points.Count; i++)
            if (!_unseen.Contains(points[i])) _unseen.Add(points[i]);
        if (_unseen.Count == before) return;

        StartedAt = Time.time;
        _span = SpanOf(_area.Ground);
    }

    /// <summary>
    /// Search Minimum Time starts over from now, with nothing seen thrown away: the first member has reached a
    /// new source a serious thing moved the job to (GroupJob.NoteArrived), and spreading out from it gets the
    /// minimum's look as any source does. Without it a team whose area was all seen finished the moment the
    /// first of them reached the body they had been called to.
    /// </summary>
    public void RestartMinimum() => StartedAt = Time.time;

    /// <summary>
    /// Every point of the area is unseen again: a gunshot in it while it is searched means anywhere already looked at
    /// may hide the shooter now (RoomSearch.TryLookAgain). What blocked a walk is forgotten with it, since the ground
    /// is looked at afresh, and the scan starts from the first point. Claims stand, so nobody's walk changes under them.
    /// </summary>
    public void LookAgain()
    {
        _unseen.Clear();
        _unseen.AddRange(_area.Ground);
        _blocks.Clear();
        _lastBlocked.Clear();
        _nextToTest = 0;
    }

    // How far across the area is, for spreading re-checks out: the longer side of its points' bounds.
    private static float SpanOf(IReadOnlyList<Vector3> ground)
    {
        if (ground.Count == 0) return 0f;
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < ground.Count; i++)
        {
            Vector3 point = ground[i];
            minX = Mathf.Min(minX, point.x);
            maxX = Mathf.Max(maxX, point.x);
            minZ = Mathf.Min(minZ, point.z);
            maxZ = Mathf.Max(maxZ, point.z);
        }
        return Mathf.Max(maxX - minX, maxZ - minZ);
    }

    /// <summary>The area this covers.</summary>
    public SearchArea Area => _area;

    /// <summary>False when the area has nothing to clear: the search then only waits out its minimum.</summary>
    public bool HasGround => _area.HasGround;

    /// <summary>The team has looked at all of it, or dropped what it couldn't. False for an area with no ground, which has nothing to finish.</summary>
    public bool AllSeen => HasGround && _unseen.Count == 0;

    /// <summary>The points left, for the debug gizmo.</summary>
    public IReadOnlyList<Vector3> Unseen => _unseen;

    public bool IsUnseen(Vector3 point) => _unseen.Contains(point);

    /// <summary>
    /// Clears what they can see from here. Through their own view and a clear line, the same test as for Ruby,
    /// so a point cleared is a place she couldn't have stood unseen. It tests on from where the last look
    /// stopped, so the rays a scan can't afford are spent on the next one.
    /// </summary>
    public void Look(EnemyController who)
    {
        int rays = 0;
        for (int tested = _unseen.Count; tested > 0 && rays < MaxRaysPerLook; tested--)
        {
            if (_nextToTest >= _unseen.Count) _nextToTest = 0;
            Vector3 point = _unseen[_nextToTest];
            // The view with the close circle, not the cone alone (spec 2026-11-19-sight-through-the-cone): ground
            // right beside their path is passed by, not noticed, and cone-only had searchers stop and turn
            // to clear spots a step away.
            if (!who.Vision.InView(point))
            {
                _nextToTest++;
                continue;
            }

            rays++;
            if (who.CanSeeSpot(point))
            {
                _unseen.RemoveAt(_nextToTest);
                _blocks.Remove(point);
            }
            else _nextToTest++;
        }
    }

    /// <summary>One point, looked at now by the same test as Look: true, and cleared, when they see it. For the spot they have just walked to, which a scan's round may not reach before they move on.</summary>
    public bool TrySee(EnemyController who, Vector3 point)
    {
        if (!_unseen.Contains(point) || !who.Vision.InView(point) || !who.CanSeeSpot(point)) return false;
        _unseen.Remove(point);
        _blocks.Remove(point);
        return true;
    }

    /// <summary>
    /// Gives them the nearest unseen point nobody else is heading for, among those blocked the fewest times, so
    /// after a blocked walk they move on to others and come back to it only when nothing less blocked is free.
    /// Nearest by their walk, not the crow (spec 2026-11-20-covering-the-ways-out): a point through a wall used to
    /// win, and they walked round the wall to it past the easy one beside them. A point their walk doesn't reach is
    /// still a candidate, after every point it does: skipped, one nobody could reach would never be claimed, so never
    /// dropped, and the search would never end. Its own walk clears, defers or drops it, and the pick says so.
    /// While the marked room they are clearing still has a free point, only its points are ranked.
    /// False when there is none free: the rest are claimed, or close to a claim, and they re-check
    /// (TryClaimRecheck) or wait for someone else to finish.
    /// With `onward` (the flat way on, for the first claim of a search started where they stand after a lost fight), only
    /// points onward of them count first (LiesOnward); with none, the nearest anywhere, which it says.
    /// </summary>
    public bool TryClaimNearest(EnemyController who, out Vector3 point, Vector3? onward = null)
    {
        // Their last claim is finished with now. Left in place, it would keep the others away from there for good.
        _claims.Remove(who);
        Vector3 from = who.transform.position;
        FlowField walk = FloodWalk(who, from, out float bound);
        bool avoid = _lastBlocked.TryGetValue(who, out Vector3 justBlocked);
        _lastBlocked.Remove(who);

        // A room is finished before they leave it. Nearest alone walked them out mid-room: a point is usually
        // cleared from afar, so they pick again from wherever they stand, and from near the door the nearest
        // unseen point was often the corridor's, while the room's far corners waited for the walk back.
        // The room is that of their last claim, so a walk ending in the doorway still counts as inside it,
        // or else the one they stand in. Nothing free in it (all seen, or claimed by teammates): the nearest anywhere.
        Room room = null;
        if (_clearing.TryGetValue(who, out Room last) && HasFreeIn(who, last)) room = last;
        else
        {
            Room here = _area.RoomOf(from);
            if (here != null && HasFreeIn(who, here)) room = here;
        }

        bool found = false;
        bool nearestReached = false;
        bool justBlockedFree = false;
        point = default;
        if (onward.HasValue)
        {
            found = Pick(who, from, walk, bound, room, avoid, justBlocked, onward, out point, out nearestReached, out justBlockedFree);
            if (!found && room != null)
                found = Pick(who, from, walk, bound, null, avoid, justBlocked, onward, out point, out nearestReached, out justBlockedFree);
            if (!found)
                DebugLog.Info($"{who.name} has no unseen point onward of where they stand, heading {onward.Value}: they take the nearest anywhere.", who);
        }
        if (!found)
            found = Pick(who, from, walk, bound, room, avoid, justBlocked, null, out point, out nearestReached, out justBlockedFree);
        if (!found && room != null)
            found = Pick(who, from, walk, bound, null, avoid, justBlocked, null, out point, out nearestReached, out justBlockedFree);
        if (!found)
        {
            if (!justBlockedFree) return false;
            point = justBlocked;
        }
        else if (!nearestReached && walk != null)
        {
            DebugLog.Info($"{who.name} claims {point}, beyond their walk of {bound:0} m: their walk will clear, defer or drop it.", who);
        }

        _claims[who] = point;
        Room claimed = _area.RoomOf(point);
        if (claimed != null) _clearing[who] = claimed;
        else _clearing.Remove(who);
        return true;
    }

    /// <summary>
    /// The point is onward of them: its flat offset from them doesn't run back against `onward`, the way they were going on
    /// (AggroState.OnwardHeading). A half-plane through them, so the ground they came over doesn't count: going there is the
    /// walk back the onward start exists to avoid (fight #7, play-test 2026-12-11). Beside them counts. A direction and not
    /// "away from where she vanished": stopped Search Reach short of her spot, that pointed back the way they came (review,
    /// 2026-12-11). A flat `onward` of no length gives no way on, so every point counts.
    /// </summary>
    public static bool LiesOnward(Vector3 point, Vector3 from, Vector3 onward)
    {
        onward.y = 0f;
        if (onward.sqrMagnitude < OnwardMinLength * OnwardMinLength) return true;
        Vector3 offset = point - from;
        offset.y = 0f;
        return Vector3.Dot(offset, onward) >= 0f;
    }

    private const float OnwardMinLength = 0.01f;

    // An unseen point in the room nobody else is heading near. The point they were just blocked on counts too,
    // since staying in the room for it is still finishing the room.
    private bool HasFreeIn(EnemyController who, Room room)
    {
        foreach (Vector3 candidate in _unseen)
            if (room.Contains(candidate) && !NearAnotherClaim(who, candidate)) return true;
        return false;
    }

    // The ranking TryClaimNearest describes, over every unseen point, or only those in `only` when it isn't null.
    // Reads straight off the scratch flood: nothing in here floods, so nothing can overwrite it before the pick.
    private bool Pick(EnemyController who, Vector3 from, FlowField walk, float bound, Room only, bool avoid, Vector3 justBlocked,
        Vector3? onward, out Vector3 point, out bool nearestReached, out bool justBlockedFree)
    {
        point = default;
        bool found = false;
        nearestReached = false;
        justBlockedFree = false;
        float nearest = float.MaxValue;
        int fewestBlocks = int.MaxValue;
        foreach (Vector3 candidate in _unseen)
        {
            if (only != null && !only.Contains(candidate)) continue;
            if (onward.HasValue && !LiesOnward(candidate, from, onward.Value)) continue;
            // The point they were just blocked on waits for this pick, unless nothing else is free.
            if (avoid && candidate == justBlocked)
            {
                justBlockedFree = !NearAnotherClaim(who, candidate);
                continue;
            }
            _blocks.TryGetValue(candidate, out int blocks);
            if (blocks > fewestBlocks) continue;
            // A walk is never shorter than the crow: a point already farther in a straight line than the best walk so
            // far can't beat it, so it isn't read, and the flood never has to spread out to it.
            float crow = VelocityUtil.FlatDistance(from, candidate);
            if (blocks == fewestBlocks && nearestReached && crow >= nearest) continue;
            float metres = 0f;
            bool reached = walk != null && walk.TryGetDistance(candidate, out metres) && metres <= bound;
            float distance = reached ? metres : crow;
            bool closer = (reached && !nearestReached) || (reached == nearestReached && distance < nearest);
            if ((blocks == fewestBlocks && !closer) || NearAnotherClaim(who, candidate)) continue;
            fewestBlocks = blocks;
            nearest = distance;
            nearestReached = reached;
            point = candidate;
            found = true;
        }
        return found;
    }

    // One flood from them over the whole area, to rank points by their walk. Paths wind, so it runs well past the
    // area's span. Null on no grid, which warns once per member: they can't walk anyway, and the walk's own failure
    // drops the point, so points are ranked by the crow as before.
    private FlowField FloodWalk(EnemyController who, Vector3 from, out float bound)
    {
        bound = 3f * _span + 5f;
        PathGrid grid = PathGrid.At(from);
        if (grid != null) return grid.FloodFrom(from, bound);
        if (_warnedNoGrid.Add(who))
            Debug.LogWarning($"{who.name} is searching on no PathGrid, so their next point is the nearest in a straight line: they can't walk to it either, and the walk will say so.", who);
        return null;
    }

    /// <summary>
    /// A spot to walk to and sweep while the search waits out its minimum with nothing free to clear, re-checking
    /// what was seen (spec: "emulate confusion or double checking"). A random point of the area's ground at least
    /// a quarter of its span from them, the farthest of a few draws, and not near another member's claim, so the
    /// team doesn't bunch up and they never pick where they stand. False when no draw qualifies: they look about
    /// where they are instead.
    /// </summary>
    public bool TryClaimRecheck(EnemyController who, out Vector3 point)
    {
        _claims.Remove(who);
        point = default;
        IReadOnlyList<Vector3> ground = _area.Ground;
        if (ground.Count == 0) return false;

        Vector3 from = who.transform.position;
        float minDistance = Mathf.Max(_span * 0.25f, MinRecheckDistance);
        float farthest = -1f;
        for (int i = 0; i < RecheckTries; i++)
        {
            Vector3 candidate = ground[Random.Range(0, ground.Count)];
            float distance = VelocityUtil.FlatDistance(from, candidate);
            if (distance < minDistance || distance <= farthest || NearAnotherClaim(who, candidate)) continue;
            farthest = distance;
            point = candidate;
        }
        if (farthest < 0f) return false;

        _claims[who] = point;
        return true;
    }

    private bool NearAnotherClaim(EnemyController who, Vector3 candidate)
    {
        foreach (KeyValuePair<EnemyController, Vector3> claim in _claims)
            if (claim.Key != who && VelocityUtil.FlatDistance(claim.Value, candidate) < ClaimSpacing) return true;
        return false;
    }

    /// <summary>
    /// A point nobody can clear: a member had no path there, ran out of time walking there, got there and
    /// still couldn't see it, or was blocked on the way MaxBlocks times. It goes, with a warning naming the
    /// point and why, and nobody tries it again. Nothing is said for a point someone has seen meanwhile,
    /// which is cleared and not dropped.
    /// </summary>
    public void Drop(Vector3 point, string why, Object context)
    {
        if (!_unseen.Remove(point)) return;
        _blocks.Remove(point);
        Debug.LogWarning($"Search point {point} is dropped as unclearable: {why}. The search goes on without it.", context);
    }

    /// <summary>
    /// Their walk to a point was blocked: something stood in the way (a crate being pushed, a teammate), which
    /// says nothing about whether the point can be cleared, so it isn't dropped. Their claim goes and the point
    /// waits behind the unblocked ones (TryClaimNearest), so they move on to others and someone tries it later.
    /// Blocked MaxBlocks times in all, by anyone, it is dropped with a warning saying so, because a block that
    /// keeps happening is no longer bad luck. True when that dropped it.
    /// </summary>
    public bool Defer(EnemyController who, Vector3 point, string why, Object context)
    {
        if (_claims.TryGetValue(who, out Vector3 claimed) && claimed == point) _claims.Remove(who);
        if (!_unseen.Contains(point)) return false;
        _blocks.TryGetValue(point, out int blocks);
        if (++blocks < MaxBlocks)
        {
            _blocks[point] = blocks;
            _lastBlocked[who] = point;
            return false;
        }
        Drop(point, $"{why}, and its walks have now been blocked {MaxBlocks} times", context);
        return true;
    }

    /// <summary>They have left the job: others may head near where they were going.</summary>
    public void Release(EnemyController who)
    {
        _claims.Remove(who);
        _lastBlocked.Remove(who);
        _clearing.Remove(who);
    }
}
