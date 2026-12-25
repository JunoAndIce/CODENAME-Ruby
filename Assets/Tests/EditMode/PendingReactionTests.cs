using NUnit.Framework;
using UnityEngine;

/// <summary>
/// One enemy's reaction while it waits out their Reaction Time (review of searches-without-jobs, finding 1): everyone who
/// heard one gunshot started the Notice beat on the same frame. Each hearer now waits their own pause, carrying on as they
/// were, and a stronger thing heard meanwhile takes the place of the weaker without pushing the reaction back.
/// </summary>
public class PendingReactionTests
{
    private static Incident At(float x, int priority) =>
        new Incident(new Vector3(x, 0f, 0f), StimulusResponse.SearchForProblem, priority);

    [Test]
    public void FirstOfferWaitsItsPause()
    {
        var pending = new PendingReaction();
        Assert.IsTrue(pending.Offer(At(1f, 3), serious: false, now: 1f, pause: 0.5f));
        Assert.IsFalse(pending.TryTakeDue(1.4f, out _), "still within their pause");
        Assert.IsTrue(pending.TryTakeDue(1.5f, out Incident taken));
        Assert.AreEqual(1f, taken.Point.x);
        Assert.IsFalse(pending.IsWaiting, "taking it clears it");
    }

    [Test]
    public void StrongerOfferReplacesWithoutPushingBack()
    {
        var pending = new PendingReaction();
        pending.Offer(At(1f, 3), serious: false, now: 1f, pause: 0.5f);
        Assert.IsTrue(pending.Offer(At(2f, 5), serious: false, now: 1.3f, pause: 0.8f), "a higher priority takes its place");
        Assert.AreEqual(1.5f, pending.DueAt, 1e-5f, "the reaction isn't put off by hearing more");
        Assert.IsTrue(pending.TryTakeDue(1.5f, out Incident taken));
        Assert.AreEqual(2f, taken.Point.x);
    }

    [Test]
    public void WeakerOfferIsLeft()
    {
        var pending = new PendingReaction();
        pending.Offer(At(1f, 5), serious: false, now: 1f, pause: 0.5f);
        Assert.IsFalse(pending.Offer(At(2f, 3), serious: false, now: 1.2f, pause: 0.5f));
        Assert.IsFalse(pending.Offer(At(3f, 5), serious: false, now: 1.2f, pause: 0.5f), "equal isn't stronger");
        pending.TryTakeDue(2f, out Incident taken);
        Assert.AreEqual(1f, taken.Point.x);
    }

    [Test]
    public void SeriousOutranksAnyPriority()
    {
        var pending = new PendingReaction();
        pending.Offer(At(1f, 5), serious: false, now: 1f, pause: 0.5f);
        Assert.IsTrue(pending.Offer(At(2f, 3), serious: true, now: 1.1f, pause: 0.5f));
        Assert.IsFalse(pending.Offer(At(3f, 6), serious: false, now: 1.2f, pause: 0.5f), "a serious thing isn't displaced by a priority");
        pending.TryTakeDue(2f, out Incident taken);
        Assert.AreEqual(2f, taken.Point.x);
    }

    [Test]
    public void DropForgetsIt()
    {
        var pending = new PendingReaction();
        pending.Offer(At(1f, 3), serious: false, now: 1f, pause: 0.5f);
        pending.Drop();
        Assert.IsFalse(pending.IsWaiting);
        Assert.IsFalse(pending.TryTakeDue(5f, out _));
    }
}
