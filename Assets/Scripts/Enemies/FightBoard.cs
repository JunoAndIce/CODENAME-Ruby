using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Every open fight and who is in it. A plain class that Intel owns and ticks; Intel
/// forwards what the enemies call. It never moves anyone: each enemy's AggroState reads their fight. Membership is polled in Advance rather than
/// hooked into state exits, because an exit can't tell where they are going and Rearm, which hands back
/// to Aggro, must keep their place.
/// </summary>
public class FightBoard
{
    private readonly Intel _intel;
    private readonly List<Fight> _fights = new();
    private int _nextId;
    // One warning per enemy about standing on no grid, not one per join.
    private readonly HashSet<EnemyController> _warnedNoGrid = new();

    public FightBoard(Intel intel) => _intel = intel;

    /// <summary>The open fights, for the debug gizmo.</summary>
    public IReadOnlyList<Fight> Fights => _fights;


    /// <summary>
    /// They have gone to Aggro: they join the fight on their floor that has the member nearest them, however far
    /// away, or start one when their floor has none. Joined already (Rearm hands back through Aggro), it
    /// changes nothing and they keep their place.
    /// </summary>
    public Fight Join(EnemyController who)
    {
        if (who.Fight != null) return who.Fight;

        PathGrid floor = PathGrid.At(who.transform.position);
        Fight fight = null;
        if (floor == null)
        {
            if (_warnedNoGrid.Add(who))
                Debug.LogWarning($"{who.name}: stands on no baked grid, so they can't join a fight by floor and fights alone.", who);
        }
        else
        {
            fight = NearestFightOnFloor(floor, who.transform.position);
        }

        if (fight == null)
        {
            fight = new Fight(++_nextId, floor);
            _fights.Add(fight);
        }

        fight.MemberList.Add(who);
        who.Fight = fight;
        DebugLog.Info($"{who.name} joins {fight} ({fight.Count} in it).", _intel);
        return fight;
    }

    private Fight NearestFightOnFloor(PathGrid floor, Vector3 from)
    {
        Fight best = null;
        float bestDistance = float.PositiveInfinity;
        foreach (Fight fight in _fights)
        {
            if (fight.Floor != floor) continue;
            float distance = NearestMember(fight.MemberList, from, bestDistance);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = fight;
            }
        }
        return best;
    }

    private static float NearestMember(List<EnemyController> members, Vector3 from, float ceiling)
    {
        float nearest = ceiling;
        foreach (EnemyController member in members)
        {
            if (member == null) continue;
            nearest = Mathf.Min(nearest, VelocityUtil.FlatDistance(member.transform.position, from));
        }
        return nearest;
    }

    // The two states that count as being in the fight. The board reads them from outside, so no state
    // names another.
    private static bool Fighting(EnemyController who) =>
        who != null && !who.Health.IsDead && who.CurrentState is AggroState or RearmState;

    /// <summary>
    /// Once a frame: drops whoever is destroyed, dead or no longer in Aggro or Rearm (grabbed, down,
    /// searching), and closes a fight nobody is in.
    /// </summary>
    public void Advance()
    {
        for (int f = _fights.Count - 1; f >= 0; f--)
        {
            Fight fight = _fights[f];
            Prune(fight, fight.MemberList);
            if (fight.Floor != null)
            {
                // The pocket first, then each member acts on it in their own time, then the hunt plan, which leaves out
                // whoever is holding.
                HoldPocket(fight);
                CatchUpHolds(fight);
                PlanHunt(fight);
            }

            if (fight.Count == 0)
            {
                DebugLog.Info($"{fight} is over: nobody is left in it.", _intel);
                _fights.RemoveAt(f);
            }
        }
    }

    // The hold (spec 2026-12-15-simple-hold): when Ruby hides behind cover within View Range of a member who saw her go,
    // the fight holds the place she went down instead of losing her. Decided here, in Intel's advance before any enemy
    // ticks, so each member's hold (CatchUpHolds, next) and the table's LostPlayer read this frame's pocket and its "found
    // empty". It never moves anyone; each holder's AggroState hands them to their EnemyHold, and each acts on what is
    // decided here after their own pause. Every hold ends in Aggro (she is seen) or a search (found empty, or the check
    // found nothing), or is let go when she is heard away from it or nobody holds it.
    private void HoldPocket(Fight fight)
    {
        float reach = _intel.PocketReach;
        bool contact = InContact(fight, out EnemyController spotter);
        if (contact) fight.NoteContact(Time.time);
        // Ruby's own noise a holder heard since the last advance (the user's pick A, 2026-12-15): Hear runs outside this advance
        // and only records it (EnemyHold.OnNoise), because LostPlayer reads nothing a Tick or FixedTick wrote. Only a noise that
        // places her (her gunshot or whip) says where she is: an impact lands where the thing fell, so a crate she threw at
        // them from behind cover would otherwise judge the hold by where it landed. Near the hold (within Pocket Reach, or the
        // same room) she is still at it, and the check goes in now rather than waiting out Hold Time; elsewhere she has left
        // it, as when seen there (the user's ruling, 2026-11-26). A noise no longer restarts Hold Time: holders turned to her
        // shots and went on watching, each one winding the clock back, and she could shoot from behind a crate for ever.
        EnemyController farHearer = null, nearHearer = null;
        Vector3 farHer = default, nearHer = default;
        foreach (EnemyController member in fight.MemberList)
        {
            if (member == null || !member.Hold.TakeNoise(out bool placed, out Vector3 her) || !placed || fight.Pocket == null) continue;
            bool near = HoldRules.NoiseNearPocket(her, fight.Pocket.Fact.Position, reach, _intel.RoomAt(her), _intel.RoomAt(fight.Pocket.Fact.Position));
            if (!near && farHearer == null) { farHearer = member; farHer = her; }
            else if (near && nearHearer == null) { nearHearer = member; nearHer = her; }
        }

        if (farHearer != null && !contact)
        {
            Room factRoom = _intel.RoomAt(fight.Pocket.Fact.Position);
            string elsewhere = factRoom != null ? $"in another room than {factRoom.name}, where she went down" : "and where she went down is in no room";
            DebugLog.Info($"{farHearer.name} hears Ruby at {farHer}, beyond {reach:0.#} m from where she went down, {fight.Pocket.Fact.Position}, {elsewhere}: she has left it, and {fight} stops holding it.", _intel);
            ReleasePocket(fight);
        }
        else if (nearHearer != null && !contact && !fight.PocketFoundEmpty)
        {
            Vector3 fact = fight.Pocket.Fact.Position;
            if (!ReferenceEquals(fight.Checker, null))
            {
                if (fight.FirstWarning($"near noise during check {fight.Pocket.HoldId}"))
                    DebugLog.Info($"{nearHearer.name} hears Ruby at {nearHer}, near where she went down, {fact}, with a check already under way: nothing changes (said once per hold).", _intel);
            }
            else
            {
                float dist = VelocityUtil.FlatDistance(nearHer, fact);
                string test = dist <= reach ? $"within {reach:0.#} m, {dist:0.#} m away" : $"in the same room, {_intel.RoomAt(fact).name}";
                fight.NoiseStart = $"{nearHearer.name} hears Ruby at {nearHer} near where she went down, {fact} ({test})";
            }
        }

        // Any sighting of her, by anyone, ends the hold (spec 2026-12-15-simple-hold, 4), however near the pocket and whatever the
        // ground she stands on: the fight is back in Aggro, firing spots and all, and her ducking out of sight again decides a new
        // hold from that sighting, from closer in. This replaces telling a peek from leaving by where she was seen: a peek kept the
        // holders watching a crate while she shot the one who saw her, and the rule needed a tracker to tell her
        // leaving from a run-past. A check under way ends with the hold (ClearPocket).
        if (contact && fight.Pocket != null)
        {
            DebugLog.Info($"{spotter.name} sees Ruby at {spotter.PlayerTransform.position}: the hold at {fight.Pocket.Fact.Position} is over and {fight} is back in Aggro.", _intel);
            ReleasePocket(fight);
        }

        if (!contact) DecidePocket(fight, reach);

        HidingPocket pocket = fight.Pocket;
        if (pocket == null) return;

        // The pocket's witness rule counts the pool's report as known to every member, but a holder must know it by their
        // own newest fact (HidingPocket.KnownBy): decided from the pool's report with every member's newest a sound, the
        // fight can hold a place nobody holds. Said once per pocket, so the fight's "holds where Ruby hid" isn't
        // taken for a hold that someone acts on.
        if (fight.FirstSeenPocket(pocket) && !AnyKnows(fight, pocket))
            DebugLog.Info($"{fight} holds the pocket at {pocket.Fact.Position}, but nobody in it knows of where Ruby went down (no member's newest fact is that sighting or lies near it): nobody holds it until one does, and the hunt goes on.", _intel);

        // Nobody holding it (every holder rearming, on newer news of her elsewhere, or still in their pause to take it
        // up): the watch is for its holders, so an unheld pocket casts no rays. When someone holds it the refresh runs at
        // once: its budget has run out. Who holds is what each acts on (EnemyHold.Holding), as of their last catch-up.
        bool held = AnyHolding(fight);
        if (held)
        {
            pocket.Refresh(fight.Members);
            if (pocket.SeenWhole && !fight.PocketFoundEmpty)
            {
                DebugLog.Info($"{fight}: no ground within {reach:0.#} m of where Ruby went down, {pocket.Fact.Position}, is hidden from them any more, and she isn't on it: it's empty, and its holders search, each after their own pause.", _intel);
                fight.MarkPocketEmpty(LeadForEmptyPocket(fight, pocket));
            }
        }

        // Kept until its holders have gone to search: dropped as soon as it was found empty, a holder whose pause hasn't
        // run out would read no pocket and let go of it to hunt instead of searching.
        if (fight.PocketFoundEmpty && !held)
        {
            DebugLog.Info($"{fight} drops the empty pocket at {pocket.Fact.Position}: everyone who held it has gone to search.", _intel);
            fight.ClearPocket();
            return;
        }

        RunCheck(fight, pocket);
    }

    // The check (spec 2026-12-15-simple-hold, 3): once Hold Time runs out with ground still hidden, one member, the lead,
    // walks to where she went down while the rest keep their guns on it, and the hold waits on them, with no cap. It ends
    // when the squad's eyes find the pocket empty, or the lead stands where she went down (nothing there: they search), or
    // she is seen (contact, above). A lead out of the hold or whose walk failed is replaced at once by the next nearest.
    // Hold Time is read only here, to start a check: no hold ends on time alone, so none ends in the ways out with nobody
    // having looked.
    private void RunCheck(Fight fight, HidingPocket pocket)
    {
        bool replacing = false;
        EnemyController lead = fight.Checker;
        // Not Unity's null: a lead destroyed mid-check is still a check to replace.
        if (!ReferenceEquals(lead, null))
        {
            bool holds = fight.MemberList.Contains(lead) && InAggro(lead) && lead.Hold.HoldsPocket;
            bool failed = holds && lead.Hold.LeadFailed;
            // A destroyed lead has no name to read.
            string who = lead != null ? lead.name : "a lead since destroyed";
            switch (HoldRules.JudgeCheck(fight.PocketFoundEmpty, holds, failed, holds && lead.Hold.AtSpot))
            {
                case HoldRules.CheckEnd.Running:
                    return;
                case HoldRules.CheckEnd.FoundEmpty:
                    // The found-empty refresh has said so, and its search is under way.
                    DebugLog.Info($"{fight}: {who}'s check of the pocket at {pocket.Fact.Position} is over: it was found empty.", _intel);
                    fight.EndCheck();
                    return;
                case HoldRules.CheckEnd.Looked:
                    DebugLog.Info($"{fight}: {who} looked where she went down, {pocket.Fact.Position}: nothing. The pocket counts as empty, and its holders search, each after their own pause.", _intel);
                    // What was still hidden then, for the play-test of a pocket larger than one look covers. Compiles away with the line.
                    DebugLog.Info($"{fight}'s pocket at {pocket.Fact.Position} when the check ended: {pocket.DescribeHidden(fight.Members)}.", _intel);
                    // They are standing there already: theirs is the walk to the spot, and it is over.
                    fight.MarkPocketEmpty(lead);
                    fight.EndCheck();
                    return;
                case HoldRules.CheckEnd.NewLead:
                    if (failed) fight.BarFromLeading(lead);
                    DebugLog.Info($"{fight}: {who} can't go on with the check of the pocket at {pocket.Fact.Position} ({(failed ? "their walk there failed" : "they are out of the hold: down, grabbed, dead or out of Aggro")}): the next nearest takes over.", _intel);
                    fight.EndCheck();
                    replacing = true;
                    break;
            }
        }

        // A lead is wanted once every holder has closed in and a Close In Beat has passed, once Hold Time has run out (the
        // cap on a long close-in), or at once on a noise of hers near the hold (HoldPocket); a replacement at once either way.
        string noiseStart = fight.NoiseStart;
        if (fight.PocketFoundEmpty && !replacing) return;
        bool closedIn = !replacing && noiseStart == null && AllClosedIn(fight);
        if (!replacing && noiseStart == null && !closedIn && fight.Unseen(pocket) < _intel.HoldTime) return;
        string why = noiseStart
            ?? (closedIn
                ? $"everyone holding the pocket at {pocket.Fact.Position} has closed in on it and stood {_intel.CloseInBeat:0.#} s (Close In Beat), and ground there is still hidden"
                : $"nobody has had a sign of Ruby for {_intel.HoldTime:0.#} s (Hold Time) since she went down at {pocket.Fact.Position}, and ground there is still hidden");

        if (TryPickChecker(fight, pocket, out EnemyController checker))
        {
            fight.BeginCheck(checker);
            if (replacing)
                DebugLog.Info($"{fight}: {checker.name}, the holder with the next shortest walk, takes over the check of the pocket at {pocket.Fact.Position}.", _intel);
            else
                DebugLog.Info($"{fight}: {why}: {checker.name}, the holder with the shortest walk to it, goes in now to look, and the hold waits on them.", _intel);
            return;
        }

        // Nobody able to lead. A lead lost with nobody to replace them, or holders who are all barred: nobody can look, so
        // the hold ends in a search, warned, since nobody did. Only members still in their pause: the check waits for the
        // first to take it up. Nobody holding or about to: nobody knows of the pocket, and the hunt has it.
        if (replacing || AnyHolding(fight))
        {
            Debug.LogWarning($"{fight}: nobody can check the pocket at {pocket.Fact.Position} ({(replacing ? "the lead was lost and no other holder can take over" : "every holder's walk there has failed")}): nobody looked, so it counts as empty and they search, each after their own pause.", _intel);
            fight.MarkPocketEmpty(null);
            return;
        }
        if (AnyPending(fight))
        {
            if (fight.FirstWarning($"lead waits {pocket.HoldId}"))
                DebugLog.Info($"{fight}: {(noiseStart != null ? "A noise of hers near" : "Hold Time has run out on")} the pocket at {pocket.Fact.Position}, but everyone who knows of it is still in their pause to take up the hold: the check waits for the first to take it up (said once per hold).", _intel);
            return;
        }
        DebugLog.Info($"{fight}: {(noiseStart != null ? "A noise of hers near" : "Hold Time has run out on")} the pocket at {pocket.Fact.Position} and nobody holds it (nobody in Aggro knows of it, or each is on newer news): {fight} lets it go, and the hunt takes over.", _intel);
        ReleasePocket(fight);
    }

    // Why a decision is put off or skipped, each said once per sighting (Fight.FirstHoldSkip).
    private const int SkipNoSighting = 0, SkipGrace = 1, SkipCallOut = 2;

    // Build or re-flood from the newest sighting the fight shares, once per sighting, when Ruby has just vanished in a
    // fight: nobody has her (the caller checked), the glimpse grace is over and her vanish has been called out, it is on
    // the fight's floor and not so old a hold would give up at once, a member in Aggro who knows of that sighting stands
    // within their View Range of where she went down, and she hid there rather than ran on. Every way out that holds
    // nothing says why.
    private void DecidePocket(Fight fight, float reach)
    {
        // The newest sighting any member in Aggro knows of: by their newest fact, their own (Seen), a mate's call-out
        // (Told) or the pool's (Pool), and the pool's published report itself. A call-out and the pool carry sightings
        // (Intel.Say is fed only by them); seeing a mate fire (EnemySenses.JoinSeenMate) passes on their newest fact as Told
        // even when it was heard, so a Told fact is nearly always, not always, a sighting. Only their own Seen used to
        // count, so when the one officer who had her was grabbed or thrown, everyone left knew her only by call-out,
        // nothing was decided, nothing said so, and Lose Sight Time sent them to search round the crate she was still
        // behind. A sound (Heard) is where she was when they heard her, not where she went down, so it isn't a sighting
        // to hold; and since memory keeps only the newest fact, a sound heard by everyone (her whip landing) hides the
        // sighting from every member's newest. The pool's report still has it, so it is a candidate of its own.
        bool any = false;
        bool anyInAggro = false;
        RubyFact newest = default;
        EnemyController pending = null;
        IntelSnapshot pool = _intel.Published;
        foreach (EnemyController member in fight.MemberList)
        {
            if (!InAggro(member)) continue;
            anyInAggro = true;
            if (!member.Awareness.TryGetNewestRedFact(out RubyFact fact) || fact.Source == Knowledge.Heard) continue;
            if (any && fact.Time < newest.Time) continue;
            // Their call-out is still to come only when the newest is their own sighting: a pending call-out of an
            // older one teaches nobody anything newer.
            bool callOut = fact.Source == Knowledge.Seen && member.Awareness.VanishPending;
            if (any && fact.Time == newest.Time)
            {
                if (callOut && pending == null) pending = member;
                // Two of them on the same sighting, and only one knows what hid her: it is known to the fight.
                if (fact.AddsBehindTo(newest)) newest = newest.WithBehind(fact.Behind);
                continue;
            }
            newest = fact;
            any = true;
            pending = callOut ? member : null;
        }
        // Every member in Aggro reads the pool (they joined through this Intel), so its report is known to them all.
        // Only with someone in Aggro to know it: the witness rule needs one.
        if (anyInAggro && pool.RedReported && (!any || pool.Red.Time > newest.Time))
        {
            newest = pool.Red.WithSource(Knowledge.Pool);
            any = true;
            pending = null;
        }
        // The same sighting, and the pool knows what hid her where they, told before that was known, don't.
        else if (any && pool.RedReported && pool.Red.AddsBehindTo(newest)) newest = newest.WithBehind(pool.Red.Behind);
        if (!any)
        {
            if (fight.FirstHoldSkip(SkipNoSighting, 0f))
                DebugLog.Info($"{fight}: nobody has her, and nobody in Aggro knows of a sighting of her (their newest news is a sound and the pool has none, or nobody is in Aggro): no hold to decide.", _intel);
            return;
        }
        // Decided already, held or not, and said then.
        if (fight.PocketDecidedFor(newest)) return;
        // Not before she counts as gone. Intel runs before the enemies, so on the first frame without sight nobody's
        // VanishPending is set yet (their awareness sets it later this frame): decided then, the pocket was made during
        // the grace, before the witness's call-out, while mates still hunted older news, and a flicker at a crate's
        // edge flooded a pocket for every glimpse.
        if (Time.time - newest.Time <= EnemyAwareness.GlimpseGrace)
        {
            if (fight.FirstHoldSkip(SkipGrace, newest.Time))
                DebugLog.Info($"{fight}: Ruby was last seen at {newest.Position} under {EnemyAwareness.GlimpseGrace:0.##} s ago (the glimpse grace): they wait before deciding whether to hold it.", _intel);
            return;
        }
        // Then wait for the call-out, later the frame the grace runs out, as PlanHunt does: decided before it, mates who
        // haven't heard it would know nothing of the pocket and hunt.
        if (pending != null)
        {
            if (fight.FirstHoldSkip(SkipCallOut, newest.Time))
                DebugLog.Info($"{fight}: they wait for {pending.name}'s call-out of where Ruby went, {newest.Position}, before deciding whether to hold it.", _intel);
            return;
        }
        fight.NotePocketDecided(newest);

        // Seen on another floor (the pool's report is level-wide): newer news elsewhere, a normal event, not a fault.
        // Floors are fought apart, so no hold here, and any old one goes. A sighting on no grid at all is left to
        // TryBuild's warning: that is a hole in the level's baking.
        PathGrid floor = PathGrid.At(newest.Position);
        if (floor != null && floor != fight.Floor)
        {
            DebugLog.Info($"{fight}: Ruby was last seen at {newest.Position} ({newest.Source} fact), on {floor.name}, not the fight's floor ({fight.Floor.name}): no hold here.", _intel);
            DropOldPocket(fight, "she was last seen on another floor");
            return;
        }

        // A hold made from a sighting this old would give up on the frame it was made (Hold Time counts from the newer
        // of it and the fight's last contact): the pool's report can be from long before this fight.
        float unseen = Time.time - Mathf.Max(fight.LastContact, newest.Time);
        if (unseen >= _intel.HoldTime)
        {
            DebugLog.Info($"{fight}: the newest sighting they know of, Ruby at {newest.Position} ({newest.Source} fact), is {unseen:0.#} s old, past Hold Time ({_intel.HoldTime:0.#} s): no hold.", _intel);
            DropOldPocket(fight, "the newest sighting is too old to hold");
            return;
        }

        // The user's rule, "officers don't lose Ruby to cover within their sight range": a member in Aggro who knows of
        // this sighting (their newest fact is it: they saw it, or were told by a call-out or the pool; or it is the
        // pool's report, which every member reads) stands within their View Range of it, as a straight line. View Range
        // is the cone's reach used as a distance only: Aggro sight itself stays unlimited. A provoked member still blind
        // to her never had her, so never lost her to cover: they run at what they were told. Counted, one held a pocket
        // nobody could see for the whole Hold Time, gun down (fight #10, play-test 2026-12-11).
        bool poolHasIt = pool.RedReported && pool.Red.IsSameSighting(newest);
        EnemyController witness = null;
        EnemyController nearestWitness = null;
        EnemyController wasDown = null;
        float nearest = float.PositiveInfinity;
        foreach (EnemyController member in fight.MemberList)
        {
            if (!InAggro(member) || member.Vision.StillProvokedUnseen()) continue;
            bool knows = (poolHasIt && member.Intel == _intel)
                || (member.Awareness.TryGetNewestRedFact(out RubyFact known) && known.IsSameSighting(newest));
            if (!knows) continue;
            // Down (grabbed, thrown, knocked over) when she went down, or since: they didn't watch her go behind
            // anything, they only know where she was. Counted, one who got up alone held the pool's sighting, from
            // before Ruby grabbed them, for the whole Hold Time while she was long gone (play-test 2026-12-14).
            if (member.BackUpAt > newest.Time)
            {
                wasDown ??= member;
                continue;
            }
            float distance = VelocityUtil.FlatDistance(member.transform.position, newest.Position);
            if (distance < nearest)
            {
                nearest = distance;
                nearestWitness = member;
            }
            if (distance <= member.ViewRange && witness == null) witness = member;
        }
        if (nearestWitness == null && AllProvokedUnseen(fight))
        {
            DebugLog.Info($"{fight}: everyone in Aggro is provoked and hasn't seen Ruby yet, so nobody lost her at {newest.Position} ({newest.Source} fact): no hold; they go after what they were told.", _intel);
            DropOldPocket(fight, "nobody in it has seen her");
            return;
        }
        if (nearestWitness == null && wasDown != null)
        {
            DebugLog.Info($"{fight}: Ruby went down at {newest.Position} ({newest.Source} fact), but everyone in Aggro who knows of it has been down since (such as {wasDown.name}, up {Time.time - wasDown.BackUpAt:0.#} s ago): nobody watched her go, so no hold; they cover the ways out.", _intel);
            DropOldPocket(fight, "nobody who knows of where she went down was up to see it");
            return;
        }
        if (nearestWitness == null)
        {
            // The newest is someone's newest fact or the pool's report, which every member reads, so there is always
            // someone to measure. Nobody would be a hole in the rule above: said, and nothing is held.
            Debug.LogWarning($"{fight}: nobody in Aggro knows of the sighting they were deciding on, Ruby at {newest.Position} ({newest.Source} fact): no hold.", _intel);
            DropOldPocket(fight, "nobody knows of where she went down");
            return;
        }
        if (witness == null)
        {
            DebugLog.Info($"{fight}: Ruby went down at {newest.Position} ({newest.Source} fact), {nearest:0.#} m from {nearestWitness.name}, the nearest member who knows of it, past their View Range ({nearestWitness.ViewRange:0.#} m): too far to hold, so they cover the ways out.", _intel);
            DropOldPocket(fight, "she went down too far from anyone who knows of it to hold the new place");
            return;
        }

        if (!HidingPocket.TryBuild(newest, fight, reach, _intel, out HidingPocket pocket))
        {
            // Said by TryBuild. With no pocket they cover the ways out, as before.
            DropOldPocket(fight, "the new place she went down can't be held");
            return;
        }

        // Hid, or ran on (the user's pick, after step 2's play-test): holding every vanish froze officers on a wall
        // corner she had sprinted past. Behind an object she always hid (BehindObject). The same test for a re-flood's new V: ducking back in and running on is running
        // on. Asked after the build, which knows where the hidden ground runs on.
        if (!pocket.BehindObject && pocket.RanOn(_intel.RunOnAngle, out Vector3 through, out float angle))
        {
            DebugLog.Info($"{fight}: Ruby ran on at {newest.Position}: moving {pocket.VanishSpeed:0.#} m/s, her heading {angle:0}° from hidden ground running on past reach at {through} (Run On Angle {_intel.RunOnAngle:0}°), {pocket.DescribeBehind}. No hold: they cover the ways out.", _intel);
            DropOldPocket(fight, "she ran on from where she vanished");
            return;
        }
        string hid = pocket.BehindObject
            ? $"{pocket.DescribeBehind}, at {pocket.VanishSpeed:0.#} m/s"
            : !pocket.Moving
            ? $"stopped ({pocket.VanishSpeed:0.#} m/s)"
            : $"moving {pocket.VanishSpeed:0.#} m/s, but her heading leads into the closed part of it, {pocket.DescribeBehind}";

        // Ducked back in near the pocket they held: the same hold, re-flooded from her new V, so nobody gives up
        // their place for a pocket that only moved. Anywhere else it's a new place, and the old hold goes first.
        if (fight.Pocket != null && fight.Pocket.Near(newest.Position, reach))
        {
            DebugLog.Info($"{fight}: Ruby ducked back in at {newest.Position}, within {reach:0.#} m of the pocket they held, and hid ({hid}): it is re-flooded from there and they keep their places.", _intel);
        }
        else
        {
            if (fight.Pocket != null)
            {
                DebugLog.Info($"{fight}: Ruby went down at {newest.Position}, away from the pocket they held at {fight.Pocket.Fact.Position}: they drop it.", _intel);
                ReleasePocket(fight);
            }
            DebugLog.Info($"{fight} holds where Ruby hid, {newest.Position} ({hid}).", _intel);
        }
        fight.SetPocket(pocket);
    }

    private void DropOldPocket(Fight fight, string why)
    {
        if (fight.Pocket == null) return;
        DebugLog.Info($"{fight} stops holding the pocket at {fight.Pocket.Fact.Position}: {why}.", _intel);
        ReleasePocket(fight);
    }

    // The fight lets go of the pocket. Its holders let go when they catch up (CatchUpHolds), which leaving a hold does at once.
    private static void ReleasePocket(Fight fight) => fight.ClearPocket();

    private readonly List<EnemyController> _leadCandidates = new();
    private readonly List<float> _leadWalks = new();
    private readonly List<bool> _leadAble = new();

    // Who walks to where she went down once the squad's eyes find the pocket empty: the check's lead if one is on their way
    // and can go on (RunCheck's own test), so nobody new sets off past them; otherwise the holder with the shortest walk.
    // Without one, nobody is seen to go and look, which is the readable part of the hold ending: warned.
    private EnemyController LeadForEmptyPocket(Fight fight, HidingPocket pocket)
    {
        EnemyController lead = fight.Checker;
        if (lead != null && fight.MemberList.Contains(lead) && InAggro(lead) && lead.Hold.HoldsPocket && !lead.Hold.LeadFailed)
        {
            DebugLog.Info($"{fight}: {lead.name}, already on their way to check, walks on to where Ruby went down, {pocket.Fact.Position}.", _intel);
            return lead;
        }
        if (TryPickChecker(fight, pocket, out EnemyController picked))
        {
            DebugLog.Info($"{fight}: {picked.name}, the holder with the shortest walk, goes to where Ruby went down, {pocket.Fact.Position}, to see for themselves.", _intel);
            return picked;
        }
        Debug.LogWarning($"{fight}: the pocket at {pocket.Fact.Position} is empty, but no holder can walk to where Ruby went down (none in Aggro holding it, or each barred after a failed walk): nobody goes to look, and they all search from where they stand.", _intel);
        return null;
    }

    // The lead of a check (HoldRules.PickLead): the shortest walk to the pocket by its own reach, among members in Aggro who
    // hold it and haven't been barred from leading it. Off the reach (cut off, or no reach at all, which PocketReach warns
    // of) a member's walk is the straight line plus 1000 m: anyone on it ranks first, and one off it still leads when nobody
    // else can, their own walk then saying whether they get there (warned if not).
    private bool TryPickChecker(Fight fight, HidingPocket pocket, out EnemyController checker)
    {
        _leadCandidates.Clear();
        _leadWalks.Clear();
        _leadAble.Clear();
        FlowField reach = fight.PocketReach(pocket);
        foreach (EnemyController member in fight.MemberList)
        {
            if (member == null) continue;
            float walk = reach != null && reach.TryGetDistance(member.transform.position, out float metres)
                ? metres
                : VelocityUtil.FlatDistance(member.transform.position, pocket.Centre) + 1000f;
            _leadCandidates.Add(member);
            _leadWalks.Add(walk);
            _leadAble.Add(InAggro(member) && member.Hold.HoldsPocket && !fight.CannotLead(member));
        }
        int lead = HoldRules.PickLead(_leadWalks, _leadAble);
        checker = lead >= 0 ? _leadCandidates[lead] : null;
        return checker != null;
    }

    // Each member acts on the fight's hold after a pause of their own (the user's pick 1A: EnemyHold.CatchUp), after
    // HoldPocket has decided it this frame and before the hunt plan and the enemies read it. Those who let go of a
    // hold, or of their pause for one, on this frame hunt the ways out from their next step, but PlanHunt reads who hunted
    // on their last step, which was the hold or making for it (AggroState.MakeForHold): left to that, they hunt their own guess for a step (and say they have no slot) before the plan
    // takes them the frame after. So those whose next step is a hunt (out of sight, past the grace, not drawing:
    // AggroState.FixedTick's way to HuntGuess) are handed to this frame's PlanHunt.
    private void CatchUpHolds(Fight fight)
    {
        _released.Clear();
        foreach (EnemyController member in fight.MemberList)
        {
            if (member == null || !member.Hold.CatchUp()) continue;
            if (member.Vision.CanTrackPlayer() || member.Awareness.InGlimpseGrace || member.Aggro.Drawing) continue;
            _released.Add(member);
        }
    }

    // Whether anyone fighting has Ruby in contact, and the first who does: AnyInContact, with who.
    private static bool InContact(Fight fight, out EnemyController spotter)
    {
        foreach (EnemyController member in fight.MemberList)
        {
            if (!Fighting(member) || !member.Vision.InContactWithPlayer()) continue;
            spotter = member;
            return true;
        }
        spotter = null;
        return false;
    }

    private static bool AnyKnows(Fight fight, HidingPocket pocket)
    {
        foreach (EnemyController member in fight.MemberList)
            if (InAggro(member) && pocket.KnownBy(member)) return true;
        return false;
    }

    private static bool AnyHolding(Fight fight)
    {
        foreach (EnemyController member in fight.MemberList)
            if (InAggro(member) && member.Hold.Holding) return true;
        return false;
    }

    // Every member in Aggro holding the pocket has stopped closing in, nobody is still in their pause, and the last stopped
    // a Close In Beat ago (HoldRules.ClosedIn).
    private bool AllClosedIn(Fight fight)
    {
        int holders = 0, closedIn = 0;
        float last = float.NegativeInfinity;
        foreach (EnemyController member in fight.MemberList)
        {
            if (!InAggro(member) || !member.Hold.HoldsPocket || member.Hold.Pocket != fight.Pocket) continue;
            holders++;
            if (!member.Hold.ClosedIn(out float since)) continue;
            closedIn++;
            last = Mathf.Max(last, since);
        }
        return HoldRules.ClosedIn(holders, closedIn, AnyPending(fight), last, Time.time, _intel.CloseInBeat);
    }

    // Someone in Aggro knows of the hold and is still in their pause to take it up (EnemyHold.HoldPending).
    private static bool AnyPending(Fight fight)
    {
        foreach (EnemyController member in fight.MemberList)
            if (InAggro(member) && member.Hold.HoldPending) return true;
        return false;
    }

    private static bool InAggro(EnemyController who) => who != null && !who.Health.IsDead && who.CurrentState is AggroState;

    // Someone is in Aggro, and every one of them is provoked and still blind to her.
    private static bool AllProvokedUnseen(Fight fight)
    {
        bool any = false;
        foreach (EnemyController member in fight.MemberList)
        {
            if (!InAggro(member)) continue;
            if (!member.Vision.StillProvokedUnseen()) return false;
            any = true;
        }
        return any;
    }

    // Those who let go of a hold, or of their pause for one, this frame (CatchUpHolds), whose next step is a hunt: PlanHunt counts them as hunters now.
    private readonly List<EnemyController> _released = new();

    private readonly List<EnemyController> _hunters = new();
    private readonly List<EnemyController> _planEyes = new();

    // The fight's eyes for the plan's heading route: ground any of them sees is where she can't be (HuntPlan.TryPickAlongHeading).
    private List<EnemyController> PlanEyes(Fight fight)
    {
        HidingPocket.CollectEyes(fight.Members, false, _planEyes);
        return _planEyes;
    }
    private readonly List<EnemyController> _planned = new();
    private readonly List<EnemyController> _behind = new();
    private readonly List<EnemyController> _stopped = new();

    // Covering the ways out (spec 2026-11-20-covering-the-ways-out): the members hunting out of sight share one plan,
    // made from the newest fact any of them holds, and each who knows that fact holds a slot in it. Re-planned only
    // when that fact changes, which out of sight is a call-out or the pool, about once a second: those in sight
    // learn every frame, which is why only the hunters' facts are read. It never moves anyone; AggroState walks.
    private void PlanHunt(Fight fight)
    {
        _hunters.Clear();
        foreach (EnemyController member in fight.MemberList)
        {
            if (member == null || member.CurrentState is not AggroState) continue;
            // Let go of a hold, or of their pause for one, this frame (CatchUpHolds, just before): their next step is a hunt, though their last wasn't.
            if (!member.Aggro.HuntingOutOfSight && !_released.Contains(member)) continue;
            // Holding the place she went down: they hunt nothing. On the frame they take up a hold their last step was
            // still a hunt, so the flag alone would plan them once more. One still in their pause to take it up
            // hunts nothing either: they are making for where she went down (AggroState.MakeForHold).
            if (member.Hold.Holding || member.Hold.HoldPending) continue;
            // Off every walkable floor (up on a tall prop they were thrown onto, say): they can't walk anywhere, so a slot
            // would only be a way out nobody covers. Measured as "far", one was handed the way she was running and kept it
            // while the two who could walk took side doors, and she was lost in the room she ran into. Left out, they free
            // any slot they hold (below) and stand where they are; their navigator says why they can't move.
            if (PathGrid.At(member.transform.position) == null)
            {
                if (fight.FirstWarning($"off grid {member.GetEntityId()}"))
                    Debug.LogWarning($"{member.name} is on no walkable floor at {member.transform.position} (up on something?), so they can't walk a way out: {fight}'s hunt plan leaves them out and hands their way out to someone who can (said once per officer per fight).", member);
                continue;
            }
            _hunters.Add(member);
        }

        // In sight again, rearming, still drawing or holding a pocket: they hunt nothing, and their way out is free for the next plan.
        _stopped.Clear();
        foreach (EnemyController holder in fight.Slots.Keys)
            if (!_hunters.Contains(holder)) _stopped.Add(holder);
        foreach (EnemyController holder in _stopped) fight.ReleaseSlot(holder);

        bool any = false;
        RubyFact newest = default;
        foreach (EnemyController hunter in _hunters)
        {
            // One who has just lost her holds a fact nobody else has until their vanish call-out, later this frame
            // (Intel runs first): planned from now, it would cover them alone and release every mate's slot.
            if (hunter.Awareness.VanishPending) continue;
            if (!hunter.Awareness.TryGetNewestRedFact(out RubyFact fact) || (any && fact.Time <= newest.Time)) continue;
            newest = fact;
            any = true;
        }
        if (!any) return;   // nobody hunting, or nobody knowing anything: the plan stands until someone does

        // News of where she is now converges on her (the user's pick B, 2026-11-26, spec 2026-11-26-converge): a Heard fact is
        // always her own position at the moment (her gunshot or whip, a grab seen, a provoked officer told where she is), and a
        // mate in contact has her now. Anything else is where she was when she went (a sighting she ran from, a vanish
        // call-out): the ways out, as before. A change of mode with no newer fact (a mate's sight starting or ending between
        // call-outs) builds the plan again.
        bool converge = newest.Source == Knowledge.Heard || InContact(fight, out _);
        if (fight.Plan == null || !fight.Plan.IsFrom(newest) || fight.Plan.Converge != converge)
        {
            if (fight.PlanFailedFor(newest)) return;   // tried and said; everyone hunts their own guess until news changes
            if (!HuntPlan.TryBuild(newest, _hunters[0].GuessDistance, fight.Plan, converge, PlanEyes(fight), _intel, out HuntPlan plan))
            {
                // Said by TryBuild. With no plan everyone hunts their own guess, as before.
                fight.NotePlanFailed(newest);
                fight.SetPlan(null);
                _stopped.Clear();
                _stopped.AddRange(fight.Slots.Keys);
                foreach (EnemyController holder in _stopped) fight.ReleaseSlot(holder);
                return;
            }
            fight.SetPlan(plan);
            // Those who know the new fact are planned. Holders who haven't heard it yet (beyond Speech Range, waiting
            // for the pool) keep their place: a nearby route of the new plan through the steady pass, or the slot they
            // hold. Releasing them sent them back to the one shared guess at every call-out.
            _planned.Clear();
            _behind.Clear();
            foreach (EnemyController hunter in _hunters)
            {
                if (hunter.Awareness.TryGetNewestRedFact(out RubyFact fact) && plan.IsFrom(fact)) _planned.Add(hunter);
                else if (fight.TryGetSlot(hunter, out _)) _behind.Add(hunter);
            }
            HuntAssigner.AssignAll(fight, plan, _planned, _behind, _intel);
            return;
        }

        // Late to the plan: they lost sight after it was made, or have just been told its fact (a held-over slot is
        // replaced then).
        foreach (EnemyController hunter in _hunters)
        {
            if (fight.TryGetSlot(hunter, out _) && !fight.IsHeldOver(hunter)) continue;
            if (hunter.Awareness.TryGetNewestRedFact(out RubyFact fact) && fight.Plan.IsFrom(fact))
                HuntAssigner.AssignOne(fight, fight.Plan, hunter, _intel);
        }
    }

    private void Prune(Fight fight, List<EnemyController> members)
    {
        for (int i = members.Count - 1; i >= 0; i--)
        {
            EnemyController member = members[i];
            if (Fighting(member)) continue;
            members.RemoveAt(i);
            // The one place a claim is guaranteed to go with its owner, whichever way they left (dead, grabbed,
            // destroyed). A destroyed key is still the same dictionary key.
            fight.Release(member);
            fight.ReleaseSlot(member);
            HandOnEmptyPocketLead(fight, member);
            if (member == null) continue;   // destroyed: nothing more to clear
            member.Fight = null;
            DebugLog.Info($"{member.name} leaves {fight}.", _intel);
        }
    }

    // After they are off the member list, so the next lead is picked from those still holding it.
    private void HandOnEmptyPocketLead(Fight fight, EnemyController gone)
    {
        // Not Unity's null: a destroyed lead is still the one who was sent.
        bool destroyed = gone == null;
        if (!HoldRules.HandsOnEmptyPocketLead(fight.PocketFoundEmpty, ReferenceEquals(gone, fight.EmptyPocketLead), destroyed, !destroyed && gone.IsOverridden))
            return;
        string who = destroyed ? "a lead since destroyed" : gone.name;
        HidingPocket pocket = fight.Pocket;
        if (pocket != null && TryPickChecker(fight, pocket, out EnemyController next))
        {
            DebugLog.Info($"{fight}: {who} was sent to where Ruby went down, {pocket.Fact.Position}, but is out of the fight before setting off (grabbed, down or dead): {next.name}, the holder with the next shortest walk, goes instead.", _intel);
            fight.MarkPocketEmpty(next);
            return;
        }
        Debug.LogWarning($"{fight}: {who} was sent to where Ruby went down{(pocket != null ? $", {pocket.Fact.Position}," : "")} but is out of the fight before setting off (grabbed, down or dead), and no holder is left who can walk there: nobody goes to look, and those still holding it search from where they stand.", _intel);
        fight.MarkPocketEmpty(null);
    }

    /// <summary>Whether anyone in the fight other than them has Ruby in contact (in sight, at any distance). Contact is cached per frame, so this is cheap to ask.</summary>
    public bool AnyInContact(Fight fight, EnemyController except)
    {
        foreach (EnemyController member in fight.MemberList)
        {
            // Grabbed, down or dead but not yet pruned: they have nothing to tell the rest.
            if (member == except || !Fighting(member)) continue;
            if (member.Vision.InContactWithPlayer()) return true;
        }
        return false;
    }
}
