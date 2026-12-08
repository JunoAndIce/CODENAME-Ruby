using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The chain as drawn: a Verlet rope from her hand to the node. It is only the look. Tether is the physics, and
/// nothing here pushes a body or limits her walk.
///
/// At launch the chain is coiled at the hand. The tail strikes toward the node and the rope unfurls behind it. Once the
/// tail lands it is pinned to the node, and the rope hangs slack or pulls straight with the length it is given.
/// Segments resist stretch only: free slack is what lets the coil unfurl and the rope drape. Points are pinned at the
/// rope's pivots, so the chain hugs the corners it's caught on.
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
    // How fast a crack's wave runs down the chain, in m/s: sets how long a crack lasts.
    private const float CrackWaveSpeed = 80f;
    // The crack's hump: its peak sideways speed, and its width as a share of the chain.
    private const float CrackPushSpeed = 45f;
    private const float CrackWidth = 0.1f;

    private readonly Vector3[] _points = new Vector3[Segments + 1];
    private readonly Vector3[] _previous = new Vector3[Segments + 1];
    private readonly Rigidbody _holder;
    private readonly Rigidbody _hookedBody;
    private readonly Collider _hookedMount;
    private readonly Collider[] _colliders = new Collider[32];
    private readonly int[] _pins = new int[RopeWraps.MaxPivots];
    private readonly float _strikeSpeed;

    private Vector3 _tail;
    private int _colliderCount;
    private int _pinCount;
    private bool _warnedFull;
    // The crack's wavefront, 0 at the hand to 1 at the tail; at or past 1 no crack is running.
    private float _crackFront = 1f;
    private float _crackSeconds;
    private Vector3 _crackSide;
    private float _crackStrength;

    public Vector3[] Points => _points;
    public int PointCount => Segments + 1;
    /// <summary>The tail has reached the node; from now on it is pinned there.</summary>
    public bool Arrived { get; private set; }

    /// <summary>How long a crack's wave takes to run down a chain of `length`, in seconds.</summary>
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
    /// cracks look alike.</summary>
    public void BeginCrack(float seconds)
    {
        _crackFront = 0f;
        _crackSeconds = Mathf.Max(0.05f, seconds);
        Vector3 axis = _points[Segments] - _points[0];
        axis = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.up;
        Vector3 side = Vector3.ProjectOnPlane(Random.onUnitSphere, axis);
        // A random direction almost along the chain has no side to speak of; any perpendicular will do.
        if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right);
        _crackSide = side.normalized;
        _crackStrength = Random.Range(0.7f, 1.4f);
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
        Pin(Segments, Arrived ? target : _tail);

        for (int i = 1; i < Segments; i++)
        {
            Vector3 was = _points[i];
            _points[i] += (_points[i] - _previous[i]) * Damping;
            _previous[i] = was;
        }
        Crack(dt);

        FindColliders();
        float rest = Mathf.Max(ropeLength, PinWraps(wraps)) / Segments;
        for (int pass = 0; pass < Iterations; pass++)
        {
            for (int i = 0; i < Segments; i++) Resolve(i, rest);
            PushOutOfColliders();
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
            if (hump > 0.01f) _points[i] += _crackSide * (hump * CrackPushSpeed * _crackStrength * dt);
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
            int index = Mathf.Clamp(Mathf.RoundToInt(along / path * Segments), 1, Segments - 1);
            _pins[_pinCount++] = index;
            Pin(index, wraps[i]);
        }
        return path;
    }

    private bool IsPinned(int index)
    {
        if (index == 0 || index == Segments) return true;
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

    // Colliders are found once a step, over the rope's bounds: they don't move between passes.
    private void FindColliders()
    {
        var bounds = new Bounds(_points[0], Vector3.zero);
        for (int i = 1; i <= Segments; i++) bounds.Encapsulate(_points[i]);
        bounds.Expand(0.6f + RopeThickness * 2f);

        _colliderCount = Physics.OverlapBoxNonAlloc(bounds.center, bounds.extents, _colliders, Quaternion.identity,
                                                    ~0, QueryTriggerInteraction.Ignore);
        if (_colliderCount == _colliders.Length && !_warnedFull)
        {
            _warnedFull = true;
            Debug.LogWarning($"WhipChain: the rope overlaps {_colliders.Length} or more colliders, so it may draw through some of them.");
        }

        for (int i = _colliderCount - 1; i >= 0; i--)
        {
            Collider collider = _colliders[i];
            Rigidbody body = collider.attachedRigidbody;
            bool ownEnd = collider == _hookedMount || (body != null && (body == _holder || body == _hookedBody));
            if (ownEnd) _colliders[i] = _colliders[--_colliderCount];
        }
    }

    // On the floor plane, since this is a top-down game, and only for points within a collider's height. Round shapes
    // keep it out of the circle the tether measures them by; a mesh has no simple footprint and the drawn rope passes
    // through it.
    private void PushOutOfColliders()
    {
        for (int c = 0; c < _colliderCount; c++)
        {
            Collider collider = _colliders[c];
            if (collider == null) continue;
            Bounds bounds = collider.bounds;
            switch (collider)
            {
                case BoxCollider box:
                    PushOutOfBox(box, bounds);
                    break;
                case SphereCollider:
                case CapsuleCollider:
                    PushOutOfCircle(bounds.center, Footprint.Radius(collider), bounds);
                    break;
            }
        }
    }

    private static bool WithinHeight(Vector3 point, Bounds bounds) =>
        point.y >= bounds.min.y - RopeThickness && point.y <= bounds.max.y + RopeThickness;

    // Out through the nearest side of the face the box rests on, or up onto its top when that is nearer: the floor is a
    // box under the whole level, and a rope lying on it pushed out sideways is thrown to its edge, against the outer
    // wall. A box mid-tumble has no such face, and the rope draws through it until it settles.
    private void PushOutOfBox(BoxCollider box, Bounds bounds)
    {
        if (!Footprint.BoxFootprint(box, out Vector3 centre, out Vector3 halfA, out Vector3 halfB)) return;
        float lengthA = halfA.magnitude, lengthB = halfB.magnitude;
        if (lengthA < 1e-6f || lengthB < 1e-6f) return;
        Vector3 alongA = halfA / lengthA, alongB = halfB / lengthB;
        for (int i = 1; i < Segments; i++)
        {
            if (!WithinHeight(_points[i], bounds)) continue;
            Vector3 offset = _points[i] - centre;
            float a = Vector3.Dot(offset, alongA), b = Vector3.Dot(offset, alongB);
            float insideA = lengthA - Mathf.Abs(a), insideB = lengthB - Mathf.Abs(b);
            if (insideA <= 0f || insideB <= 0f) continue;

            // Rest on the surface, not in it.
            float top = bounds.max.y + RopeThickness * 0.5f, insideTop = top - _points[i].y;
            if (insideTop <= 0f) continue;
            if (insideTop < insideA && insideTop < insideB)
            {
                _points[i].y = top;
                continue;
            }
            if (insideA < insideB) a = Mathf.Sign(a) * (lengthA + RopeThickness * 0.5f);
            else b = Mathf.Sign(b) * (lengthB + RopeThickness * 0.5f);
            Vector3 pushed = centre + alongA * a + alongB * b;
            _points[i] = new Vector3(pushed.x, _points[i].y, pushed.z);
        }
    }

    private void PushOutOfCircle(Vector3 centre, float radius, Bounds bounds)
    {
        float reach = radius + RopeThickness;
        for (int i = 1; i < Segments; i++)
        {
            if (!WithinHeight(_points[i], bounds)) continue;
            Vector3 offset = _points[i] - centre;
            offset.y = 0f;
            float distance = offset.magnitude;
            if (distance >= reach || distance < 1e-6f) continue;
            Vector3 pushed = centre + offset / distance * reach;
            _points[i] = new Vector3(pushed.x, _points[i].y, pushed.z);
        }
    }
}
