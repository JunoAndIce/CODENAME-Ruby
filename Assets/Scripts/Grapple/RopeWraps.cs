using System.Collections.Generic;
using UnityEngine;
using static VelocityUtil;

/// <summary>
/// Where a hooked rope is caught on the level: its pivots, nearest Ruby first, kept by linecasts each physics step.
/// A blocked first span catches a new pivot; a pivot whose neighbours see each other again unwraps. Only her end
/// catches, as she walks: the rope sweeps from her side, so that's where new corners come from.
///
/// The rope catches only on sides: striking a top or an underside, it passes over or under, so the floor and a low
/// crate's lid never catch it. Characters never catch it, nor anything within Host Clearance of what the chain holds. A box catches it at the corner it bends round, or the two corners of the side it goes
/// round, so walking round a wall wraps its corners wherever the line first struck a face; a tipped crate's corners are
/// those of the face it rests on. Anything round, of no simple shape, or a box mid-tumble, catches it where it struck.
/// Either way a pivot sits just off the surface at the rope's height, so the spans either side see past it.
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

    private readonly List<Vector3> _points = new();
    private readonly RaycastHit[] _hits = new RaycastHit[16];
    private readonly Vector3[] _caught = new Vector3[2];
    // A box's floor corners, round it in order so neighbours are one apart, and whether each sees the rope's two ends.
    private static readonly int[] SideX = { -1, 1, 1, -1 };
    private static readonly int[] SideZ = { -1, -1, 1, 1 };
    private readonly Vector3[] _corners = new Vector3[4];
    private readonly bool[] _seesFrom = new bool[4];
    private readonly bool[] _seesTo = new bool[4];
    private readonly Rigidbody _player;
    private readonly Rigidbody _host;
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
    /// unwrap.
    /// </summary>
    public void Update(Vector3 from, Vector3 anchor, bool passMovingBodies)
    {
        _passMovingBodies = passMovingBodies;

        Vector3 first = _points.Count > 0 ? _points[0] : anchor;
        if (Blocked(from, first, anchor, out RaycastHit hit))
        {
            // Far corner first, so when the rope is full it's her end that passes through.
            int caught = PivotsFor(hit, from, first);
            DebugLog.Info($"Rope caught on {hit.collider.name} at {hit.point} (normal {hit.normal}, {hit.collider.GetType().Name}): " +
                          $"{caught} pivot(s) {(caught > 0 ? _caught[0].ToString() : "")}{(caught > 1 ? " " + _caught[1] : "")}; " +
                          $"her end {from}, anchor {anchor}, host {(_host != null ? _host.name : "static")}, passing moving bodies {passMovingBodies}.");
            for (int i = caught - 1; i >= 0; i--)
            {
                if (_points.Count < MaxPivots) _points.Insert(0, _caught[i]);
                else if (!_warnedFull)
                {
                    _warnedFull = true;
                    Debug.LogWarning($"RopeWraps: the rope is caught on more than {MaxPivots} corners; it passes through the newest.");
                }
            }
        }

        for (int i = _points.Count - 1; i >= 0; i--)
        {
            Vector3 before = i == 0 ? from : _points[i - 1];
            Vector3 after = i == _points.Count - 1 ? anchor : _points[i + 1];
            if (Blocked(before, after, anchor, out _)) continue;
            DebugLog.Info($"Rope unwrapped the pivot at {_points[i]}.");
            _points.RemoveAt(i);
        }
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

    // The nearest hit between two points that isn't her, the host, the node's mount, or (when passing) anything that
    // moves.
    private bool Blocked(Vector3 from, Vector3 to, Vector3 anchor, out RaycastHit nearest)
    {
        nearest = default;
        Vector3 delta = to - from;
        float distance = delta.magnitude;
        if (distance < 0.01f) return false;

        int count = Physics.RaycastNonAlloc(from, delta / distance, _hits, distance, ~0, QueryTriggerInteraction.Ignore);
        if (count == _hits.Length && !_warnedHits)
        {
            _warnedHits = true;
            Debug.LogWarning($"RopeWraps: the rope's line crosses {_hits.Length} or more colliders, so it may catch past the nearest.");
        }
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = _hits[i];
            Rigidbody body = hit.collider.attachedRigidbody;
            // A hung body's limbs are bodies of their own, under its root.
            if (body != null && (body == _player || body == _host
                                 || _host != null && body.transform.IsChildOf(_host.transform))) continue;
            // Characters never snag it, alive or dead, limbs and all, as they never hide one from another: the chain grabs
            // them, so they report it (IGrabbable), and a crate doesn't. Caught on a body, the rope wrapped and unwrapped every step.
            if (body != null && body.GetComponentInParent<IGrabbable>() != null) continue;
            if (_passMovingBodies && body != null && !body.isKinematic) continue;
            if (Mathf.Abs(hit.normal.y) > SideNormalLimit) continue;
            if ((hit.point - anchor).sqrMagnitude < GrappleNode.MountSkip * GrappleNode.MountSkip) continue;
            if (_host != null && FlatDistance(hit.point, anchor) < HostClearance) continue;
            if (hit.distance < best)
            {
                best = hit.distance;
                nearest = hit;
            }
        }
        return best < float.MaxValue;
    }

    // The pivots a hit adds, nearest her first, into _caught. Returns how many.
    private int PivotsFor(RaycastHit hit, Vector3 from, Vector3 to)
    {
        if (hit.collider is BoxCollider box) return CornersOf(box, hit, from, to);
        _caught[0] = hit.point + hit.normal * SurfaceOffset;
        return 1;
    }

    // The corners the rope bends round: one where a corner sees both ends past the box, or two neighbouring corners
    // where the rope has to go round a whole side, whichever makes the shorter rope. Any corner sees its neighbours
    // along the faces, since corners sit off them. A convex box always offers one of the two (from inside it every
    // corner sees her), so finding neither means the box isn't what this assumes, and it says so.
    private int CornersOf(BoxCollider box, RaycastHit hit, Vector3 from, Vector3 to)
    {
        if (!Footprint.BoxFootprint(box, out Vector3 centre, out Vector3 halfA, out Vector3 halfB))
        {
            DebugLog.Info($"RopeWraps: {box.name} is tumbling, so the rope catches it where it struck.", box);
            _caught[0] = hit.point + hit.normal * SurfaceOffset;
            return 1;
        }

        Vector3 alongA = halfA.normalized, alongB = halfB.normalized;
        Vector3[] corners = _corners;
        bool[] seesFrom = _seesFrom, seesTo = _seesTo;
        for (int i = 0; i < 4; i++)
        {
            Vector3 corner = centre + halfA * SideX[i] + halfB * SideZ[i] + (alongA * SideX[i] + alongB * SideZ[i]) * SurfaceOffset;
            corner.y = hit.point.y;
            corners[i] = corner;
            seesFrom[i] = Clear(box, from, corners[i]);
            seesTo[i] = Clear(box, corners[i], to);
        }

        int count = 0;
        float shortest = float.MaxValue;
        for (int i = 0; i < 4; i++)
        {
            if (!seesFrom[i]) continue;
            if (seesTo[i])
            {
                float length = FlatDistance(from, corners[i]) + FlatDistance(corners[i], to);
                if (length < shortest)
                {
                    shortest = length;
                    _caught[0] = corners[i];
                    count = 1;
                }
            }
            for (int step = -1; step <= 1; step += 2)
            {
                int j = (i + step + 4) % 4;
                if (!seesTo[j]) continue;
                float length = FlatDistance(from, corners[i]) + FlatDistance(corners[i], corners[j]) + FlatDistance(corners[j], to);
                if (length < shortest)
                {
                    shortest = length;
                    _caught[0] = corners[i];
                    _caught[1] = corners[j];
                    count = 2;
                }
            }
        }
        if (count > 0) return count;

        Debug.LogWarning($"RopeWraps: no way round {box.name} through its corners was found, so the rope catches where it struck.", box);
        _caught[0] = hit.point + hit.normal * SurfaceOffset;
        return 1;
    }

    private static bool Clear(BoxCollider box, Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        float distance = delta.magnitude;
        return distance < 1e-4f || !box.Raycast(new Ray(from, delta / distance), out _, distance);
    }

}
