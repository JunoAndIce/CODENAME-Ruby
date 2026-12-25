using NUnit.Framework;
using UnityEngine;

// FiringSpots.IsFleeing: whether Ruby is opening the gap on an enemy fast enough that they run her down instead of
// taking a firing spot. Only her speed away from them counts: circling them or closing in is a fight, not a flight.
public class FleeingTests
{
    private static readonly Vector3 Them = Vector3.zero;
    private static readonly Vector3 Her = new(0f, 0f, 5f);
    private const float FleeSpeed = 4f;

    [Test]
    public void RunningStraightAwayIsFleeing() =>
        Assert.IsTrue(FiringSpots.IsFleeing(Them, Her, new Vector3(0f, 0f, 9f), FleeSpeed));

    [Test]
    public void RunningAtThemIsNotFleeing() =>
        Assert.IsFalse(FiringSpots.IsFleeing(Them, Her, new Vector3(0f, 0f, -9f), FleeSpeed));

    [Test]
    public void StandingStillIsNotFleeing() =>
        Assert.IsFalse(FiringSpots.IsFleeing(Them, Her, Vector3.zero, FleeSpeed));

    [Test]
    public void CirclingThemIsNotFleeing() =>
        Assert.IsFalse(FiringSpots.IsFleeing(Them, Her, new Vector3(9f, 0f, 0f), FleeSpeed));

    [Test]
    public void DriftingAwaySlowerThanFleeSpeedIsNotFleeing() =>
        Assert.IsFalse(FiringSpots.IsFleeing(Them, Her, new Vector3(0f, 0f, 2f), FleeSpeed));

    [Test]
    public void RunningAwayAtAnAngleCountsOnlyTheGapItOpens()
    {
        // 9 m/s at 60 degrees off the line away opens the gap at 4.5 m/s; at 70 degrees, about 3.1.
        Vector3 at60 = Quaternion.Euler(0f, 60f, 0f) * new Vector3(0f, 0f, 9f);
        Vector3 at70 = Quaternion.Euler(0f, 70f, 0f) * new Vector3(0f, 0f, 9f);
        Assert.IsTrue(FiringSpots.IsFleeing(Them, Her, at60, FleeSpeed));
        Assert.IsFalse(FiringSpots.IsFleeing(Them, Her, at70, FleeSpeed));
    }

    [Test]
    public void HeightIsIgnored() =>
        Assert.IsTrue(FiringSpots.IsFleeing(Them, Her + Vector3.up * 3f, new Vector3(0f, -20f, 9f), FleeSpeed));
}
