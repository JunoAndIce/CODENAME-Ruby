using UnityEngine;

/// <summary>
/// A pinching Flanker's arcs for one cover pick (EnemyCover.Pick), worked out from the side they stand on and the side they were
/// dealt (CoverRoles.CanPinch), both in degrees round the pocket's centre (SpotFrame.BearingOf). Cover to cover: each pick asks a
/// side at most Flank Step round from where they stand, toward theirs, so they work round in hops (whoever stands still holding her
/// down) instead of one long walk across her line of fire. The hop is a hard arc, not just a pull: scored only, a well-placed spot
/// on the far side outscored every one on theirs and the pair ended up side by side.
/// <list type="bullet">
/// <item>On their side (within SideSlack of it): the arc is their side, so nothing behind can call them back.</item>
/// <item>Walking to a stand short of it: the arc runs from Flank Slack behind where they stand, so the spot they walk to stays in it.</item>
/// <item>Settled short of it: the arc starts SideSlack past where they stand, so the stand they hold is out of it and they must
/// move on. Kept as the incumbent, it beat every stand further round on Keep Margin and nearness whenever the hop left was under
/// about 45°, which the last hop nearly always is: Flankers stopped one hop short and the pocket never closed (found in play,
/// 2026-11-28).</item>
/// </list>
/// Never more than SideSlack past their side, or overshooting would leave them short the other way.
/// </summary>
public readonly struct FlankPlan
{
    public const float FlankStep = 60f;    // a hop asks a side at most this many degrees round from theirs: cover to cover, not one walk across
    public const float FlankSlack = 20f;   // how far behind where they stand a stand may lie while they walk to one: a ring step (22.5°) always fits
    /// <summary>
    /// Within this of their dealt side a Flanker is on it: half the picker's ring step, so the one ring angle in it is the side
    /// itself (CanPinch deals ring angles). Also how far past it a stand may lie, so they never overshoot.
    /// </summary>
    public const float SideSlack = 180f / SpotFrame.Angles;

    /// <summary>The side the pick pulls toward: the end of this hop.</summary>
    public readonly float Bearing;
    /// <summary>The arc a stand must lie in for this pick.</summary>
    public readonly SpotSide Hop;
    /// <summary>The whole way round to their side, for a firing spot when the hop has none. Null on their side, where it is the hop.</summary>
    public readonly SpotSide? WayRound;
    /// <summary>Degrees between where they stand and their side.</summary>
    public readonly float ShortBy;
    /// <summary>Settled short of their side, so the stand they hold is left out and they must move on.</summary>
    public readonly bool MovingOn;

    private FlankPlan(float bearing, SpotSide hop, SpotSide? wayRound, float shortBy, bool movingOn)
    {
        Bearing = bearing;
        Hop = hop;
        WayRound = wayRound;
        ShortBy = shortBy;
        MovingOn = movingOn;
    }

    /// <summary>The plan for a Flanker standing at bearing `here` with their side at `side`; `settled` is EnemyCover.InPlace.</summary>
    public static FlankPlan For(float here, float side, bool settled)
    {
        float toSide = Mathf.DeltaAngle(here, side);
        float shortBy = Mathf.Abs(toSide);
        if (shortBy <= SideSlack) return new FlankPlan(side, new SpotSide(side, SideSlack), null, shortBy, false);

        float dir = Mathf.Sign(toSide);
        float hopSpan = Mathf.Min(shortBy, FlankStep);
        float start = settled ? SideSlack : -FlankSlack;
        float end = Mathf.Min(hopSpan + FlankSlack, shortBy + SideSlack);
        return new FlankPlan(here + dir * hopSpan, ArcFrom(here, dir, start, end), ArcFrom(here, dir, start, shortBy + SideSlack), shortBy, settled);
    }

    // The arc from `start` to `end` degrees round from `from` in direction `dir` (+1 or -1).
    private static SpotSide ArcFrom(float from, float dir, float start, float end) =>
        new(from + dir * (start + end) * 0.5f, (end - start) * 0.5f);
}
