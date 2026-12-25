using NUnit.Framework;
using UnityEngine;

/// <summary>
/// PickCadence and HeldSpot, the rules AggroState and EnemyCover share for re-picking and standing on a spot. Time doesn't move
/// inside one edit-mode test, so these check the gates and the avoid, not the interval's length.
/// </summary>
public class SpotWalkTests
{
    [Test]
    public void FreshCadenceMayPickAtOnce()
    {
        var picks = new PickCadence();
        Assert.IsTrue(picks.Ready);
        Assert.IsTrue(picks.Scheduled);
        Assert.IsFalse(picks.Asked);
    }

    [Test]
    public void APickSpendsTheAskAndHoldsOffTheNext()
    {
        var picks = new PickCadence();
        picks.Ask();
        Assert.IsNull(picks.Begin());
        Assert.IsFalse(picks.Asked);
        Assert.IsFalse(picks.Ready, "no pick within the repick gap");
        Assert.IsFalse(picks.Scheduled);
    }

    [Test]
    public void AFailedWalkAsksAndAvoidsTheSpot()
    {
        var picks = new PickCadence();
        var spot = new Vector3(1f, 0f, 2f);
        picks.Failed(spot);
        Assert.IsTrue(picks.Asked);
        Assert.AreEqual(spot, picks.Begin());
    }

    [Test]
    public void ResetForgetsTheAvoidedSpot()
    {
        var picks = new PickCadence();
        picks.Failed(Vector3.one);
        picks.Begin();
        picks.Reset(ask: true);
        Assert.IsTrue(picks.Asked);
        Assert.IsTrue(picks.Ready);
        Assert.IsNull(picks.Begin());
    }

    [Test]
    public void TakingTheSameSpotKeepsThemOnIt()
    {
        var held = new HeldSpot();
        Assert.IsTrue(held.Take(Vector3.zero), "the first spot is new");
        held.Arrived();
        Assert.IsFalse(held.Take(new Vector3(0.005f, 0f, 0f)), "the same place again");
        Assert.IsTrue(held.At);
        Assert.IsTrue(held.Take(new Vector3(2f, 0f, 0f)), "a new place");
        Assert.IsFalse(held.At, "they walk to it");
    }

    [Test]
    public void ShovedPastLeaveTheyWalkBack()
    {
        var held = new HeldSpot();
        held.Take(Vector3.zero);
        held.Arrived();
        Assert.IsTrue(held.StillAt(new Vector3(0.9f, 0f, 0f)), "inside the leave distance");
        Assert.IsFalse(held.StillAt(new Vector3(1.1f, 0f, 0f)), "past it");
        Assert.IsFalse(held.StillAt(new Vector3(0.2f, 0f, 0f)), "until a walk arrives again");
    }

    [Test]
    public void ClearForgetsTheSpot()
    {
        var held = new HeldSpot();
        held.Take(Vector3.zero);
        held.Arrived();
        held.Clear();
        Assert.IsFalse(held.Has);
        Assert.IsFalse(held.At);
    }
}
