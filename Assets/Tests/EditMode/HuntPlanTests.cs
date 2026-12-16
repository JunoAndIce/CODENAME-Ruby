using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The guess at where Ruby went (HuntPlan.TryPickAlongHeading): the first ground along her heading out of the fight's
/// sight, not the furthest. Sight is a stand-in predicate here; in play it is HidingPocket.SightTest.
/// </summary>
public class HuntPlanTests
{
    private static readonly Vector3 From = Vector3.zero;
    private static readonly Vector3 East = Vector3.right;

    // A metre apart along her heading, 1 m to 8 m on.
    private static List<Vector3> Line()
    {
        var points = new List<Vector3>();
        for (int x = 1; x <= 8; x++) points.Add(new Vector3(x, 0f, 0f));
        return points;
    }

    [Test]
    public void TakesTheFirstHiddenGroundAhead()
    {
        // A crate's shadow from 3 m to 5 m on; the wall-side ground beyond it is in plain view again.
        bool Seen(Vector3 p) => p.x < 3f || p.x > 5f;
        Assert.IsTrue(HuntPlan.TryPickAlongHeading(Line(), From, East, Seen, out Vector3 best, out bool hidden));
        Assert.IsTrue(hidden);
        Assert.AreEqual(3f, best.x, 1e-4f, "right behind the crate, not the far end of the shadow or the wall beyond");
    }

    [Test]
    public void EverythingInSightTakesTheFurthestAndSaysSo()
    {
        Assert.IsTrue(HuntPlan.TryPickAlongHeading(Line(), From, East, _ => true, out Vector3 best, out bool hidden));
        Assert.IsFalse(hidden, "nothing hidden ahead: she got past reach, and the caller logs it");
        Assert.AreEqual(8f, best.x, 1e-4f);
    }

    [Test]
    public void NoSightTestIsTheFurthestPointRule()
    {
        Assert.IsTrue(HuntPlan.TryPickAlongHeading(Line(), From, East, null, out Vector3 best, out bool hidden));
        Assert.IsFalse(hidden);
        Assert.AreEqual(8f, best.x, 1e-4f);
    }

    [Test]
    public void HiddenGroundOffToTheSideIsNotAhead()
    {
        // Barely ahead and far to the side (scores below zero): hidden, but not where her heading took her.
        var points = Line();
        points.Add(new Vector3(0.5f, 0f, 4f));
        bool Seen(Vector3 p) => p.z == 0f && p.x < 6f;
        Assert.IsTrue(HuntPlan.TryPickAlongHeading(points, From, East, Seen, out Vector3 best, out bool hidden));
        Assert.IsTrue(hidden);
        Assert.AreEqual(new Vector3(6f, 0f, 0f), best);
    }

    [Test]
    public void NothingAheadIsFalse()
    {
        var behind = new List<Vector3> { new Vector3(-2f, 0f, 0f) };
        Assert.IsFalse(HuntPlan.TryPickAlongHeading(behind, From, East, _ => false, out _, out _));
    }
}
