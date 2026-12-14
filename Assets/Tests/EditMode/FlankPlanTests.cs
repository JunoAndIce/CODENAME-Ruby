using NUnit.Framework;

/// <summary>
/// FlankPlan, the arcs a pinching Flanker's cover pick keeps to. The case that broke in play (2026-11-28): Enemy (15), dealt the
/// side at 270°, settled after one hop at about 302° and never moved again, because the stand they held stayed in the arc and won
/// every pick on Keep Margin.
/// </summary>
public class FlankPlanTests
{
    private const float Side = -90f;        // 270°
    private const float Settled = -58f;     // about 302°: one full hop round, 32° short

    [Test]
    public void SettledShortOfTheirSideLeavesTheStandTheyHoldOut()
    {
        FlankPlan plan = FlankPlan.For(Settled, Side, settled: true);
        Assert.IsTrue(plan.MovingOn);
        Assert.IsFalse(plan.Hop.Contains(Settled), "the stand they hold must be out of the hop, or it wins on Keep Margin");
        Assert.IsTrue(plan.Hop.Contains(Side), "their side, a ring angle, must be in the last hop");
        Assert.AreEqual(Side, plan.Bearing, 0.01f);
    }

    [Test]
    public void WalkingToAStandKeepsWhereTheyAreInTheHop()
    {
        FlankPlan plan = FlankPlan.For(Settled, Side, settled: false);
        Assert.IsFalse(plan.MovingOn);
        Assert.IsTrue(plan.Hop.Contains(Settled), "the spot they walk to is near where they stand: dropping it would turn every walk round");
        Assert.IsTrue(plan.Hop.Contains(Side));
    }

    [Test]
    public void OnTheirSideNothingBehindCanCallThemBack()
    {
        FlankPlan plan = FlankPlan.For(Side + 5f, Side, settled: true);
        Assert.IsFalse(plan.MovingOn);
        Assert.IsNull(plan.WayRound);
        Assert.IsTrue(plan.Hop.Contains(Side));
        Assert.IsTrue(plan.Hop.Contains(Side + 5f), "where they stand on their side stays in");
        Assert.IsFalse(plan.Hop.Contains(Settled), "the cover they left short of their side must not call them back to it");
        Assert.IsFalse(plan.Hop.Contains(Side + 22.5f), "the neighbouring ring angle is short of their side");
    }

    [Test]
    public void NoArcReachesFartherPastTheirSideThanSideSlack()
    {
        foreach (bool settled in new[] { true, false })
        {
            FlankPlan plan = FlankPlan.For(Settled, Side, settled);
            Assert.IsFalse(plan.Hop.Contains(Side - FlankPlan.SideSlack - 1f), "overshooting leaves them short the other way");
            Assert.IsFalse(plan.WayRound.Value.Contains(Side - FlankPlan.SideSlack - 1f));
            Assert.IsTrue(plan.WayRound.Value.Contains(Side));
        }
    }

    [Test]
    public void ALongWayRoundGoesAHopAtATime()
    {
        const float here = 40f;   // 130° short of 270°
        FlankPlan plan = FlankPlan.For(here, Side, settled: true);
        Assert.AreEqual(here - FlankPlan.FlankStep, plan.Bearing, 0.01f);
        Assert.IsFalse(plan.Hop.Contains(Side), "the far side is more than a hop away");
        Assert.IsTrue(plan.Hop.Contains(here - 22.5f), "the next ring angle round is in the hop");
        Assert.IsFalse(plan.Hop.Contains(here), "settled, the stand they hold is out");
        Assert.IsTrue(plan.WayRound.Value.Contains(Side));
    }

    [Test]
    public void WorksAcrossTheWrapAt180()
    {
        // Standing at 170°, dealt -150° (210°): 40° the short way, through 180°.
        FlankPlan plan = FlankPlan.For(170f, -150f, settled: true);
        Assert.AreEqual(40f, plan.ShortBy, 0.01f);
        Assert.IsTrue(plan.Hop.Contains(-150f));
        Assert.IsTrue(plan.Hop.Contains(-170f), "the arc runs through 180°, not the long way round");
        Assert.IsFalse(plan.Hop.Contains(170f));
    }
}
