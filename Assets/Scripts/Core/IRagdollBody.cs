using UnityEngine;

/// <summary>The seam between a character and how its body ragdolls (SkeletonRagdollBody, on a rigged skeleton).</summary>
public interface IRagdollBody
{
    bool IsSettled { get; }

    /// <summary>Tumbling under physics, not standing, held or at rest.</summary>
    bool IsRagdolling { get; }

    void Ragdoll(Vector3 launchVelocity);

    /// <summary>An impulse (kg·m/s) landing at a world point on a ragdolling body, such as a bullet's. Ignored otherwise.</summary>
    void ApplyHit(Vector3 impulse, Vector3 point);

    /// <summary>
    /// Hung on the chain, alive or dead: the capsule stands where the body lies, colliding at the body's full weight,
    /// for the rope to move, and the limp body hangs from it by the chest, arms at its sides. Ragdoll and Recover end it.
    /// </summary>
    void Hold();

    /// <summary>
    /// Laid to rest (a settled corpse): frozen where it lies, colliders made triggers so nothing
    /// collides with it. Ragdoll, Hold and Recover all bring it back.
    /// </summary>
    void Rest();

    /// <summary>Stood up where its body lies, on the ground under its pelvis, keeping the way the root faces.</summary>
    void Recover();

    /// <summary>
    /// Stood up at this point (its x and z, on the ground found under it) and turned to this facing's yaw: a get-up
    /// clip picked for how the body lies starts where the body is, so the character it stands up is placed for it.
    /// </summary>
    void Recover(Vector3 position, Quaternion facing);
}
