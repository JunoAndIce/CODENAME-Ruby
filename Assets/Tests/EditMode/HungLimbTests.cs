using NUnit.Framework;
using UnityEngine;

// SkeletonRagdollBody's rules for a body hung on the chain: a limb trails the capsule no faster than its limit, so it
// can't whip round at several times the body's speed; and each arm bone turns toward its target (the body's down for
// the upper arm, the upper arm's line for the forearm), so the arms hang at the sides at attention.
public class HungLimbTests
{
    [Test]
    public void ALimbWithinTheLimitKeepsItsVelocity()
    {
        Vector3 v = SkeletonRagdollBody.TrailingVelocity(new Vector3(13f, 0f, 0f), carried: new Vector3(10f, 0f, 0f), limit: 6f);
        Assert.AreEqual(13f, v.x, 1e-4f);
    }

    [Test]
    public void ALimbPastTheLimitIsCappedRelativeToTheCapsule()
    {
        // 76 m/s against a capsule moving at 30: capped to 36, the same way it was going.
        Vector3 v = SkeletonRagdollBody.TrailingVelocity(new Vector3(76f, 0f, 0f), carried: new Vector3(30f, 0f, 0f), limit: 6f);
        Assert.AreEqual(36f, v.x, 1e-4f);
    }

    [Test]
    public void TheCapKeepsTheDirectionOfTheLimbsOwnMotion()
    {
        Vector3 v = SkeletonRagdollBody.TrailingVelocity(new Vector3(0f, 0f, -20f), carried: Vector3.zero, limit: 6f);
        Assert.AreEqual(new Vector3(0f, 0f, -6f), v);
    }

    [Test]
    public void AnArmStraightOutTurnsANinetyDegreeTurnDown()
    {
        Vector3 turn = SkeletonRagdollBody.TurnToward(Vector3.right, Vector3.down);
        Assert.AreEqual(Mathf.PI / 2f, turn.magnitude, 1e-4f);
        Vector3 turned = Quaternion.AngleAxis(turn.magnitude * Mathf.Rad2Deg, turn.normalized) * Vector3.right;
        Assert.Less((turned - Vector3.down).magnitude, 1e-4f);
    }

    [Test]
    public void AnArmAlreadyAtTheSideDoesNotTurn() =>
        Assert.AreEqual(Vector3.zero, SkeletonRagdollBody.TurnToward(Vector3.down, Vector3.down));
}
