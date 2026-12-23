using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The chain as drawn: a Verlet rope from her hand to the node. It is only the look. Tether is the physics, and
/// nothing here pushes a body or limits her walk.
///
/// At launch the chain is coiled at the hand. The tail strikes toward the node and the rope unfurls behind it. Once the
/// tail lands it is pinned to the node, and the rope hangs slack or pulls straight with the length it is given.
/// Segments resist stretch only: free slack is what lets the coil unfurl and the rope drape.
///
/// Landed, it is drawn where the rope is and nowhere else. Points are pinned at the rope's pivots; the rest hang by the
/// straight runs between them, on the same side of everything the chain can't pass (ChainStops) and lying over what it
/// goes over. It decides nothing for itself: with collisions of its own it stayed hooked behind a counter the rope and
/// the body on it had already crossed. Slack past a shallow sag is taken to be in her hand.
/// </summary>
public sealed class WhipChain
{
    private const int Segments = 18;
    // Constraint passes per step: the rope's stiffness.
    private const int Iterations = 10;
    private const float StrikeSpeed = 45f;
    // Far targets strike faster than StrikeSpeed, so the trip out never feels like a dead wait.
    private const float MaxFlightSeconds = 0.25f;
    private const float ArriveSnap = 0.3f;
    // Air drag on the free points.
    private const float Damping = 0.88f;
    private const float RopeThickness = 0.1f;
    // How far slack hangs off the rope's own line (m), and the furthest a crack or a jerk may throw a point off it.
    private const float Sag = 0.5f;
    private const float MaxStray = 1f;
    // How fast a crack's wave runs down the chain, in m/s: sets how long a thrown crack lasts.
    private const float CrackWaveSpeed = 80f;
    // The crack's hump: its peak sideways speed, and its width as a share of the chain.
    private const float CrackPushSpeed = 45f;
    private const float CrackWidth = 0.1f;

    private readonly Vector3[] _points = new Vector3[Segments + 1];
    private readonly Vector3[] _previous = new Vector3[Segments + 1];
    private readonly Rigidbody _holder;
    private readonly Rigidbody _hookedBody;
    private readonly Collider _hookedMount;
    private readonly Collider[] _found = new Collider[64];
    private readonly List<(Collider thing, Bounds bounds)> _stops = new();
    private readonly List<(Collider thing, Bounds bounds)> _goesOver = new();
    private readonly int[] _pins = new int[RopeWraps.MaxPivots];
    private readonly float _strikeSpeed;

    private Vector3 _tail;
    private int _pinCount;
    private bool _warnedFull;
    // Let go of at the tail, it keeps the length it was drawn at.
    private bool _tailLoose;
    private float _looseLength;
    // The crack's wavefront, 0 at the hand to 1 at the tail; at or past 1 no crack is running.
    private float _crackFront = 1f;
    private float _crackSeconds;
    private Vector3 _crackSide;
    private float _crackPush;

    public Vector3[] Points => _points;
    public int PointCount => Segments + 1;
    /// <summary>The tail has reached the node; from now on it is pinned there.</summary>
    public bool Arrived { get; private set; }

    /// <summary>How long a crack's wave takes to run down a chain of `length` at its natural speed, in seconds.</summary>
    public static float CrackSeconds(float length) => Mathf.Clamp(length / CrackWaveSpeed, 0.1f, 0.3f);

    /// <summary>A chain coiled at `head` about to strike at `target`. The rope passes through `holder`'s colliders, so
    /// it doesn't snag on the body that throws it, and through what `hooked` (null for none) is mounted on, so the tail
    /// lies on its node instead of being pushed off the side of the crate it holds.</summary>
    public WhipChain(Vector3 head, Vector3 target, float ropeLength, Rigidbody holder, GrappleNode hooked)
    {
        _holder = holder;
        // A static world node's body may be a whole level of walls, which the rope must still keep out of.
        _hookedBody = hooked != null && !hooked.IsStaticWorld ? hooked.Host : null;
        _hookedMount = hooked != null ? hooked.Mount : null;
        _tail = head;
        _strikeSpeed = Mathf.Max(StrikeSpeed, Vector3.Distance(head, target) / MaxFlightSeconds);
        for (int i = 0; i <= Segments; i++)
        {
            _points[i] = head;
            _previous[i] = head;
        }
    }

    /// <summary>Sweeps a hump down the chain from hand to tail over `seconds`, to a random side and strength, so no two
    /// cracks look alike. Slower than its natural speed it pushes less, so the hump stays the same size.</summary>
    public void BeginCrack(float seconds)
    {
        _crackFront = 0f;
        _crackSeconds = Mathf.Max(0.05f, seconds);
        Vector3 axis = _points[Segments] - _points[0];
        float natural = CrackSeconds(axis.magnitude);
        axis = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.up;
        Vector3 side = Vector3.ProjectOnPlane(Random.onUnitSphere, axis);
        // A random direction almost along the chain has no side to speak of; any perpendicular will do.
        if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right);
        _crackSide = side.normalized;
        _crackPush = CrackPushSpeed * Random.Range(0.7f, 1.4f) * Mathf.Min(1f, natural / _crackSeconds);
    }

    /// <summary>The tail comes off what it was on, and the chain trails from her hand as long as it is.</summary>
    public void LetTailGo()
    {
        if (_tailLoose) return;
        _tailLoose = true;
        _looseLength = 0f;
        for (int i = 0; i < Segments; i++) _looseLength += Vector3.Distance(_points[i], _points[i + 1]);
        _previous[Segments] = _points[Segments];   // it drops rather than flying on after what it held
    }

    /// <summary>
    /// One physics step. `target` is read live, so a moving host turns the flying tail and drags the landed one.
    /// `ropeLength` is the rope's length: shorter than the path through `wraps` (the pivots, nearest the head first;
    /// null for none) it stretches to connect them anyway.
    /// </summary>
    public void Step(Vector3 head, Vector3 target, float ropeLength, IReadOnlyList<Vector3> wraps, float dt)
    {
        if (!Arrived)
        {
            Vector3 toTarget = target - _tail;
            float stride = _strikeSpeed * dt;
            if (toTarget.magnitude <= Mathf.Max(stride, ArriveSnap))
                Arrived = true;
            else
                _tail += toTarget / toTarget.magnitude * stride;
        }

        Pin(0, head);
        if (!_tailLoose) Pin(Segments, Arrived ? target : _tail);

        for (int i = 1; i < (_tailLoose ? Segments + 1 : Segments); i++)
        {
            Vector3 was = _points[i];
            _points[i] += (_points[i] - _previous[i]) * Damping;
            _previous[i] = was;
        }
        Crack(dt);

        float path = PinWraps(wraps);
        float length = _tailLoose ? _looseLength : Mathf.Max(ropeLength, path);
        // A chain this much longer than the run it hangs over sags this far off it.
        if (Arrived && !_tailLoose) length = Mathf.Min(length, Mathf.Sqrt(path * path + 4f * Sag * Sag));
        float rest = length / Segments;
        if (!_tailLoose) FindThings(_holder != null ? _holder.worldCenterOfMass.y : head.y);
        for (int pass = 0; pass < Iterations; pass++)
        {
            for (int i = 0; i < Segments; i++) Resolve(i, rest);
            if (!_tailLoose) KeepWithTheRope();
        }
    }

    private void Crack(float dt)
    {
        if (_crackFront >= 1f) return;
        _crackFront += dt / _crackSeconds;
        for (int i = 1; i < Segments; i++)
        {
            float d = (float)i / Segments - _crackFront;
            float hump = Mathf.Exp(-(d * d) / (2f * CrackWidth * CrackWidth));
            if (hump > 0.01f) _points[i] += _crackSide * (hump * _crackPush * dt);
        }
    }

    private void Pin(int index, Vector3 at)
    {
        _points[index] = at;
        _previous[index] = at;
    }

    // Pins a point at each pivot, spaced by how far along the path the pivot is, and returns the path's length.
    private float PinWraps(IReadOnlyList<Vector3> wraps)
    {
        _pinCount = 0;
        int count = wraps == null ? 0 : Mathf.Min(wraps.Count, _pins.Length);
        float path = 0f;
        Vector3 previous = _points[0];
        for (int i = 0; i < count; i++)
        {
            path += Vector3.Distance(previous, wraps[i]);
            previous = wraps[i];
        }
        path += Vector3.Distance(previous, _points[Segments]);
        if (count == 0 || path < 1e-4f) return path;

        float along = 0f;
        previous = _points[0];
        for (int i = 0; i < count; i++)
        {
            along += Vector3.Distance(previous, wraps[i]);
            previous = wraps[i];
            // Each pivot a point of its own, in order: two close together on one point cut the corner off between them.
            int index = Mathf.Clamp(Mathf.RoundToInt(along / path * Segments), _pinCount > 0 ? _pins[_pinCount - 1] + 1 : 1, Segments - count + i);
            _pins[_pinCount++] = index;
            Pin(index, wraps[i]);
        }
        return path;
    }

    private bool IsPinned(int index)
    {
        if (index == 0 || index == Segments && !_tailLoose) return true;
        for (int i = 0; i < _pinCount; i++)
            if (_pins[i] == index) return true;
        return false;
    }

    private void Resolve(int a, float rest)
    {
        int b = a + 1;
        Vector3 delta = _points[b] - _points[a];
        float distance = delta.magnitude;
        if (distance <= rest || distance < 1e-6f) return;

        Vector3 correction = delta / distance * (distance - rest);
        bool aPinned = IsPinned(a), bPinned = IsPinned(b);
        if (aPinned && bPinned) return;
        if (aPinned) _points[b] -= correction;
        else if (bPinned) _points[a] += correction;
        else
        {
            _points[a] += correction * 0.5f;
            _points[b] -= correction * 0.5f;
        }
    }

    // Found once a step, over the rope's bounds: they don't move between passes.
    private void FindThings(float herHeight)
    {
        _stops.Clear();
        _goesOver.Clear();
        var bounds = new Bounds(_points[0], Vector3.zero);
        for (int i = 1; i <= Segments; i++) bounds.Encapsulate(_points[i]);
        bounds.Expand(0.6f + RopeThickness * 2f);

        int count = Physics.OverlapBoxNonAlloc(bounds.center, bounds.extents, _found, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        if (count == _found.Length && !_warnedFull)
        {
            _warnedFull = true;
            Debug.LogWarning($"WhipChain: the rope overlaps {_found.Length} or more colliders, so it may draw through some of them.");
        }
        for (int i = 0; i < count; i++)
        {
            Collider thing = _found[i];
            Rigidbody body = thing.attachedRigidbody;
            bool ownEnd = thing == _hookedMount || (body != null && (body == _holder || body == _hookedBody));
            if (ownEnd || ChainStops.LetsThrough(thing)) continue;
            (ChainStops.GoesOver(thing, herHeight) ? _goesOver : _stops).Add((thing, thing.bounds));
        }
    }

    // Each free point is held to its own place along the rope's line between the two pins it hangs from: no further off
    // than Max Stray, above what the chain lies over, and never past something that stops it.
    private void KeepWithTheRope()
    {
        int from = 0;
        for (int pin = 0; pin <= _pinCount; pin++)
        {
            int to = pin < _pinCount ? _pins[pin] : Segments;
            for (int i = from + 1; i < to; i++)
            {
                Vector3 onRope = Vector3.Lerp(_points[from], _points[to], (float)(i - from) / (to - from));
                Vector3 point = _points[i];
                // Still flying, the coil is meant to be off its line.
                if (Arrived) point = onRope + Vector3.ClampMagnitude(point - onRope, MaxStray);
                foreach ((Collider thing, Bounds bounds) in _goesOver) LieOver(thing, bounds, ref point);
                foreach ((Collider thing, Bounds bounds) in _stops) StopShort(thing, bounds, onRope, ref point);
                _points[i] = point;
            }
            from = to;
        }
    }

    // Up onto its top, never out at its side. A box mid-tumble has no top to lie on, and the chain draws through it until
    // it lands.
    private static void LieOver(Collider thing, Bounds bounds, ref Vector3 point)
    {
        float top = bounds.max.y + RopeThickness * 0.5f;
        if (point.y >= top || point.x < bounds.min.x || point.x > bounds.max.x || point.z < bounds.min.z || point.z > bounds.max.z) return;
        if (thing is BoxCollider box)
        {
            if (!Footprint.BoxFootprint(box, out Vector3 centre, out Vector3 halfA, out Vector3 halfB)) return;
            Vector3 offset = point - centre;
            if (Mathf.Abs(Vector3.Dot(offset, halfA)) > halfA.sqrMagnitude || Mathf.Abs(Vector3.Dot(offset, halfB)) > halfB.sqrMagnitude) return;
        }
        point.y = top;
    }

    // Short of what lies between the rope's line and the point. Something the line itself runs through, as the rope goes
    // on through what it was already across, doesn't hold the point back.
    private static void StopShort(Collider thing, Bounds bounds, Vector3 onRope, ref Vector3 point)
    {
        if (Mathf.Max(onRope.x, point.x) < bounds.min.x || Mathf.Min(onRope.x, point.x) > bounds.max.x
            || Mathf.Max(onRope.z, point.z) < bounds.min.z || Mathf.Min(onRope.z, point.z) > bounds.max.z) return;
        Vector3 off = point - onRope;
        float distance = off.magnitude;
        if (distance < 1e-4f || !thing.Raycast(new Ray(onRope, off / distance), out RaycastHit hit, distance + RopeThickness * 0.5f)) return;
        point = onRope + off / distance * Mathf.Max(0f, hit.distance - RopeThickness * 0.5f);
    }
}
