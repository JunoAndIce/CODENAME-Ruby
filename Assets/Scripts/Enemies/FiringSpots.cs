using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where an armed fighter stands to shoot: a spot of their own on rings round a target, so a fight spreads into a loose
/// crossfire instead of everyone closing along one line. The target is Ruby where they know she is (AggroState), or the pocket
/// she hid in when they have no cover round it (EnemyCover). The rings, the rejection rules and the shared score terms are
/// SpotFrame's, as cover's are; what is a firing spot's own is the clear shot, and not cutting the gun's Min Distance circle
/// on the way. A static class with reused buffers: it runs for every armed fighter about once a second, so it allocates
/// nothing. It claims spots in the fight but never walks anyone; its callers do, and ask again when the spot stops making sense.
/// </summary>
public static class FiringSpots
{
    private const float RangeMargin = 1f;         // metres inside the gun's Range for the outer ring, so a spot there is in range
    // A new spot must beat their current one by this, or they stay: near-equal spots flickered. Added, not multiplied, so a
    // score pushed below zero by a mate's line still gets the bonus.
    private const float KeepMargin = 0.4f;
    private const int ShotBudget = 4;             // clear-shot rays per pick: the best few, never every candidate
    // With a must (a no-cover look: the spot has to see ground nobody sees), far more of the best fail, so more are tried.
    // Still bounded: a look is asked once per Cover Patience, not every second.
    private const int MustBudget = 12;

    private struct Candidate
    {
        public Vector3 Spot;
        public float Score;
    }

    private static readonly List<Candidate> Candidates = new();

    /// <summary>
    /// The gun's band, as a distance from the target: from its Min Distance out to Range less the range margin. False
    /// with no gun, so the caller says what applies instead of this inventing one.
    /// </summary>
    public static bool TryGetBand(EnemyController who, out float near, out float far)
    {
        near = far = 0f;
        if (who.Arms == null || who.Arms.HeldGun == null) return false;
        Gun gun = who.Arms.HeldGun;
        near = gun.MinDistance;
        far = Mathf.Max(near, gun.Range - RangeMargin);
        return true;
    }

    /// <summary>
    /// The floor's shared chase field toward Ruby, refreshed: "ground they can reach" while they know where she is. Null when
    /// they stand on no grid or have no player. Only for a pick round her: round a pocket, Fight.PocketReach, or the field
    /// would read where she really is behind the cover.
    /// </summary>
    public static FlowField ChaseReach(EnemyController who)
    {
        if (who.PlayerTransform == null) return null;
        PathGrid grid = PathGrid.At(who.transform.position);
        if (grid == null) return null;
        // Forceful, as Aggro's rule is. It only refreshes when read as a route, so ask it to.
        FlowField field = grid.FieldToward(who.PlayerTransform, PropRule.Forceful);
        field.Refresh(Time.time);
        return field;
    }

    /// <summary>
    /// Picks their spot round target, on the reach field the caller chose for what it knows (ChaseReach round Ruby,
    /// Fight.PocketReach round a pocket): nothing here reads her true position. The pick is claimed in the fight, so nobody
    /// else takes it. False when no candidate is walkable, reachable, untaken and in a clear shot, or reach is null; their
    /// claim is then released and the caller says what applies. avoid is a spot they just failed to reach; side, when given, is
    /// the arc round target they must stand in (a Flanker keeping to theirs). must, when given, is one more test a spot has to
    /// pass beside the clear shot (a no-cover Watcher's look: it sees ground nobody sees now); their current spot is no
    /// candidate then, since the ask is for somewhere new.
    /// </summary>
    public static bool TryPick(EnemyController who, Fight fight, Vector3 target, FlowField reach, out Vector3 spot, Vector3? avoid = null, SpotSide? side = null, System.Predicate<Vector3> must = null)
    {
        spot = default;
        PathGrid grid = PathGrid.At(who.transform.position);
        if (reach == null || grid == null || !grid.Covers(target) || !TryGetBand(who, out float bandNear, out float bandFar))
        {
            fight.Release(who);
            return false;
        }

        // They must be on the field too: ground joined to the target says nothing of whether they can walk to it. A body
        // beside a wall stands in a clearance-blocked cell; TryGetDistance snaps to walkable ground as the agent does.
        // Cut off, they take the no-spot rule on the once-a-second cadence, not four failed walks a second.
        if (!reach.TryGetDistance(who.transform.position, out _))
        {
            fight.Release(who);
            return false;
        }

        SpotFrame.Frame frame = SpotFrame.Begin(who, fight, grid, reach, target, bandNear, bandFar, avoid, side);
        Candidates.Clear();

        bool hasCurrent = fight.TryGetClaim(who, out Vector3 current);
        if (hasCurrent && must == null)
        {
            // Their own spot is a candidate with a bonus, unless it has gone bad: past the band's far side by more
            // than half a spacing (the target has moved), inside the gun's Min Distance (no slack there: they
            // would walk in, be backed away, and walk in again), or no longer reachable.
            float ring = VelocityUtil.FlatDistance(current, target);
            if (InKeepBand(ring, bandNear, bandFar, frame.Spacing * 0.5f) && TryScore(frame, current, keeping: true, out float score))
                Candidates.Add(new Candidate { Spot = current, Score = score + KeepMargin });
        }

        int rings = SpotFrame.RingCount(frame);
        for (int r = 0; r < rings; r++)
        {
            for (int a = 0; a < SpotFrame.Angles; a++)
            {
                Vector3 candidate = SpotFrame.RingPoint(frame, r, rings, a);
                // While the target stands still their current spot is one of these points, and it is already in with its bonus.
                if (hasCurrent && VelocityUtil.FlatDistance(candidate, current) < 0.01f) continue;
                if (TryScore(frame, candidate, keeping: false, out float score))
                    Candidates.Add(new Candidate { Spot = candidate, Score = score });
            }
        }

        // The best few get the ray, in order: a wall between a spot and the target rejects it and the next is tried.
        int budget = must != null ? MustBudget : ShotBudget;
        for (int attempt = 0; attempt < budget; attempt++)
        {
            int best = -1;
            for (int i = 0; i < Candidates.Count; i++)
                if (Candidates[i].Score > float.NegativeInfinity && (best < 0 || Candidates[i].Score > Candidates[best].Score)) best = i;
            if (best < 0) break;

            Candidate pick = Candidates[best];
            if (HasClearShot(who, pick.Spot, target) && (must == null || must(pick.Spot)))
            {
                spot = pick.Spot;
                fight.Claim(who, spot, target);
                return true;
            }
            pick.Score = float.NegativeInfinity;
            Candidates[best] = pick;
        }

        fight.Release(who);
        return false;
    }

    /// <summary>
    /// Whether a spot they hold, at this distance from the target, still counts as in their band: up to half a spacing
    /// past the far side, but never inside the near side, the gun's Min Distance (inside it they are backed away,
    /// so a spot there would loop). One test for both pickers' keep and AggroState's re-pick, so they cannot disagree.
    /// </summary>
    public static bool InKeepBand(float ring, float near, float far, float slack) => ring >= near && ring <= far + slack;

    /// <summary>Whether a straight line at eye height from a spot to the target crosses nothing solid but characters: the rule sight uses.</summary>
    public static bool HasClearShot(EnemyController who, Vector3 spot, Vector3 target)
    {
        Vector3 eye = new(spot.x, who.EyePosition.y, spot.z);
        return who.Vision.HasClearSightFrom(eye, target, who.Player != null ? who.Player.transform : null);
    }

    // What the spot scores, or false when it is rejected outright: SpotFrame's rules, or a walk there that would cut the gun's
    // Min Distance circle round the target.
    private static bool TryScore(in SpotFrame.Frame f, Vector3 spot, bool keeping, out float score)
    {
        score = 0f;
        if (!SpotFrame.Admits(f, spot)) return false;
        // A walk that cuts the gun's Min Distance circle round her would be turned back by backing away: the
        // straight line there must stay outside it. They are already inside it only while backing away, which is
        // not a walk to a spot.
        float gunMin = f.Near;
        if (VelocityUtil.FlatDistance(f.Here, f.Centre) >= gunMin && SpotFrame.DistanceToSegment(f.Centre, f.Here, spot) < gunMin) return false;

        score = SpotFrame.Score(f, spot, keeping);
        return true;
    }
}
