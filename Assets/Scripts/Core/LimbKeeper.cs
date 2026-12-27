using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Keeps a live skeleton in one piece against walls, for SkeletonRagdollBody. Two things tore it, both seen as limbs
/// stretched across a room or left on the far side of a wall:
///
/// - Continuous detection stops the one bone that hits and lets the rest fly on for what's left of the step, most of a
///   metre at throwing speed, and the solver took several steps to pull them back together. So the joints are closed
///   after each step, before the body is drawn, by moving bones toward each other and never into anything solid.
/// - A standing body's limbs have no colliders, so an arm or a leg can be inside a wall when the body goes limp. Past
///   the wall's middle it was pushed out of the far side and held there. Such a limb passes through that one wall and
///   is drawn back to its own side until it is clear.
///
/// Speculative detection also cures the first, but it counts a body passing half a metre away as a hit.
/// </summary>
public sealed class LimbKeeper
{
    // How far a joint may come apart, in metres, before its bones are moved back together.
    private const float JointSlack = 0.05f;
    // Each pass closes every joint once, and closing one opens its neighbours; the longest limb is four bones.
    private const int MendPasses = 12;
    // Bones are moved this short of touching something solid.
    private const float TouchGap = 0.005f;
    // How fast a limb caught in a wall is drawn out of it, relative to the body, in m/s.
    private const float DrawOutSpeed = 3f;
    // A surface whose normal rises more than this is a floor or a top, not a wall's side.
    private const float SideNormalLimit = 0.5f;

    private sealed class Caught
    {
        public int Bone;
        public Collider Wall;
        public Vector3 Outward;   // flat, toward the side of the wall the body is on
        public bool Through;      // still through it as of this step
    }

    private static readonly RaycastHit[] Hits = new RaycastHit[16];

    private readonly Transform _owner;
    private readonly Rigidbody _root;
    private readonly Rigidbody _pelvis;
    private readonly Rigidbody[] _bones;
    private readonly Joint[] _joints;      // each bone's joint to its parent; null for the pelvis
    private readonly int[] _parents;       // each bone's parent in _bones; -1 for the pelvis
    private readonly Collider[][] _colliders;
    private readonly List<Caught> _caught = new();

    /// <summary>`bones` with parents before their children, as GetComponentsInChildren gives them.</summary>
    public LimbKeeper(Rigidbody root, Rigidbody pelvis, Rigidbody[] bones)
    {
        _owner = root.transform;
        _root = root;
        _pelvis = pelvis;
        _bones = bones;
        _joints = new Joint[bones.Length];
        _parents = new int[bones.Length];
        _colliders = new Collider[bones.Length][];
        for (int i = 0; i < bones.Length; i++)
        {
            _colliders[i] = System.Array.FindAll(bones[i].GetComponents<Collider>(), c => !c.isTrigger);
            _parents[i] = -1;
            if (bones[i] == pelvis) continue;

            _joints[i] = bones[i].GetComponent<Joint>();
            _parents[i] = System.Array.IndexOf(bones, _joints[i].connectedBody, 0, i);
            if (_parents[i] < 0)
                Debug.LogWarning($"{root.name}: {bones[i].name}'s joint isn't connected to a ragdoll bone above it, so nothing holds that limb on when a hit pulls it, or frees it from a wall.", root);
        }
    }

    /// <summary>The body stands again: every wall is solid to every limb.</summary>
    public void Clear()
    {
        foreach (Caught caught in _caught) SetPassing(caught, false);
        _caught.Clear();
    }

    // ---- mending ------------------------------------------------------------------------

    /// <summary>After each physics step of a live body: closes the joints it left open, before they are drawn. With
    /// `rootRides` the root goes where the pelvis goes; held on the chain, it leads instead and stays.</summary>
    public void Mend(bool rootRides)
    {
        bool open = false;
        for (int i = 0; i < _bones.Length && !open; i++) open = _parents[i] >= 0 && Gap(i).sqrMagnitude > JointSlack * JointSlack;
        if (!open) return;

        Vector3 pelvisWas = _pelvis.position;
        for (int pass = 0; pass < MendPasses && open; pass++)
        {
            open = false;
            for (int i = 0; i < _bones.Length; i++)
            {
                if (_parents[i] < 0) continue;
                Vector3 gap = Gap(i);
                if (gap.magnitude <= JointSlack * 0.5f) continue;
                open = true;
                int parent = _parents[i];
                // The lighter bone gives way first; what a wall refuses it, the other takes.
                float share = _bones[parent].mass / (_bones[parent].mass + _bones[i].mass);
                Vector3 left = gap - Shift(i, gap * share);
                left += Shift(parent, -left);
                if (left.sqrMagnitude > 0.0001f) Shift(i, left);
            }
        }

        // Both the body and its Transform, or it would be drawn torn until the next step. The root first: the bones are
        // under it.
        if (rootRides)
        {
            _root.position += _pelvis.position - pelvisWas;
            _root.transform.position = _root.position;
        }
        foreach (Rigidbody bone in _bones) bone.transform.SetPositionAndRotation(bone.position, bone.rotation);
    }

    // From the bone's end of its joint to its parent's end.
    private Vector3 Gap(int bone)
    {
        Joint joint = _joints[bone];
        Rigidbody parent = _bones[_parents[bone]], child = _bones[bone];
        return parent.position + parent.rotation * Vector3.Scale(joint.connectedAnchor, parent.transform.lossyScale)
             - child.position - child.rotation * Vector3.Scale(joint.anchor, child.transform.lossyScale);
    }

    // Moves the bone as far that way as nothing solid stops it, and returns how far it went.
    private Vector3 Shift(int bone, Vector3 by)
    {
        float distance = by.magnitude;
        if (distance < 0.0001f) return Vector3.zero;
        float free = distance;
        foreach (RaycastHit hit in _bones[bone].SweepTestAll(by / distance, distance, QueryTriggerInteraction.Ignore))
            if (!hit.transform.IsChildOf(_owner) && !Passes(_colliders[bone], hit.collider))
                free = Mathf.Min(free, Mathf.Max(0f, hit.distance - TouchGap));
        Vector3 moved = by * (free / distance);
        _bones[bone].position += moved;
        return moved;
    }

    // ---- caught in a wall ----------------------------------------------------------------

    /// <summary>Before each physics step of a live body, once everything else has set its velocity.</summary>
    public void FreeCaught()
    {
        foreach (Caught caught in _caught) caught.Through = false;
        for (int i = 0; i < _bones.Length; i++) FindCaught(i);

        for (int i = _caught.Count - 1; i >= 0; i--)
        {
            Caught caught = _caught[i];
            if (caught.Wall != null && (caught.Through || Overlaps(caught)))
            {
                SetPassing(caught, true);
                Rigidbody bone = _bones[caught.Bone];
                float leaving = Vector3.Dot(bone.linearVelocity - _pelvis.linearVelocity, caught.Outward);
                if (leaving < DrawOutSpeed) bone.linearVelocity += caught.Outward * (DrawOutSpeed - leaving);
                continue;
            }
            SetPassing(caught, false);
            _caught.RemoveAt(i);
        }
    }

    // Followed down the limb itself, from its parent through the joint: a body bent round a corner has the corner
    // between two bones but never through one, and must still rest on it.
    private void FindCaught(int bone)
    {
        int parent = _parents[bone];
        if (parent < 0) return;

        // What holds the parent holds everything beyond it: a hand past the wall is on the wrong side of it too.
        for (int i = _caught.Count - 1; i >= 0; i--)
            if (_caught[i].Bone == parent && _caught[i].Through) Mark(bone, _caught[i].Wall, _caught[i].Outward);

        Vector3 from = _bones[parent].worldCenterOfMass;
        Vector3 at = _bones[bone].transform.TransformPoint(_joints[bone].anchor);
        FindWalls(bone, from, at);
        FindWalls(bone, at, _bones[bone].worldCenterOfMass);
    }

    private void FindWalls(int bone, Vector3 from, Vector3 to)
    {
        Vector3 along = to - from;
        float length = along.magnitude;
        if (length < 0.0001f) return;
        int count = Physics.RaycastNonAlloc(from, along / length, Hits, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            // Only what can't be pushed aside: a crate gives way to a limb by itself.
            Rigidbody body = Hits[i].rigidbody;
            if (body != null && !body.isKinematic) continue;
            Vector3 normal = Hits[i].normal;
            if (Mathf.Abs(normal.y) > SideNormalLimit || Hits[i].transform.IsChildOf(_owner)) continue;
            normal.y = 0f;
            Mark(bone, Hits[i].collider, normal.normalized);
        }
    }

    private void Mark(int bone, Collider wall, Vector3 outward)
    {
        foreach (Caught known in _caught)
        {
            if (known.Bone != bone || known.Wall != wall) continue;
            known.Through = true;
            return;
        }
        _caught.Add(new Caught { Bone = bone, Wall = wall, Outward = outward, Through = true });
        DebugLog.Info($"{_owner.name}: {_bones[bone].name} is through {wall.name}, so it passes through it until it is drawn back out.", _owner);
    }

    private bool Overlaps(Caught caught)
    {
        Transform wall = caught.Wall.transform;
        foreach (Collider limb in _colliders[caught.Bone])
            if (Physics.ComputePenetration(limb, limb.transform.position, limb.transform.rotation,
                                           caught.Wall, wall.position, wall.rotation, out _, out _)) return true;
        return false;
    }

    private void SetPassing(Caught caught, bool passing)
    {
        if (caught.Wall == null) return;
        foreach (Collider limb in _colliders[caught.Bone])
            if (Physics.GetIgnoreCollision(limb, caught.Wall) != passing) Physics.IgnoreCollision(limb, caught.Wall, passing);
    }

    // Whether every one of these colliders goes through the other: a wall the limb is caught in, or Ruby after a throw.
    private static bool Passes(Collider[] colliders, Collider other)
    {
        foreach (Collider collider in colliders)
            if (!Physics.GetIgnoreCollision(collider, other)) return false;
        return true;
    }
}
