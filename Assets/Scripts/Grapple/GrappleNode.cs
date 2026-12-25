using System.Collections.Generic;
using UnityEngine;
using static VelocityUtil;

/// <summary>
/// A point the whip can hook: on the static world, a prop or (later) an enemy, several per object if wanted. Its host
/// is the nearest Rigidbody above it; a kinematic host or none means the node counts as static world.
///
/// A node on an object with a collider (a crate, a post) sits on top of that collider, over its centre, whichever way
/// it lies, so it is always in view from the camera overhead and never buried inside a box. A node with no collider of
/// its own, or with its collider switched off, sits where it is placed.
/// </summary>
public class GrappleNode : MonoBehaviour
{
    /// <summary>Every enabled node, so marking scans a list instead of searching the scene.</summary>
    public static readonly List<GrappleNode> All = new();

    /// <summary>Hits this close to an anchor are the surface its node is mounted on: they neither block sight nor catch
    /// the rope.</summary>
    internal const float MountSkip = 0.35f;
    // How much nearer the cursor another node must be to take the mark from the marked one.
    private const float StickMargin = 0.3f;

    private static readonly List<(float score, GrappleNode node)> Candidates = new();
    private static readonly RaycastHit[] SightHits = new RaycastHit[16];

    private Collider _mount;
    private bool _warnedSight;

    public Rigidbody Host { get; private set; }
    /// <summary>The host's own IGrabbable, told when the chain takes it and lets it go; null for anything that doesn't
    /// care (a crate) or static world.</summary>
    public IGrabbable Grabbable { get; private set; }
    public bool IsStaticWorld => Host == null || Host.isKinematic;
    /// <summary>Hooked by a tether now, so no second whip can take it.</summary>
    public bool IsOccupied { get; internal set; }
    /// <summary>
    /// Where Ruby stood the last time the chain held this node, and when: written every step it is held and once more as
    /// it leaves, so a thing thrown shows where it was thrown from. The grapple only records; how fresh counts is for
    /// whoever reads it.
    /// </summary>
    public bool HasHeldFrom { get; private set; }
    public Vector3 HeldFrom { get; private set; }
    public float HeldAt { get; private set; }
    /// <summary>The collider the node sits on, if it has one.</summary>
    internal Collider Mount => _mount;
    public Vector3 AnchorPoint
    {
        get
        {
            // A switched-off collider's bounds collapse to the world origin, so it can't be stood on.
            if (_mount == null || !_mount.enabled) return transform.position;
            Bounds bounds = _mount.bounds;
            return new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
        }
    }

    // Resolved on every enable, not once on wake: a node can wake under one owner and be switched on under another
    // (a gun's grab point wakes in a hand and comes on once the gun is dropped), and resolved on wake it would keep
    // the old owner.
    private void OnEnable()
    {
        Bind();
        All.Add(this);
    }

    private void OnDisable() => All.Remove(this);

    internal void NoteHeld(Vector3 rubyAt, float now)
    {
        HasHeldFrom = true;
        HeldFrom = rubyAt;
        HeldAt = now;
    }

    /// <summary>The newest record of where Ruby held `host` from, among all its nodes; false when none has one.</summary>
    public static bool TryGetOrigin(Rigidbody host, out Vector3 at, out float time)
    {
        at = default;
        time = float.NegativeInfinity;
        bool found = false;
        foreach (GrappleNode node in All)
        {
            if (node == null || node.Host != host || !node.HasHeldFrom || node.HeldAt <= time) continue;
            at = node.HeldFrom;
            time = node.HeldAt;
            found = true;
        }
        return found;
    }

    /// <summary>Finds the host and the collider the node sits on. Internal for the tests, where OnEnable doesn't run.
    /// </summary>
    internal void Bind()
    {
        Host = GetComponentInParent<Rigidbody>();
        Grabbable = IsStaticWorld ? null : Host.GetComponent<IGrabbable>();
        _mount = GetComponent<Collider>();
    }

    /// <summary>
    /// The node a Grab press would hook: free, within `range` of `origin` and `snapRadius` of `cursor` (flat), in
    /// sight of `origin`, and of those the nearest the cursor. Nearest the cursor, not the user, so a fast click hooks
    /// what the reticle is on. `current`, the node marked last frame, counts as Stick Margin nearer than it is, so the
    /// mark changes hands only to a node clearly nearer and doesn't flicker between two close ones. Sight costs a
    /// raycast, so it's tested in that order and usually only once.
    /// </summary>
    public static GrappleNode FindBest(IReadOnlyList<GrappleNode> nodes, Vector3 origin, Vector3 cursor, float range,
                                       float snapRadius, GrappleNode current, Rigidbody user)
    {
        Candidates.Clear();
        foreach (GrappleNode node in nodes)
        {
            if (node == null || node.IsOccupied) continue;
            Vector3 anchor = node.AnchorPoint;
            float toCursor = FlatDistance(anchor, cursor);
            if (toCursor > snapRadius || FlatDistance(anchor, origin) > range) continue;
            Candidates.Add((node == current ? toCursor - StickMargin : toCursor, node));
        }
        Candidates.Sort((a, b) => a.score.CompareTo(b.score));
        foreach ((float _, GrappleNode node) in Candidates)
            if (InSight(origin, node, user)) return node;
        return null;
    }

    /// <summary>Whether the chain could run straight from `origin` to `node`. Only what stops the chain blocks it, or the
    /// whip went through a cabinet and landed already caught on it; the user, the node's own host and the surface the node
    /// is mounted on never do.</summary>
    internal static bool InSight(Vector3 origin, GrappleNode node, Rigidbody user)
    {
        Vector3 anchor = node.AnchorPoint;
        Vector3 line = anchor - origin;
        float length = line.magnitude;
        if (length < 0.01f) return true;

        int count = Physics.RaycastNonAlloc(origin, line / length, SightHits, length, ~0, QueryTriggerInteraction.Ignore);
        if (count == SightHits.Length && !node._warnedSight)
        {
            node._warnedSight = true;
            Debug.LogWarning($"{node.name}: the line of sight to this node crosses {SightHits.Length} or more colliders, so a wall beyond them may be missed.", node);
        }
        for (int i = 0; i < count; i++)
        {
            Rigidbody body = SightHits[i].collider.attachedRigidbody;
            bool ownEnd = body != null && (body == user || body == node.Host);
            bool mount = (SightHits[i].point - anchor).sqrMagnitude < MountSkip * MountSkip;
            if (!ownEnd && !mount && ChainStops.Stops(SightHits[i].collider, origin.y)) return false;
        }
        return true;
    }
}
