using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// What an officer does in the fight round Ruby's hiding place (spec 2026-11-25-crate-fight, 5: tactics by headcount).
/// None: unarmed, or not yet dealt in. Watcher: the lone officer, who holds her down from the far half of their gun's band
/// and never charges. Holder: in cover, firing at the pocket and reloading, taking no part in any pinch or peek. The pair's
/// roles: two Flankers pinch the pocket, each working round to a side; when it can't be pinched, the Charger rushes its corner
/// while the Coverer holds her down, then peeks.
/// </summary>
public enum CoverRole { None, Watcher, Holder, Flanker, Charger, Coverer }

/// <summary>
/// The role dealer, a static class like HuntAssigner: it counts the fight's able members and hands out roles by headcount,
/// writing them into the Fight (SetRole). FightBoard decides when to deal, damped against shuffling; this decides what each
/// officer gets. It never moves anyone: each officer's EnemyCover reads their role the next time they pick cover.
/// </summary>
public static class CoverRoles
{
    private struct Walker
    {
        public EnemyController Who;
        public float Walk;
    }

    // The pinch test. The sides of the pocket are the spot picker's own angles (SpotFrame.Angles), so an open side is one the picker
    // has a stand on; the walk round to one is tried every ArcStep degrees along their ring, and up to ArcWidenings - 1 metres wider
    // (a crate on the arc is walked round on its outside), never narrower.
    private const int Sides = SpotFrame.Angles;
    private const float SideStep = 360f / SpotFrame.Angles;
    private const float ArcStep = 5f;
    private const int ArcWidenings = 3;

    private static readonly List<EnemyController> Able = new();
    private static readonly List<EnemyController> Pinned = new();
    private static readonly List<Walker> Walkers = new();
    private static readonly List<float> Angles = new();
    private static readonly List<float> Used = new();
    private static readonly bool[] OpenA = new bool[Sides];
    private static readonly bool[] OpenB = new bool[Sides];

    /// <summary>
    /// The members who count toward the headcount, into `into` (cleared first), and how many: in Aggro, armed, not provoked and
    /// still blind to her, knowing the pocket (HidingPocket.KnownBy: no psychic headcount), and within their gun's Range of its
    /// centre, already walking to cover round it, or holding it (EnemyCover.HoldsPocket: they took up the hold after their
    /// pause). Holding counts however far off they stand (the user's ruling, 2026-11-26): counted only in range or with cover,
    /// an officer with neither cover nor a firing spot that sees in stood out of range, gun down, never able, so never dealt a
    /// role, and three officers round a hiding place played it as one lone Watcher while nobody went to look. Counted, the pair's
    /// Charger walks in and checks. Unarmed holders take cover with no role, so they aren't here.
    /// </summary>
    public static int CountAble(Fight fight, List<EnemyController> into)
    {
        into.Clear();
        HidingPocket pocket = fight.Pocket;
        if (pocket == null) return 0;

        Vector3 centre = pocket.Centre;
        foreach (EnemyController member in fight.MemberList)
        {
            if (member == null || member.Health.IsDead || member.CurrentState is not AggroState) continue;
            if (!member.IsArmed || member.ProvokedUnseen || !pocket.KnownBy(member)) continue;
            if (!member.Arms.InRange(centre) && !member.Cover.HasCover && !member.Cover.HoldsPocket) continue;
            into.Add(member);
        }
        return into.Count;
    }

    /// <summary>
    /// Deals the able members their roles for the pocket the fight holds, replacing every role but a charging pair's while two or
    /// more are able (a charge under way is never dealt again unless the charger is the one lost). One: the Watcher, a pair's survivor
    /// included, Charger or not (the user: "survivor backs off and plays it like a lone"). Two or more: the two with the shortest
    /// walks to the pocket are the pair, who pinch it if they can (CanPinch) and double-peek it if not, the shorter walk the Charger;
    /// a kept Charger keeps their Coverer while able, else takes the shortest walk of the rest. Of three or more, the longest walk is the Holder,
    /// and from four on the extras ask cover on a side that nobody watches. Logged, so a deal can be read back.
    /// </summary>
    public static void Deal(Fight fight, Intel intel)
    {
        HidingPocket pocket = fight.Pocket;
        if (pocket == null)
        {
            Debug.LogWarning($"{fight} was asked to deal roles while holding no pocket: nobody gets one (a caller that skipped the check).");
            return;
        }

        CountAble(fight, Able);
        int before = fight.DealtCount;
        EnemyController charging = null;
        EnemyController covering = null;
        foreach (KeyValuePair<EnemyController, CoverRole> held in fight.Roles)
        {
            if (held.Key == null || !Able.Contains(held.Key)) continue;
            if (held.Value == CoverRole.Charger) charging = held.Key;
            else if (held.Value == CoverRole.Coverer) covering = held.Key;
        }
        // A charge under way keeps its pair: the Charger, and the Coverer while they are able, so an arrival can't swap the gun
        // covering it. Down to one, nothing is kept: the survivor backs off (the recount).
        Pinned.Clear();
        if (charging != null && Able.Count >= 2)
        {
            Pinned.Add(charging);
            if (covering != null) Pinned.Add(covering);
        }
        fight.BeginDeal(pocket.HoldId, Able.Count, Pinned);
        foreach (EnemyController pinned in Pinned) Able.Remove(pinned);
        EnemyController keptCharger = Pinned.Count > 0 ? charging : null;
        bool keptCoverer = Pinned.Count > 1;

        int count = Able.Count;
        if (count == 0 && keptCharger == null)
        {
            DebugLog.Info($"{fight} deals no roles for the pocket at {pocket.Fact.Position}: nobody in it is able to hold it ({fight.Count} in the fight; able means armed, in Aggro, not provoked, knowing the pocket, and in range of it or walking to cover).", intel);
            return;
        }

        if (count == 1 && keptCharger == null)
        {
            EnemyController lone = Able[0];
            fight.SetRole(lone, CoverRole.Watcher);
            WarnPatience(fight, lone, intel);
            if (before >= 2)
                DebugLog.Info($"{fight}'s pair is down to one for the pocket at {pocket.Fact.Position}: {lone.name} is the Watcher now{(lone == charging ? ", their charge given up" : "")}, and backs off to cover in the far half of their band to play it alone.", intel);
            else
                DebugLog.Info($"{fight} deals roles for the pocket at {pocket.Fact.Position}: {lone.name} is the Watcher (one able of {fight.Count} in the fight).", intel);
            return;
        }

        // Walks by the pocket's own reach (Fight.PocketReach): the walk they would take to it. Never the chase field toward her,
        // which floods from where she really is: hidden, she may not be in the pocket at all. Cut off from it, they have the longest
        // walk of all.
        FlowField reach = fight.PocketReach(pocket);
        if (reach == null && fight.FirstWarning("no floor for the walk"))
            Debug.LogWarning($"{fight} has no reach round the pocket (no floor, or no ground at its origin: see the warning before), so the walks to it can't be measured: every walk counts as the longest, and the roles go by chance (said once per fight).", intel);
        Walkers.Clear();
        foreach (EnemyController member in Able)
        {
            float walk = reach != null && reach.TryGetDistance(member.transform.position, out float metres) ? metres : float.PositiveInfinity;
            Walkers.Add(new Walker { Who = member, Walk = walk });
        }
        // Shortest first: the pair is its start and the Holder its end.
        Walkers.Sort((a, b) => a.Walk.CompareTo(b.Walk));

        int pairTaken;
        bool pinch = false;
        if (keptCharger != null)
        {
            // A kept Charger whose Coverer was lost takes the shortest walk of the rest as their new one.
            if (keptCoverer) pairTaken = 0;
            else
            {
                fight.SetRole(Walkers[0].Who, CoverRole.Coverer);
                pairTaken = 1;
            }
        }
        else
        {
            EnemyController a = Walkers[0].Who;
            EnemyController b = Walkers[1].Who;
            pinch = CanPinch(fight, a, b, out float bearingA, out float bearingB);
            if (pinch)
            {
                fight.SetRole(a, CoverRole.Flanker, bearingA);
                fight.SetRole(b, CoverRole.Flanker, bearingB);
            }
            else
            {
                // The shorter walk to the pocket rushes its corner: the corner is beside it, so the shorter walk to one is the shorter to the other.
                fight.SetRole(a, CoverRole.Charger);
                fight.SetRole(b, CoverRole.Coverer);
            }
            pairTaken = 2;
        }

        // The longest walk holds; the extras between (four or more) hold too, and ask cover on sides nobody watches.
        int firstExtra = pairTaken;
        int lastExtra = Walkers.Count - 2;
        for (int i = pairTaken; i < Walkers.Count; i++) fight.SetRole(Walkers[i].Who, CoverRole.Holder);
        bool spread = lastExtra >= firstExtra && SpreadBearings(fight, pocket, firstExtra, lastExtra, intel);

        DebugLog.Info(Describe(fight, pocket, keptCharger, pinch, spread, intel), intel);
    }

    /// <summary>
    /// Whether two officers can pinch the pocket (spec 5, "Can she be pinched?"), and the side each works round to, in degrees round
    /// its centre (SpotFrame.BearingOf). True when each has an open side, at least Pinch Angle (Intel) apart: one where a spot within
    /// their gun's band is walkable, on the pocket's reach and sees into the pocket (cover or, failing that, a firing spot: the picker
    /// takes cover once they are there), and which they can walk round to without stepping inside their ring (their distance from the
    /// pocket kept within the band, so never inside their gun's Min Distance). Of the pairs of open sides, the least walking round,
    /// each officer taking the side nearer them: they never cross over. Sampled, not routed: the sides at the picker's angles and rings
    /// (SpotFrame.RingPoint), so a side found open is one the picker can stand on, and the walk along an arc, which is how they go there
    /// (cover to cover, a step at a time). The angles' spacing rounds Pinch Angle up to the next whole step. False, with the bearings zero, otherwise.
    /// </summary>
    public static bool CanPinch(Fight fight, EnemyController a, EnemyController b, out float bearingA, out float bearingB)
    {
        bearingA = bearingB = 0f;
        HidingPocket pocket = fight.Pocket;
        if (pocket == null) return false;
        if (a.Intel == null)
        {
            // Every enemy finds the scene's Intel in Start and a fight has none without it: this is a hole, and it says so.
            if (fight.FirstWarning("pinch without intel"))
                Debug.LogWarning($"{fight}: {a.name} has no Intel to read Pinch Angle from, so the pair can't be judged for a pinch and double-peek instead (said once per fight).", a);
            return false;
        }
        // No floor or no reach: PocketReach has said why, and nobody can walk round to a side.
        FlowField reach = fight.PocketReach(pocket);
        PathGrid grid = fight.Floor;
        if (reach == null || grid == null) return false;
        if (!OpenSides(a, pocket, grid, reach, OpenA, out float hereA) || !OpenSides(b, pocket, grid, reach, OpenB, out float hereB)) return false;

        float pinchAngle = a.Intel.PinchAngle;
        float best = float.PositiveInfinity;
        for (int i = 0; i < Sides; i++)
        {
            if (!OpenA[i]) continue;
            float sideA = i * SideStep;
            for (int j = 0; j < Sides; j++)
            {
                if (!OpenB[j]) continue;
                float sideB = j * SideStep;
                if (Mathf.Abs(Mathf.DeltaAngle(sideA, sideB)) < pinchAngle) continue;
                float walk = Mathf.Abs(Mathf.DeltaAngle(hereA, sideA)) + Mathf.Abs(Mathf.DeltaAngle(hereB, sideB));
                // Each takes the side nearer them: the two sides swapped would be the shorter walk, and they would cross over.
                if (walk > Mathf.Abs(Mathf.DeltaAngle(hereA, sideB)) + Mathf.Abs(Mathf.DeltaAngle(hereB, sideA))) continue;
                if (walk >= best) continue;
                best = walk;
                bearingA = sideA;
                bearingB = sideB;
            }
        }
        if (!float.IsInfinity(best)) return true;
        bearingA = bearingB = 0f;
        return false;
    }

    // The sides of the pocket an officer could pinch from, into open, and the side they stand on now. The walk round is tested
    // first, since it is cheap; only sides they can walk round to get rays. False with no gun (no band).
    private static bool OpenSides(EnemyController who, HidingPocket pocket, PathGrid grid, FlowField reach, bool[] open, out float here)
    {
        Vector3 centre = pocket.Centre;
        Vector3 position = who.transform.position;
        here = SpotFrame.BearingOf(position, centre);
        System.Array.Clear(open, 0, open.Length);
        if (!FiringSpots.TryGetBand(who, out float near, out float far)) return false;

        float ring = Mathf.Clamp(VelocityUtil.FlatDistance(position, centre), near, far);
        // The picker's frame, for its rings only: SpotFrame.Begin also collects the fight mates, which a pinch test has no use for.
        var frame = new SpotFrame.Frame { Who = who, Grid = grid, Reach = reach, Centre = centre, Here = position, Near = near, Far = far, Spacing = who.SpotSpacing };
        for (int s = 0; s < Sides; s++)
            open[s] = WalkRoundOpen(grid, centre, position.y, here, s * SideStep, ring) && SeesFromSide(pocket, frame, s);
        return true;
    }

    // Whether the arc from one side to another, the shorter way round, is walkable at the ring or a little wider at each step.
    private static bool WalkRoundOpen(PathGrid grid, Vector3 centre, float y, float from, float to, float ring)
    {
        float turn = Mathf.DeltaAngle(from, to);
        int steps = Mathf.CeilToInt(Mathf.Abs(turn) / ArcStep);
        for (int i = 1; i <= steps; i++)
        {
            float angle = from + turn * i / steps;
            bool open = false;
            for (int w = 0; w < ArcWidenings && !open; w++) open = SpotFrame.IsWalkableAt(grid, OnRing(centre, y, angle, ring + w));
            if (!open) return false;
        }
        return true;
    }

    // Whether one of the picker's candidates on that side (angle step `side`, any ring) is ground they could stand on that sees
    // into the pocket.
    private static bool SeesFromSide(HidingPocket pocket, in SpotFrame.Frame frame, int side)
    {
        int rings = SpotFrame.RingCount(frame);
        for (int r = 0; r < rings; r++)
        {
            Vector3 spot = SpotFrame.RingPoint(frame, r, rings, side);
            if (!SpotFrame.IsWalkableAt(frame.Grid, spot) || !frame.Reach.TryGetDistance(spot, out _)) continue;
            if (CoverSpots.SeesPocket(frame.Who, spot, pocket)) return true;
        }
        return false;
    }

    // A point round the centre at a bearing (SpotFrame.BearingOf's convention) and a distance, at height y.
    private static Vector3 OnRing(Vector3 centre, float y, float degrees, float radius)
    {
        float a = degrees * Mathf.Deg2Rad;
        return new Vector3(centre.x + Mathf.Cos(a) * radius, y, centre.z + Mathf.Sin(a) * radius);
    }

    // Each extra Holder is asked for the side of the pocket farthest from the sides already taken, among the exits nobody
    // watches (so the exit nobody sees gets a gun on it); the sides already taken are the Flankers' dealt sides and where the
    // other officers stand now. False, said, when every exit is watched or there is none: they ask cover anywhere, which is a
    // stated rule and not a fault.
    private static bool SpreadBearings(Fight fight, HidingPocket pocket, int firstExtra, int lastExtra, Intel intel)
    {
        // The ways out past reach cost rays to watch; a deal is rare, and the extras need to know.
        pocket.WatchExits();
        Vector3 centre = pocket.Centre;
        Angles.Clear();
        foreach (PocketExit exit in pocket.Exits)
            if (!exit.Watched) Angles.Add(SpotFrame.BearingOf(exit.Cell, centre));
        if (Angles.Count == 0)
        {
            DebugLog.Info($"{fight}: every way out of the pocket at {pocket.Fact.Position} is watched (or it has none), so the extras take cover on any side.", intel);
            return false;
        }

        Used.Clear();
        foreach (EnemyController kept in Pinned) Used.Add(SpotFrame.BearingOf(kept.transform.position, centre));
        for (int i = 0; i < Walkers.Count; i++)
        {
            if (i >= firstExtra && i <= lastExtra) continue;
            EnemyController who = Walkers[i].Who;
            Used.Add(fight.TryGetBearing(who, out float dealt) ? dealt : SpotFrame.BearingOf(who.transform.position, centre));
        }
        for (int i = firstExtra; i <= lastExtra; i++)
        {
            float best = float.NegativeInfinity;
            float bestAngle = Angles[0];
            foreach (float angle in Angles)
            {
                float gap = 360f;
                foreach (float used in Used) gap = Mathf.Min(gap, Mathf.Abs(Mathf.DeltaAngle(angle, used)));
                if (gap <= best) continue;
                best = gap;
                bestAngle = angle;
            }
            fight.SetRole(Walkers[i].Who, CoverRole.Holder, bestAngle);
            Used.Add(bestAngle);
        }
        return true;
    }

    // A Watcher looks again after Cover Patience and the fight gives up after Hold Time: a patience at or past it never gets to look.
    private static void WarnPatience(Fight fight, EnemyController watcher, Intel intel)
    {
        if (watcher.CoverPatience < intel.HoldTime || !fight.FirstWarning("patience past hold time")) return;
        Debug.LogWarning($"{watcher.name}: Cover Patience ({watcher.CoverPatience:0.#} s) is not shorter than Hold Time ({intel.HoldTime:0.#} s, on Intel), so a lone Watcher's hold gives up before they ever look again (said once per fight).", watcher);
    }

    // Only called through DebugLog.Info, so none of it is built in a normal session.
    private static string Describe(Fight fight, HidingPocket pocket, EnemyController keptCharger, bool pinch, bool spread, Intel intel)
    {
        var text = new StringBuilder();
        text.Append(fight).Append(" deals roles for the pocket at ").Append(pocket.Fact.Position).Append(": ");
        for (int i = 0; i < Pinned.Count; i++)
        {
            if (i > 0) text.Append(", ");
            text.Append(Pinned[i].name).Append(" stays the ").Append(fight.RoleOf(Pinned[i])).Append(" (a charge under way)");
        }
        for (int i = 0; i < Walkers.Count; i++)
        {
            Walker walker = Walkers[i];
            if (i > 0 || Pinned.Count > 0) text.Append(", ");
            text.Append(walker.Who.name).Append(' ').Append(fight.RoleOf(walker.Who));
            text.Append(" (walk ").Append(float.IsInfinity(walker.Walk) ? "unknown" : walker.Walk.ToString("0.#") + " m");
            if (fight.TryGetBearing(walker.Who, out float bearing)) text.Append(", asks the side at ").Append(bearing.ToString("0")).Append(" degrees");
            text.Append(')');
        }
        if (keptCharger != null) text.Append(Pinned.Count > 1 ? ". The double peek goes on" : ". The double peek goes on with a new Coverer");
        else if (pinch) text.Append(". The pair pinches it, working round to sides at least ").Append(intel.PinchAngle.ToString("0")).Append(" degrees apart");
        else text.Append(". The pair can't pinch it (no two sides ").Append(intel.PinchAngle.ToString("0")).Append(" degrees apart that each sees into it and can walk round to outside their Min Distance): they double-peek");
        text.Append(Walkers.Count > 3 && !spread ? ". The extras take cover on any side." : ".");
        return text.ToString();
    }
}
