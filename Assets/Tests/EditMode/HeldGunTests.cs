using NUnit.Framework;
using UnityEngine;

/// <summary>How a gun sits in a hand: its grip on the palm whatever its shape, and the wrist pointing the barrel.</summary>
public class HeldGunTests
{
    private static readonly Pose Palm = new(new Vector3(3f, 1.2f, -4f), Quaternion.Euler(20f, 130f, -65f));

    // Guns of different shapes, picked up from anywhere, all land with the grip on the palm.
    [TestCase(0f, 0f, 0f, 0f, 0f, 0f)]
    [TestCase(0f, -0.08f, -0.1f, 0f, 0f, 0f)]
    [TestCase(0.02f, -0.15f, -0.4f, 0f, 90f, 0f)]
    [TestCase(-0.1f, 0.3f, 0.2f, 30f, -70f, 15f)]
    public void AnyGunIsHeldByItsGrip(float x, float y, float z, float pitch, float yaw, float roll)
    {
        var gun = new Pose(new Vector3(-7f, 0.1f, 2f), Quaternion.Euler(80f, 12f, 200f));
        var gripInGun = new Pose(new Vector3(x, y, z), Quaternion.Euler(pitch, yaw, roll));

        Pose seated = Gun.SeatPose(gun, gripInGun.GetTransformedBy(gun), Palm);

        Pose grip = gripInGun.GetTransformedBy(seated);
        Assert.Less(Vector3.Distance(grip.position, Palm.position), 0.001f, "the grip is off the palm");
        Assert.Less(Quaternion.Angle(grip.rotation, Palm.rotation), 0.1f, "the grip is turned off the palm");
    }

    // However the clip has swung the wrist, turning it to the wanted barrel points the palm there, and the palm (and the
    // gun in it) keeps its place in the hand.
    [TestCase(0f, 0f, 0f)]
    [TestCase(40f, -120f, 75f)]
    [TestCase(-85f, 30f, 170f)]
    public void TheWristPointsTheBarrel(float pitch, float yaw, float roll)
    {
        Quaternion hand = Quaternion.Euler(pitch, yaw, roll);
        Quaternion palmInHand = Quaternion.Euler(290f, 177f, 269f);
        Quaternion barrel = Quaternion.Euler(35f, 60f, 0f);

        Quaternion turned = CharacterAnimator.WristFor(hand, hand * palmInHand, barrel);

        Assert.Less(Quaternion.Angle(turned * palmInHand, barrel), 0.1f);
    }

    [Test]
    public void ACarryBlendsFromOnePoseToTheOther()
    {
        var ready = new WeaponPoses.Carry { Hand = Vector3.up, Barrel = new Vector3(30f, 0f, 0f), ArmWeight = 1f };
        var atEase = new WeaponPoses.Carry { Hand = Vector3.zero, Barrel = new Vector3(80f, 0f, 0f), ArmWeight = 0.5f };

        WeaponPoses.Carry half = WeaponPoses.Carry.Blend(ready, atEase, 0.5f);

        Assert.AreEqual(0.5f, half.Hand.y, 0.001f);
        Assert.AreEqual(55f, half.Barrel.x, 0.1f);
        Assert.AreEqual(0.75f, half.ArmWeight, 0.001f);
    }
}
