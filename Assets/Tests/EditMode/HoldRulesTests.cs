using NUnit.Framework;
using UnityEngine;

/// <summary>
/// HoldRules, the hold's pure decisions: who acts on the hold (once taken up, only the board ends it), who leads the check
/// (the shortest walk among those who can), how a running check stands (found empty first, then a lead to replace, then
/// looked), and whether her noise is near the hold.
/// </summary>
public class HoldRulesTests
{
    [Test] public void LeadIsTheShortestWalk() =>
        Assert.AreEqual(1, HoldRules.PickLead(new[] { 9f, 4f, 6f }, new[] { true, true, true }));
    [Test] public void LeadSkipsThoseWhoCannot() =>
        Assert.AreEqual(2, HoldRules.PickLead(new[] { 9f, 4f, 6f }, new[] { true, false, true }));
    [Test] public void NoLeadWhenNobodyCan() =>
        Assert.AreEqual(-1, HoldRules.PickLead(new[] { 4f }, new[] { false }));
    [Test] public void FoundEmptyEndsTheCheckFirst() =>
        Assert.AreEqual(HoldRules.CheckEnd.FoundEmpty, HoldRules.JudgeCheck(true, false, true, true));
    [Test] public void ALeadOutOfTheHoldIsReplaced() =>
        Assert.AreEqual(HoldRules.CheckEnd.NewLead, HoldRules.JudgeCheck(false, false, false, false));
    [Test] public void AFailedWalkIsReplaced() =>
        Assert.AreEqual(HoldRules.CheckEnd.NewLead, HoldRules.JudgeCheck(false, true, true, false));
    [Test] public void AtTheSpotTheyHaveLooked() =>
        Assert.AreEqual(HoldRules.CheckEnd.Looked, HoldRules.JudgeCheck(false, true, false, true));
    [Test] public void OtherwiseTheCheckRuns() =>
        Assert.AreEqual(HoldRules.CheckEnd.Running, HoldRules.JudgeCheck(false, true, false, false));

    // The one sent to where she went down, once the pocket is found empty, dropped from the fight before setting off.
    [Test] public void AGrabbedLeadIsHandedOn() =>
        Assert.IsTrue(HoldRules.HandsOnEmptyPocketLead(foundEmpty: true, wasLead: true, destroyed: false, overridden: true));
    [Test] public void ADestroyedLeadIsHandedOn() =>
        Assert.IsTrue(HoldRules.HandsOnEmptyPocketLead(foundEmpty: true, wasLead: true, destroyed: true, overridden: false));
    [Test] public void ALeadWhoLeftToSearchKeepsTheWalk() =>
        Assert.IsFalse(HoldRules.HandsOnEmptyPocketLead(foundEmpty: true, wasLead: true, destroyed: false, overridden: false));
    [Test] public void AnyoneElseLeavingHandsNothingOn() =>
        Assert.IsFalse(HoldRules.HandsOnEmptyPocketLead(foundEmpty: true, wasLead: false, destroyed: false, overridden: true));
    [Test] public void BeforeThePocketIsFoundEmptyThereIsNoWalkToHandOn() =>
        Assert.IsFalse(HoldRules.HandsOnEmptyPocketLead(foundEmpty: false, wasLead: true, destroyed: false, overridden: true));

    [Test] public void NoiseWithinReachIsNear() =>
        Assert.IsTrue(HoldRules.NoiseNearPocket(new Vector3(2, 0, 0), Vector3.zero, 3f, null, null));
    [Test] public void NoiseInTheSameRoomIsNearPastReach()
    {
        var room = new GameObject("Office").AddComponent<Room>();
        Assert.IsTrue(HoldRules.NoiseNearPocket(new Vector3(6, 0, 0), Vector3.zero, 3f, room, room));
        Object.DestroyImmediate(room.gameObject);
    }
    [Test] public void NoiseInAnotherRoomPastReachIsElsewhere()
    {
        var a = new GameObject("A").AddComponent<Room>();
        var b = new GameObject("B").AddComponent<Room>();
        Assert.IsFalse(HoldRules.NoiseNearPocket(new Vector3(6, 0, 0), Vector3.zero, 3f, b, a));
        Object.DestroyImmediate(a.gameObject); Object.DestroyImmediate(b.gameObject);
    }
    [Test] public void InNoRoomOnlyReachCounts() =>
        Assert.IsFalse(HoldRules.NoiseNearPocket(new Vector3(6, 0, 0), Vector3.zero, 3f, null, null));

    // ActsOnHold(fightHolds, inAggro, knownByFact, takenUp, pendingIt)
    [Test] public void ThoseWhoKnowOfItTakeItUp() =>
        Assert.IsTrue(HoldRules.ActsOnHold(true, true, true, false, false));
    [Test] public void ThoseWhoDontKnowOfItHunt() =>
        Assert.IsFalse(HoldRules.ActsOnHold(true, true, false, false, false));
    [Test] public void AHoldTakenUpOutlivesANewerFactOfTheirs() =>
        Assert.IsTrue(HoldRules.ActsOnHold(true, true, false, true, false));
    [Test] public void APauseForTheHoldOutlivesANewerFactOfTheirs() =>
        Assert.IsTrue(HoldRules.ActsOnHold(true, true, false, false, true));
    [Test] public void NoPocketEndsAHoldTakenUp() =>
        Assert.IsFalse(HoldRules.ActsOnHold(false, true, true, true, true));
    [Test] public void LeavingAggroEndsAHoldTakenUp() =>
        Assert.IsFalse(HoldRules.ActsOnHold(true, false, true, true, true));

    // ClosedIn(holders, closedIn, anyPending, lastClosedIn, now, beat)
    [Test] public void AllClosedInABeatAgoSendsTheCheck() =>
        Assert.IsTrue(HoldRules.ClosedIn(3, 3, false, 10f, 11f, 1f));
    [Test] public void TheLastToCloseInHoldsItForTheBeat() =>
        Assert.IsFalse(HoldRules.ClosedIn(3, 3, false, 10f, 10.5f, 1f));
    [Test] public void OneStillWalkingHoldsItBack() =>
        Assert.IsFalse(HoldRules.ClosedIn(3, 2, false, 10f, 20f, 1f));
    [Test] public void OneStillInTheirPauseHoldsItBack() =>
        Assert.IsFalse(HoldRules.ClosedIn(2, 2, true, 10f, 20f, 1f));
    [Test] public void NobodyHoldingIsNotClosedIn() =>
        Assert.IsFalse(HoldRules.ClosedIn(0, 0, false, 0f, 20f, 1f));
}
