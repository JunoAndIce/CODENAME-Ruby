using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The shape a body collides through, measured on the floor plane (this is a top-down game). The grid marks props
/// with it and the grapple keeps a held body clear of Ruby with it.
/// </summary>
public static class Footprint
{
    // The least a box's most upright axis may line up with vertical (as a cosine) for the box to count as resting on
    // a face rather than tumbling.
    private const float StandingAlignment = 0.94f;

    /// <summary>
    /// Every collider a body collides through right now, into `into` (cleared first): enabled, solid, and under
    /// `root` (usually the body), child bodies included. A limp character collides through its bones, which are child
    /// bodies, rather than its own capsule, so a test of only the body's own colliders would miss them.
    /// </summary>
    public static void SolidColliders(Component root, List<Collider> into)
    {
        root.GetComponentsInChildren(into);
        into.RemoveAll(c => !c.enabled || c.isTrigger);
    }

    /// <summary>How far the colliders reach across the floor from a point: each one's footprint radius plus how far
    /// its centre sits from the point.</summary>
    public static float Reach(List<Collider> colliders, Vector3 from)
    {
        float reach = 0f;
        foreach (Collider collider in colliders)
        {
            Vector3 offset = collider.bounds.center - from;
            offset.y = 0f;
            reach = Mathf.Max(reach, offset.magnitude + Radius(collider));
        }
        return reach;
    }

    /// <summary>
    /// A box's footprint while it rests on a face: its centre, and the two half-axes that lie across the floor (scale
    /// included, flattened). Its up axis is whichever of its own is nearest vertical, so a crate tipped onto its side
    /// still stands on four corners. False while it tumbles, when no axis is near vertical and it has no such footprint.
    /// </summary>
    public static bool BoxFootprint(BoxCollider box, out Vector3 centre, out Vector3 halfA, out Vector3 halfB)
    {
        Transform t = box.transform;
        centre = t.TransformPoint(box.center);
        Vector3 half = box.size * 0.5f;
        Vector3 x = t.TransformVector(new Vector3(half.x, 0f, 0f));
        Vector3 y = t.TransformVector(new Vector3(0f, half.y, 0f));
        Vector3 z = t.TransformVector(new Vector3(0f, 0f, half.z));
        float ux = Upright(x), uy = Upright(y), uz = Upright(z);

        if (uy >= ux && uy >= uz) (halfA, halfB) = (x, z);
        else if (ux >= uz) (halfA, halfB) = (y, z);
        else (halfA, halfB) = (x, y);
        halfA.y = 0f;
        halfB.y = 0f;
        return Mathf.Max(ux, uy, uz) >= StandingAlignment;
    }

    private static float Upright(Vector3 axis)
    {
        float length = axis.magnitude;
        return length > 1e-6f ? Mathf.Abs(axis.y) / length : 0f;
    }

    /// <summary>
    /// How far a collider reaches across the floor from its centre. Primitives are measured from their own shape, so
    /// the answer holds however the body turns about the vertical. Any other shape, a capsule lying down, or a box
    /// mid-tumble has no such radius and is measured by its world bounds, which grow as it turns.
    /// </summary>
    public static float Radius(Collider collider)
    {
        Vector3 scale = collider.transform.lossyScale;
        switch (collider)
        {
            case BoxCollider box when BoxFootprint(box, out _, out Vector3 halfA, out Vector3 halfB):
                return (halfA + halfB).magnitude;
            case CapsuleCollider capsule when capsule.direction == 1:
                return capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            case SphereCollider sphere:
                return sphere.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            default:
                Vector3 extents = collider.bounds.extents;
                return new Vector2(extents.x, extents.z).magnitude;
        }
    }
}
