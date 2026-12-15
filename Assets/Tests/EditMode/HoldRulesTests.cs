using NUnit.Framework;
using UnityEngine;

/// <summary>
/// HoldRules, the hold's two pure decisions: who leads the check (the shortest walk among those who can) and how a running
/// check stands (found empty first, then a lead to replace, then looked).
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
}
