using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// What an officer does in the fight round Ruby's hiding place (spec 2026-11-25-crate-fight, 5: tactics by headcount).
/// None: unarmed, or not yet dealt in. Watcher: the lone officer, who holds her down from the far half of their gun's band
/// and never charges. Holder: in cover, firing at the pocket and reloading, taking no part in any pinch or peek. Flanker,
/// Charger and Coverer are the pair's roles, dealt by the next step.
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

    private static readonly List<EnemyController> Able = new();
    private static readonly List<EnemyController> Pinned = new();
    private static readonly List<Walker> Walkers = new();
    private static readonly List<float> Angles = new();
    private static readonly List<float> Used = new();

    /// <summary>
    /// The members who count toward the headcount, into `into` (cleared first), and how many: in Aggro, armed, not provoked and
    /// still blind to her, knowing the pocket (HidingPocket.KnownBy: no psychic headcount), and within their gun's Range of its
    /// centre or already walking to cover round it (a member who knows of it from across the floor counts once they are
    /// close, not while they are 30 m off). Unarmed holders take cover with no role, so they aren't here.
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
            if (!member.Arms.InRange(centre) && !member.Cover.HasCover) continue;
            into.Add(member);
        }
        return into.Count;
    }

    /// <summary>
    /// Deals the able members their roles for the pocket the fight holds, replacing every role but a Charger still able (a charge
    /// under way is never dealt again unless the charger is the one lost, and a lost charger is already gone from the fight).
    /// One: the Watcher. Two or more: the member with the longest walk to the pocket is the Holder, and until the pair's
    /// tactic is built the rest are Holders too; from four on the extras ask cover on a side that nobody watches. Logged,
    /// so a deal can be read back.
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
        Pinned.Clear();
        foreach (KeyValuePair<EnemyController, CoverRole> held in fight.Roles)
            if (held.Value == CoverRole.Charger && held.Key != null && Able.Contains(held.Key)) Pinned.Add(held.Key);
        fight.BeginDeal(pocket.HoldId, Able.Count, Pinned);
        foreach (EnemyController pinned in Pinned) Able.Remove(pinned);

        int count = Able.Count;
        if (count == 0)
        {
            DebugLog.Info($"{fight} deals no roles for the pocket at {pocket.Fact.Position}: nobody in it is able to hold it ({fight.Count} in the fight; able means armed, in Aggro, not provoked, knowing the pocket, and in range of it or walking to cover).", intel);
            return;
        }

        if (count == 1)
        {
            EnemyController lone = Able[0];
            fight.SetRole(lone, CoverRole.Watcher);
            WarnPatience(fight, lone, intel);
            DebugLog.Info($"{fight} deals roles for the pocket at {pocket.Fact.Position}: {lone.name} is the Watcher (one able of {fight.Count} in the fight).", intel);
            return;
        }

        // The longest walk first, by the floor's chase field toward her: she is in the pocket, and it is the walk they would take.
        // Cut off from it, they have the longest walk of all.
        FlowField reach = null;
        EnemyController any = Able[0];
        if (any.PlayerTransform != null)
        {
            reach = fight.Floor.FieldToward(any.PlayerTransform, PropRule.Forceful);
            reach.Refresh();
        }
        else if (fight.FirstWarning("no player for the walk"))
        {
            Debug.LogWarning($"{fight}: {any.name} has no player transform, so the walks to the pocket can't be measured: every walk counts as the longest, and the roles go by chance (said once per fight).", intel);
        }
        Walkers.Clear();
        foreach (EnemyController member in Able)
        {
            float walk = reach != null && reach.TryGetDistance(member.transform.position, out float metres) ? metres : float.PositiveInfinity;
            Walkers.Add(new Walker { Who = member, Walk = walk });
        }
        // Shortest first, so the end of the list is the Holder and the pair (the next step's) is its start.
        Walkers.Sort((a, b) => a.Walk.CompareTo(b.Walk));

        // TODO: the pair's tactic (spec 5, "Two" and "Three") deals the two nearest as Flankers or Charger and Coverer. Until then
        // every member holds, so a pair or a three is a crossfire of Holders from their own covers.
        for (int i = 0; i < Walkers.Count; i++) fight.SetRole(Walkers[i].Who, CoverRole.Holder);

        // Four or more: the extras (not the pair, not the Holder with the longest walk) ask cover on sides nobody watches.
        int firstExtra = 2;
        int lastExtra = count - 2;
        bool spread = lastExtra >= firstExtra && SpreadBearings(fight, pocket, firstExtra, lastExtra, intel);

        DebugLog.Info(Describe(fight, pocket, spread), intel);
    }

    // Each extra Holder is asked for the side of the pocket farthest from the sides already taken, among the exits nobody
    // watches (so the exit nobody sees gets a gun on it); the sides already taken are where the other officers stand now. False,
    // said, when every exit is watched or there is none: they ask cover anywhere, which is a stated rule and not a fault.
    private static bool SpreadBearings(Fight fight, HidingPocket pocket, int firstExtra, int lastExtra, Intel intel)
    {
        // The ways out past reach cost rays to watch; a deal is rare, and the extras need to know.
        pocket.WatchExits();
        Vector3 centre = pocket.Centre;
        Angles.Clear();
        foreach (PocketExit exit in pocket.Exits)
            if (!exit.Watched) Angles.Add(BearingOf(exit.Cell, centre));
        if (Angles.Count == 0)
        {
            DebugLog.Info($"{fight}: every way out of the pocket at {pocket.Fact.Position} is watched (or it has none), so the extras take cover on any side.", intel);
            return false;
        }

        Used.Clear();
        for (int i = 0; i < Walkers.Count; i++)
            if (i < firstExtra || i > lastExtra) Used.Add(BearingOf(Walkers[i].Who.transform.position, centre));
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

    // Degrees round the pocket's centre, as CoverAsk.Bearing and firing spots measure them.
    private static float BearingOf(Vector3 point, Vector3 centre) => Mathf.Atan2(point.z - centre.z, point.x - centre.x) * Mathf.Rad2Deg;

    // A Watcher looks again after Cover Patience and the fight gives up after Hold Time: a patience at or past it never gets to look.
    private static void WarnPatience(Fight fight, EnemyController watcher, Intel intel)
    {
        if (watcher.CoverPatience < intel.HoldTime || !fight.FirstWarning("patience past hold time")) return;
        Debug.LogWarning($"{watcher.name}: Cover Patience ({watcher.CoverPatience:0.#} s) is not shorter than Hold Time ({intel.HoldTime:0.#} s, on Intel), so a lone Watcher's hold gives up before they ever look again (said once per fight).", watcher);
    }

    // Only called through DebugLog.Info, so none of it is built in a normal session.
    private static string Describe(Fight fight, HidingPocket pocket, bool spread)
    {
        var text = new StringBuilder();
        text.Append(fight).Append(" deals roles for the pocket at ").Append(pocket.Fact.Position).Append(": ");
        for (int i = Walkers.Count - 1; i >= 0; i--)
        {
            Walker walker = Walkers[i];
            text.Append(walker.Who.name).Append(' ').Append(fight.RoleOf(walker.Who));
            text.Append(" (walk ").Append(float.IsInfinity(walker.Walk) ? "unknown" : walker.Walk.ToString("0.#") + " m");
            if (fight.TryGetBearing(walker.Who, out float bearing)) text.Append(", asks the side at ").Append(bearing.ToString("0")).Append(" degrees");
            text.Append(i == Walkers.Count - 1 ? ", the longest walk" : "").Append(')');
            if (i > 0) text.Append(", ");
        }
        text.Append(Walkers.Count == 2
            ? ". The pair's tactic isn't built yet: both hold."
            : Walkers.Count > 3 && !spread ? ". The extras take cover on any side." : ".");
        return text.ToString();
    }
}
