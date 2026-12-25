using System.Collections.Generic;
using UnityEngine;
using static VelocityUtil;

/// <summary>
/// Where a hooked rope is caught on the level: its pivots, nearest Ruby first, kept by linecasts each physics step.
///
/// What catches it is ChainStops' rule. A span that something comes between bends round it, through the corners that make
/// the shortest way past; a corner walled in by its neighbour (between two touching cabinets, or where one wall runs into
/// another) is no way past. A pivot rides the thing it's on, and comes off once that thing's corner no longer sits inside
/// the rope's bend there, whatever else is in the way.
///
/// The rope only catches on what it is swept onto. Lying across a thing already (a spin has just carried it through a
/// crate, or getting round would take far more rope than a step's movement could), it goes on through until it has come
/// clear once, instead of jumping round a wall nobody moved it past.
///
/// It catches on sides only: striking a top or an underside, it passes over or under. Nor does it catch within Host
/// Clearance of what the chain holds.
/// </summary>
public sealed class RopeWraps
{
    internal const int MaxPivots = 4;
    private const float SurfaceOffset = 0.05f;
    // A hit whose normal stands further from horizontal than this (as its vertical part) struck a top or underside.
    private const float SideNormalLimit = 0.7071f;
    // Within this (m, flat) of what the chain holds it never catches: a gun lying against a wall is pulled straight at her
    // and slides along the wall itself, where a catch there kinked the rope at the wall with the gun in plain view.
    internal const float HostClearance = 0.75f;
    // Something else this near a corner (m) closes it: the rope can't lie in the crack between two cabinets.
    private const float Crack = 0.08f;
    // The most rope (m) going round a thing may take and still be the rope swept onto it. No less than a corner left alone
    // inside Host Clearance can take once what she holds is clear of it.
    private const float LongestDetour = 2f * HostClearance + 2f * SurfaceOffset;

    // A corner of a thing, and the point just off it where the rope lies.
    private readonly struct Corner
    {
        public readonly Collider On;
        public readonly Vector3 At, Edge;

        public Corner(Collider on, Vector3 at, Vector3 edge) => (On, At, Edge) = (on, at, edge);
    }

    // The same two points on the thing itself, so they ride along with it.
    private readonly struct Pivot
    {
        public readonly Collider On;
        private readonly Vector3 _at, _edge;

        public Pivot(Corner corner)
        {
            On = corner.On;
            _at = On.transform.InverseTransformPoint(corner.At);
            _edge = On.transform.InverseTransformPoint(corner.Edge);
        }

        public Vector3 At => On.transform.TransformPoint(_at);
        public Vector3 Edge => On.transform.TransformPoint(_edge);
    }

    private readonly List<Pivot> _pivots = new();
    private readonly List<Vector3> _points = new();     // the pivots' places, kept beside them
    private readonly List<Collider> _between = new();   // what the last blocked span ran into
    private readonly List<Corner> _corners = new();
    private bool _cornerByHost;   // a corner was left out for standing right by what the chain holds
    private readonly HashSet<Collider> _across = new();       // things the rope lies across and goes through until clear
    private readonly HashSet<Collider> _stillAcross = new();
    private readonly RaycastHit[] _hits = new RaycastHit[16];
    private readonly Collider[] _near = new Collider[16];
    // A box's floor corners, round it in order.
    private static readonly int[] SideX = { -1, 1, 1, -1 };
    private static readonly int[] SideZ = { -1, -1, 1, 1 };
    private readonly Rigidbody _player;
    private readonly Rigidbody _host;
    private Vector3 _anchor;
    private float _herHeight;
    private bool _passMovingBodies;
    private bool _warnedFull;
    private bool _warnedHits;

    /// <summary>The pivots, nearest Ruby first.</summary>
    public IReadOnlyList<Vector3> Points => _points;

    /// <summary>A rope from `player` to `node`. It never catches on either one's body.</summary>
    public RopeWraps(Rigidbody player, GrappleNode node)
    {
        _player = player;
        _host = node.Host;
    }

    /// <summary>
    /// Rechecks the catches for this step, from her centre of mass to the anchor. With `passMovingBodies` the rope
    /// goes through anything that moves, so only walls and fixed things catch it, and catches already on a moving body
    /// come off.
    /// </summary>
    public void Update(Vector3 from, Vector3 anchor, bool passMovingBodies)
    {
        _passMovingBodies = passMovingBodies;
        _anchor = anchor;
        _herHeight = from.y;

        Ride();
        ComeOff(from);
        _stillAcross.Clear();
        for (int span = 0; span <= _points.Count; span++)
            span += Catch(span, span == 0 ? from : _points[span - 1], span == _points.Count ? anchor : _points[span]);
        _across.IntersectWith(_stillAcross);
    }

    /// <summary>The rope's length from `from` through the pivots to `anchor`, across the floor.</summary>
    public float PathLength(Vector3 from, Vector3 anchor)
    {
        float length = 0f;
        Vector3 previous = from;
        foreach (Vector3 pivot in _points)
        {
            length += FlatDistance(previous, pivot);
            previous = pivot;
        }
        return length + FlatDistance(previous, anchor);
    }

    // Left in the air where a pushed cabinet used to be, a pivot was caught afresh and dropped every step.
    private void Ride()
    {
        for (int i = _pivots.Count - 1; i >= 0; i--)
        {
            Collider on = _pivots[i].On;
            if (on == null || !on.enabled || !on.gameObject.activeInHierarchy) Drop(i, "what it was on is gone");
            else if (_passMovingBodies && Moves(on)) Drop(i, "the rope passes moving things now");
            else if (!ChainStops.Stops(on, _herHeight)) Drop(i, "what it was on no longer stops it");
            else _points[i] = _pivots[i].At;
        }
    }

    // Asked of the pivot's own corner only. While anything at all between its neighbours kept it, the rope stayed hooked on
    // a wall it had left because some other wall stood there. Nor is it whether its thing is between them: round the end of
    // a row of cabinets, the straight line crosses only the others.
    private void ComeOff(Vector3 from)
    {
        for (int i = _pivots.Count - 1; i >= 0; i--)
        {
            Vector3 before = i == 0 ? from : _points[i - 1];
            Vector3 after = i == _points.Count - 1 ? _anchor : _points[i + 1];
            Vector3 edge = _pivots[i].Edge;
            if (!InsideBend(edge, before, _points[i], after)) Drop(i, "the rope runs clear of it");
            else if (ByHost(edge)) Drop(i, "what the chain holds is right by it");
        }
    }

    // Across the floor, whether `point` is in the triangle a bend makes with the straight line between its neighbours.
    private static bool InsideBend(Vector3 point, Vector3 before, Vector3 bend, Vector3 after)
    {
        float turn = Cross(before, bend, after);
        return Cross(before, bend, point) * turn > 0f && Cross(bend, after, point) * turn > 0f && Cross(after, before, point) * turn > 0f;
    }

    // Which side of the line a to b the point c is on, across the floor.
    private static float Cross(Vector3 a, Vector3 b, Vector3 c) => (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);

    private bool ByHost(Vector3 edge) => _host != null && FlatDistance(edge, _anchor) < HostClearance;

    private void Drop(int index, string why)
    {
        DebugLog.Info($"Rope came off the pivot at {_points[index]}: {why}.");
        _pivots.RemoveAt(index);
        _points.RemoveAt(index);
    }

    // Bends the span before pivot `index` round whatever is between its ends. Returns how many pivots it added.
    private int Catch(int index, Vector3 from, Vector3 to)
    {
        if (!Blocked(from, to, _between)) return 0;

        int corners = ShortestWayRound(from, to, out Corner first, out Corner second);
        if (corners == 0)
        {
            if (_cornerByHost) return 0;   // it catches there once what she holds is clear of it
            DebugLog.Info($"Rope lies across {Names(_between)} with no way round it could have been swept, so it goes through until it comes clear.");
            PassThroughUntilClear();
            return 0;
        }

        DebugLog.Info($"Rope caught on {first.On.name} at {first.At}{(corners > 1 ? $" and {second.On.name} at {second.At}" : "")}; " +
                      $"span {from} to {to}, anchor {_anchor}, host {(_host != null ? _host.name : "static")}, passing moving bodies {_passMovingBodies}.");
        int added = 0;
        // Far corner first, so when the rope is full it's the nearer one that is passed through.
        if (corners > 1 && Add(index, second)) added++;
        if (Add(index, first)) added++;
        if (added < corners) PassThroughUntilClear();
        return added;
    }

    private bool Add(int index, Corner corner)
    {
        if (_points.Count >= MaxPivots)
        {
            if (!_warnedFull) Debug.LogWarning($"RopeWraps: the rope is caught on more than {MaxPivots} corners; it passes through the newest.");
            _warnedFull = true;
            return false;
        }
        _pivots.Insert(index, new Pivot(corner));
        _points.Insert(index, corner.At);
        return true;
    }

    private void PassThroughUntilClear()
    {
        foreach (Collider thing in _between) LiesAcross(thing);
    }

    private void LiesAcross(Collider thing)
    {
        _across.Add(thing);
        _stillAcross.Add(thing);
    }

    // The shortest way from one end of a span to the other past everything between them, bending at one corner or two.
    // None when every way is walled in or takes more rope than a step could have swept.
    private int ShortestWayRound(Vector3 from, Vector3 to, out Corner first, out Corner second)
    {
        first = second = default;
        _corners.Clear();
        _cornerByHost = false;
        foreach (Collider thing in _between) AddOpenCorners(thing, from, to);

        int count = 0;
        float shortest = FlatDistance(from, to) + LongestDetour;
        foreach (Corner a in _corners)
        {
            float toA = FlatDistance(from, a.At);
            // Lengths first: they rule out most ways without a raycast.
            float one = toA + FlatDistance(a.At, to);
            if (one >= shortest || Blocked(from, a.At)) continue;
            if (!Blocked(a.At, to))
            {
                shortest = one;
                first = a;
                count = 1;
                continue;
            }
            foreach (Corner b in _corners)
            {
                float two = toA + FlatDistance(a.At, b.At) + FlatDistance(b.At, to);
                if (two >= shortest || Blocked(a.At, b.At) || Blocked(b.At, to)) continue;
                shortest = two;
                first = a;
                second = b;
                count = 2;
            }
        }
        return count;
    }

    // The corners of `thing`'s footprint the rope could lie on, just off it and at the rope's height there. A shape that
    // isn't a box is gone round by the square that holds it; a box mid-tumble has no corners until it lands.
    private void AddOpenCorners(Collider thing, Vector3 from, Vector3 to)
    {
        Vector3 centre, halfA, halfB;
        if (thing is BoxCollider box)
        {
            if (!Footprint.BoxFootprint(box, out centre, out halfA, out halfB)) return;
        }
        else
        {
            Bounds bounds = thing.bounds;
            centre = bounds.center;
            halfA = Vector3.right * bounds.extents.x;
            halfB = Vector3.forward * bounds.extents.z;
        }

        Vector3 outA = halfA.normalized * SurfaceOffset, outB = halfB.normalized * SurfaceOffset;
        Vector3 line = Flat(to - from);
        for (int i = 0; i < 4; i++)
        {
            Vector3 edge = centre + halfA * SideX[i] + halfB * SideZ[i];
            Vector3 corner = edge + outA * SideX[i] + outB * SideZ[i];
            float along = line.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(Flat(corner - from), line) / line.sqrMagnitude) : 0f;
            corner.y = Mathf.Lerp(from.y, to.y, along);
            edge.y = corner.y;
            if (WalledIn(corner, thing)) continue;
            if (ByHost(edge)) _cornerByHost = true;
            else _corners.Add(new Corner(thing, corner, edge));
        }
    }

    private bool WalledIn(Vector3 corner, Collider thing)
    {
        int count = Physics.OverlapSphereNonAlloc(corner, Crack, _near, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (_near[i] != thing && !IsEitherEnd(_near[i]) && !(_passMovingBodies && Moves(_near[i])) && ChainStops.Stops(_near[i], _herHeight))
                return true;
        return false;
    }

    // Whether anything that catches the rope is between two points; with `into`, all of it, gathered there. Only the rope
    // itself (a call with `into`) notes what it lies across: noted from a way round it never took, a crate it was then
    // swept onto let it through.
    private bool Blocked(Vector3 from, Vector3 to, List<Collider> into = null)
    {
        into?.Clear();
        Vector3 delta = to - from;
        float distance = delta.magnitude;
        if (distance < 0.01f) return false;

        int count = Physics.RaycastNonAlloc(from, delta / distance, _hits, distance, ~0, QueryTriggerInteraction.Ignore);
        if (count == _hits.Length && !_warnedHits)
        {
            _warnedHits = true;
            Debug.LogWarning($"RopeWraps: the rope's line crosses {_hits.Length} or more colliders, so it may go through some of them.");
        }
        bool blocked = false;
        for (int i = 0; i < count; i++)
        {
            Collider thing = _hits[i].collider;
            // What it goes through or over is never lying across: counted, a counter against a crate it lay across made
            // the wall beside the counter one more thing to go through.
            if (IsEitherEnd(thing) || !ChainStops.Stops(thing, _herHeight)) continue;
            // And what a spin carries it through doesn't grab it the moment the spin ends.
            if (_across.Contains(thing) || NextToSomethingAcross(thing) || (_passMovingBodies && Moves(thing)))
            {
                if (into != null) LiesAcross(thing);
                continue;
            }
            if (!CanCatch(_hits[i])) continue;
            if (into == null) return true;
            into.Add(thing);
            blocked = true;
        }
        return blocked;
    }

    // A row of cabinets is one thing to a rope lying across it: sliding from one onto the next, it latched round the row's end.
    private bool NextToSomethingAcross(Collider thing)
    {
        if (_across.Count == 0) return false;
        Bounds near = thing.bounds;
        near.Expand(2f * Crack);
        foreach (Collider across in _across)
            if (across != null && near.Intersects(across.bounds)) return true;
        return false;
    }

    // Struck on a side, and not right by what the chain holds or the surface its node is mounted on.
    private bool CanCatch(RaycastHit hit) =>
        Mathf.Abs(hit.normal.y) <= SideNormalLimit
        && (hit.point - _anchor).sqrMagnitude >= GrappleNode.MountSkip * GrappleNode.MountSkip
        && (_host == null || FlatDistance(hit.point, _anchor) >= HostClearance);

    private bool IsEitherEnd(Collider thing)
    {
        Rigidbody body = thing.attachedRigidbody;
        if (body == null) return false;
        // A hung body's limbs are bodies of their own, under its root.
        return body == _player || body == _host || _host != null && body.transform.IsChildOf(_host.transform);
    }

    private static bool Moves(Collider thing) => thing.attachedRigidbody != null && !thing.attachedRigidbody.isKinematic;

    private static string Names(List<Collider> things)
    {
        var names = new List<string>();
        foreach (Collider thing in things) names.Add(thing.name);
        return string.Join(", ", names);
    }
}
