using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Every open fight and who is in it. A plain class that Intel owns and ticks, like JobBoard; Intel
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
                CatchUpCover(fight);
                PlanHunt(fight);
            }

            if (fight.Count == 0)
            {
                DebugLog.Info($"{fight} is over: nobody is left in it.", _intel);
                _fights.RemoveAt(f);
            }
        }
    }

    // The crate fight (spec 2026-11-25-crate-fight, "Her hiding place"): when Ruby hides behind cover within View
    // Range of a member who saw her go, the fight holds the place she went down instead of losing her. Decided here,
    // in Intel's advance before any enemy ticks, so each member's cover (CatchUpCover, next) and the table's LostPlayer
    // read this frame's pocket and its "found empty". It never moves anyone; each holder's AggroState hands them to
    // their EnemyCover, and each acts on what is decided here after their own pause.
    private void HoldPocket(Fight fight)
    {
        float reach = _intel.PocketReach;
        bool contact = InContact(fight, out EnemyController spotter);
        if (contact) fight.NoteContact(Time.time);
        // Ruby's own noise a holder heard since the last advance restarts the Hold Time clock as contact does (the user's pick,
        // 2026-11-26). Hear runs outside this advance and only records it (EnemyCover.OnNoise): LostPlayer reads nothing a
        // Tick or FixedTick wrote, and the clock is read below, in the advance.
        EnemyController farHearer = null;
        Vector3 farHer = default;
        foreach (EnemyController member in fight.MemberList)
        {
            if (member == null || !member.Cover.TakeNoise(out float heard, out bool placed, out Vector3 her)) continue;
            fight.NoteSign(heard);
            if (placed && farHearer == null && fight.Pocket != null && !fight.Pocket.Near(her, reach))
            {
                farHearer = member;
                farHer = her;
            }
        }

        // Heard farther than Pocket Reach from it, she has left it, as when seen there (the user's ruling, 2026-11-26): the hold is
        // over, and the hunt goes after her newest news, the sound (Hear taught it as Heard; a sound is never a sighting to hold,
        // so DecidePocket doesn't hold it). Only a noise that places her (her gunshot or whip): an impact lands where the thing
        // fell, so a crate she threw at them from behind cover would end the hold she is still in. Without this, holders turned to
        // her shots 15 m off for half a second and went back to watching the crate she had left, and each one restarted Hold Time.
        if (farHearer != null && !contact)
        {
            DebugLog.Info($"{farHearer.name} hears Ruby at {farHer}, farther than {reach:0.#} m from where she went down, {fight.Pocket.Fact.Position}: she has left it, and {fight} stops holding it.", _intel);
            ReleasePocket(fight);
        }

        // Seen farther than Pocket Reach from it, she's in the open: the hold is over and firing spots take over.
        if (fight.Pocket != null && contact && !fight.Pocket.Near(spotter.PlayerTransform.position, reach))
        {
            DebugLog.Info($"{spotter.name} sees Ruby farther than {reach:0.#} m from where she went down, {fight.Pocket.Fact.Position}: she's in the open, and {fight} stops holding it.", _intel);
            ReleasePocket(fight);
        }

        // Seen within reach, it depends on the ground she stands on (the user's pick A, 2026-11-26). Hidden from every watcher at the
        // last look: she hasn't moved out, an officer's new angle found her (the Charger round the corner, a Flanker getting
        // round), so her hiding place is gone and firing spots take over. On ground they already watched: she popped out of it and
        // is still in it, and everyone keeps their place. Without this a Charger who found her held the hold for good, shooting
        // from where they stood while the rest fired at the crate. Read before this advance's refresh, which would count the
        // finder's view of her and make it look like a pop-out.
        bool poppedOut = false;
        if (fight.Pocket != null && contact)
        {
            HidingPocket hold = fight.Pocket;
            Vector3 her = spotter.PlayerTransform.position;
            if (!hold.WasHiddenAt(her, out bool found))
            {
                poppedOut = true;
                if (fight.FirstUnjudgedSighting(hold))
                    Debug.LogWarning($"{spotter.name} sees Ruby at {her}, within {reach:0.#} m of where she went down, {hold.Fact.Position}, but no ground of the pocket lies within a metre and a half of her (off the grid, or up on something): nobody can tell whether she was found or popped out, so {fight} keeps holding it as a pop-out (said once per hold).", _intel);
            }
            else if (found)
            {
                DebugLog.Info($"{spotter.name} sees Ruby at {her}, on ground round where she went down, {hold.Fact.Position}, that nobody watching could see at the last look: her hiding place is found, and {fight} stops holding it.", _intel);
                ReleasePocket(fight);
            }
            else poppedOut = true;
        }

        // A pop-out, or leaving (the user's pick, 2026-12-13): a peek to shoot stops or turns back within the glimpse grace,
        // so holders keep their place; she keeps moving away from the hidden ground for all of it, she is leaving, and the
        // hold ends as when she's seen in the open. Without this a Ruby who sprinted past a crate was a pop-out for as long as
        // she stayed within reach, and she whipped the one officer who saw her and walked off while the rest watched the
        // crate (fight #2, play-test 2026-12-13).
        if (poppedOut)
        {
            HidingPocket hold = fight.Pocket;
            Vector3 her = spotter.PlayerTransform.position;
            if (fight.TrackPopOut(hold, her, Time.time, out float away))
                DebugLog.Info($"{spotter.name} sees Ruby at {her}, within {reach:0.#} m of where she went down, {hold.Fact.Position}, on ground they were already watching: she popped out, and {fight} keeps holding it unless she keeps moving away from the hidden ground round {fight.PopOutFrom} for {EnemyAwareness.GlimpseGrace:0.##} s (said once per pop-out).", _intel);
            else if (away >= EnemyAwareness.GlimpseGrace)
            {
                DebugLog.Info($"{spotter.name} sees Ruby keep moving away from the hidden ground round {fight.PopOutFrom} for {away:0.##} s, now {fight.PopOutDistance:0.#} m from it at {her}: she is leaving, not peeking, and {fight} stops holding it.", _intel);
                ReleasePocket(fight);
                fight.EndPopOut();
            }
        }
        else fight.EndPopOut();

        // Seen within reach of a pocket found empty while its holders were still taking that in, each in their own time:
        // she's on it after all, so it isn't empty, and nobody who hasn't gone to search yet goes. Without this they left,
        // one by one, to search round a crate a mate could see her at.
        if (fight.Pocket != null && contact && fight.PocketFoundEmpty)
        {
            DebugLog.Info($"{spotter.name} sees Ruby within {reach:0.#} m of where she went down, {fight.Pocket.Fact.Position}, after it was found empty: it isn't, and {fight} keeps holding it.", _intel);
            fight.WithdrawPocketEmpty();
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

        // No hold lasts for ever (the user's pick, after step 2's play-test): officers who can't see into the pocket
        // and don't move held an empty corner for good. Counted from the last sign of her anyone in the fight had: seeing her
        // or a noise of hers a holder heard (the pocket's own sighting, if the board's record is older), so only a sign of her
        // starts it over, a pop-out within reach included; a re-flood comes from a sighting, so it starts over with one and
        // never on its own.
        // A sign of her calls a check off: the hold goes on, and the next time Hold Time runs out checks afresh.
        if (contact && fight.Checker != null)
        {
            DebugLog.Info($"{fight}: a sign of Ruby while {(fight.Checker != null ? fight.Checker.name : "nobody")} checked the pocket at {pocket.Fact.Position}: the check is called off and the hold goes on.", _intel);
            fight.EndCheck(again: true);
        }

        // Before giving up, someone looks (the user's pick, 2026-12-14): Hold Time ran out with ground still hidden, so the holder
        // with the shortest walk goes to the pocket's corner, slowly, and looks round it (EnemyCover, the walk a charge takes).
        // Their eyes then see it empty (they search), find her (firing spots), or the corner shows nothing more and the hold gives
        // up as before. Without it a lone Watcher held a crate for the whole Hold Time without seeing one cell of it and hunted
        // the ways out, so she was never confirmed gone (play-test 2026-12-14). Once per hold, and bounded by CheckLimit.
        if (!contact && fight.Unseen(pocket) >= _intel.HoldTime && !fight.PocketFoundEmpty && fight.Checker == null
            && fight.CheckedHold != pocket.HoldId && TryPickChecker(fight, pocket, out EnemyController checker))
        {
            fight.BeginCheck(checker, pocket.HoldId);
            DebugLog.Info($"{fight}: nobody has had a sign of Ruby for {_intel.HoldTime:0.#} s (Hold Time) since she went down at {pocket.Fact.Position}, but ground there is still hidden: {checker.name}, the holder with the shortest walk to it, goes to look round its corner before they give up.", _intel);
        }

        if (!contact && fight.Unseen(pocket) >= _intel.HoldTime && !CheckRunning(fight))
        {
            DebugLog.Info($"{fight}: nobody has had a sign of Ruby (seen her, or heard a noise of hers) for {_intel.HoldTime:0.#} s (Hold Time) since she went down at {pocket.Fact.Position}{(fight.CheckedHold == pocket.HoldId ? ", and the look round its corner found nothing" : "")}: they give up holding it and hunt the ways out.", _intel);
            // Why it was never found empty, for the play-test of holds that outlast every cover spot taken: what ground was
            // still hidden, and what hid it. Compiles away with the line.
            DebugLog.Info($"{fight}'s pocket at {pocket.Fact.Position} when the hold ran out: {pocket.DescribeHidden(fight.Members)}.", _intel);
            ReleasePocket(fight);
            return;
        }

        // Nobody holding it (every holder rearming, on newer news of her elsewhere, or still in their pause to take it
        // up): the watch is for its holders, so an unheld pocket casts no rays. When someone holds it the refresh runs at
        // once: its budget has run out. Who holds is what each acts on (EnemyCover.Holding), as of their last catch-up.
        bool held = AnyHolding(fight);
        if (held)
        {
            pocket.Refresh(fight.Members);
            if (pocket.SeenWhole && !contact && !fight.PocketFoundEmpty)
            {
                fight.MarkPocketEmpty();
                DebugLog.Info($"{fight}: no ground within {reach:0.#} m of where Ruby went down, {pocket.Fact.Position}, is hidden from them any more, and she isn't on it: it's empty, and its holders search, each after their own pause.", _intel);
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

        DealRoles(fight);
    }

    // How long a role-holder who stopped being able without leaving the fight (a Rearm, a provoked flip, out of range) is waited
    // for, and the least time between two deals for arrivals: against shuffling (spec 5, "damping").
    private const float LossWait = 1f;
    private const float ArrivalGap = 1f;

    private readonly List<EnemyController> _able = new();

    // The roles of the crate fight (spec 5), dealt by CoverRoles when a pocket is first held and again when the headcount of the
    // able changes, damped: a loss that lasts (dead, grabbed, knocked down: Prune says so) deals again at once; one that may
    // not (Rearm, a provoked flip, out of range) waits LossWait and deals only if it still holds; an arrival deals at most once
    // a second. A Charger is kept by the deal itself unless they are the one lost. Decided here with the pocket, in the advance
    // before the enemies, so each officer's next cover pick reads this frame's roles. It never moves anyone.
    private void DealRoles(Fight fight)
    {
        HidingPocket pocket = fight.Pocket;
        if (pocket == null || fight.PocketFoundEmpty) return;

        CoverRoles.CountAble(fight, _able);
        bool deal = fight.DealtHold != pocket.HoldId || fight.TakeLastingLoss();

        bool gone = false;
        foreach (KeyValuePair<EnemyController, CoverRole> held in fight.Roles)
            if (!_able.Contains(held.Key)) gone = true;
        if (!gone)
        {
            fight.BriefLossSince = float.NaN;
        }
        else if (float.IsNaN(fight.BriefLossSince))
        {
            fight.BriefLossSince = Time.time;
        }
        else if (Time.time - fight.BriefLossSince >= LossWait)
        {
            deal = true;
        }

        if (!deal && Time.time >= fight.LastDeal + ArrivalGap)
            foreach (EnemyController member in _able)
                if (fight.RoleOf(member) == CoverRole.None) deal = true;

        if (deal) CoverRoles.Deal(fight, _intel);
        AdvancePeek(fight);
    }

    // The pair's double peek (spec 5), moved on here after the deal so both of the pair read one phase on this frame. Settling: once
    // both stand in place (at their cover's watch point, their firing spot, or where they hold with neither), the Charger's Pin Time
    // runs from when they first both did, then the charge. Charging: once the Charger is at the corner or has given the charge up,
    // Peeking, stamped, so the Coverer's Peek Delay counts from the Charger's arrival. A new Charger starts it over; with none it rests.
    // What each of them does in a phase is their EnemyCover's business: this only says which phase it is.
    private void AdvancePeek(Fight fight)
    {
        EnemyController charger = null;
        EnemyController coverer = null;
        foreach (KeyValuePair<EnemyController, CoverRole> held in fight.Roles)
        {
            if (held.Key == null) continue;
            if (held.Value == CoverRole.Charger) charger = held.Key;
            else if (held.Value == CoverRole.Coverer) coverer = held.Key;
        }
        if (charger != fight.PeekCharger) fight.SetPeek(PeekPhase.Settling, charger, float.NaN);
        if (charger == null) return;

        switch (fight.Peek)
        {
            case PeekPhase.Settling:
                // Both able and standing in place, as of their last step. One rearming or provoked (a loss the deal waits a second
                // for) isn't stepping their cover, so their InPlace is stale: the peek waits, and no charge goes in uncovered.
                if (coverer == null || !_able.Contains(charger) || !_able.Contains(coverer)) return;
                if (!charger.Cover.InPlace || !coverer.Cover.InPlace) return;
                if (float.IsNaN(fight.PeekSince))
                {
                    fight.SetPeek(PeekPhase.Settling, charger, Time.time);
                    return;
                }
                if (Time.time - fight.PeekSince < charger.PinTime) return;
                fight.SetPeek(PeekPhase.Charging, charger, Time.time);
                DebugLog.Info($"{fight}: {charger.name} and {coverer.name} have held the pocket at {fight.Pocket.Fact.Position} from cover for {charger.PinTime:0.#} s (Pin Time): {charger.name} rushes the corner, and {coverer.name} stops firing.", _intel);
                return;
            case PeekPhase.Charging:
                if (!_able.Contains(charger) || !charger.Cover.ChargeOver) return;
                fight.SetPeek(PeekPhase.Peeking, charger, Time.time);
                DebugLog.Info($"{fight}: {charger.name}'s charge is over ({(charger.Cover.AtCorner ? "at the corner" : "they gave it up where they stand")}): the Coverer peeks after their Peek Delay.", _intel);
                return;
        }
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
        // (Intel.Say is fed only by them); a job's telling (JobBoard.TellOfRed) passes on a seer's newest fact as Told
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
        bool poolHasIt = pool.RedReported && SameSighting(pool.Red, newest);
        EnemyController witness = null;
        EnemyController nearestWitness = null;
        EnemyController wasDown = null;
        float nearest = float.PositiveInfinity;
        foreach (EnemyController member in fight.MemberList)
        {
            if (!InAggro(member) || member.Vision.StillProvokedUnseen()) continue;
            bool knows = (poolHasIt && member.Intel == _intel)
                || (member.Awareness.TryGetNewestRedFact(out RubyFact known) && SameSighting(known, newest));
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
        // corner she had sprinted past. The same test for a re-flood's new V: ducking back in and running on is running
        // on. Asked after the build, which knows where the hidden ground runs on.
        if (pocket.RanOn(_intel.RunOnAngle, out Vector3 through, out float angle))
        {
            DebugLog.Info($"{fight}: Ruby ran on at {newest.Position}: moving {pocket.VanishSpeed:0.#} m/s, her heading {angle:0}° from hidden ground running on past reach at {through} (Run On Angle {_intel.RunOnAngle:0}°). No hold: they cover the ways out.", _intel);
            DropOldPocket(fight, "she ran on from where she vanished");
            return;
        }
        string hid = !pocket.Moving
            ? $"stopped ({pocket.VanishSpeed:0.#} m/s)"
            : $"moving {pocket.VanishSpeed:0.#} m/s, but her heading leads into the closed part of it";

        // Ducked back in near the pocket they held: the same hold, re-flooded from her new V, so nobody leaves cover or
        // gives up a role for a pocket that only moved. Anywhere else it's a new place, and the old hold goes first.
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

    // One sighting, however it reached them: the same time and place (a sighting and a mate's call-out can share a
    // frame, so time alone isn't enough), whatever its source.
    private static bool SameSighting(RubyFact a, RubyFact b) =>
        a.Time == b.Time && VelocityUtil.FlatDistance(a.Position, b.Position) <= 0.01f;

    private void DropOldPocket(Fight fight, string why)
    {
        if (fight.Pocket == null) return;
        DebugLog.Info($"{fight} stops holding the pocket at {fight.Pocket.Fact.Position}: {why}.", _intel);
        ReleasePocket(fight);
    }

    // The fight lets go of the pocket. Its holders let go in their own time (CatchUpCover), holding it until then.
    private static void ReleasePocket(Fight fight) => fight.ClearPocket();

    // How long a check before giving up may take, walk and look together: no hold lasts for ever, a check included.
    private const float CheckLimit = 12f;

    // The holder with the shortest walk to the pocket, by its own reach (as the roles are dealt); no reach, the nearest.
    private static bool TryPickChecker(Fight fight, HidingPocket pocket, out EnemyController checker)
    {
        checker = null;
        FlowField reach = fight.PocketReach(pocket);
        float best = float.PositiveInfinity;
        foreach (EnemyController member in fight.MemberList)
        {
            if (!InAggro(member) || !member.Cover.HoldsPocket) continue;
            float walk = reach != null && reach.TryGetDistance(member.transform.position, out float metres)
                ? metres
                : VelocityUtil.FlatDistance(member.transform.position, pocket.Centre) + 1000f;
            if (checker != null && walk >= best) continue;
            best = walk;
            checker = member;
        }
        return checker != null;
    }

    // A check is running until the checker has stood at the corner (or given the walk up) for their Peek Delay, as the Coverer's
    // peek waits on the Charger's, or it outruns CheckLimit, or the checker is gone from the hold. Said once when it ends.
    private static bool CheckRunning(Fight fight)
    {
        EnemyController checker = fight.Checker;
        if (checker == null) return false;
        string over = null;
        if (!fight.MemberList.Contains(checker) || !InAggro(checker) || !checker.Cover.HoldsPocket) over = "they are out of the hold";
        else if (Time.time - fight.CheckSince > CheckLimit) over = $"it took longer than {CheckLimit:0} s";
        else if (checker.Cover.ChargeOver)
        {
            if (float.IsNaN(fight.CheckedAt))
            {
                fight.CheckedAt = Time.time;
                DebugLog.Info($"{checker.name} {(checker.Cover.AtCorner ? "is at the pocket's corner and looks round it" : "gave the walk to the corner up and looks from where they stand")} for {checker.PeekDelay:0.#} s (Peek Delay).", checker);
            }
            if (Time.time - fight.CheckedAt >= checker.PeekDelay) over = "they have looked";
        }
        if (over == null) return true;
        DebugLog.Info($"{fight}: {checker.name}'s check of the pocket is over ({over}).", checker);
        fight.EndCheck();
        return false;
    }

    // Each member acts on the fight's hold after a pause of their own (the user's pick 1A: EnemyCover.CatchUp), after
    // HoldPocket has decided it this frame and before the hunt plan and the enemies read it. Holders who let go of a
    // pocket on this frame hunt the ways out from their next step, but PlanHunt reads who hunted on their last step,
    // which was a hold: left to that, they hunt their own guess for a step (and say they have no slot) before the plan
    // takes them the frame after. So those whose next step is a hunt (out of sight, past the grace, not drawing:
    // AggroState.FixedTick's way to HuntGuess) are handed to this frame's PlanHunt.
    private void CatchUpCover(Fight fight)
    {
        _released.Clear();
        foreach (EnemyController member in fight.MemberList)
        {
            if (member == null || !member.Cover.CatchUp()) continue;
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
            if (InAggro(member) && member.Cover.Holding) return true;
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

    // Holders who let go of a pocket this frame (CatchUpCover), whose next step is a hunt: PlanHunt counts them as hunters now.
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
            // Let go of a pocket this frame (CatchUpCover, just before): their next step is a hunt, though their last was a hold.
            if (!member.Aggro.HuntingOutOfSight && !_released.Contains(member)) continue;
            // Holding the place she went down: they hunt nothing. On the frame they take up a hold their last step was
            // still a hunt, so the flag alone would plan them once more. Only those actually holding: one who knows of
            // the pocket but whose pause hasn't run out is still hunting, and keeps their slot until it does.
            if (member.Cover.Holding) continue;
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
            fight.ReleaseCover(member);
            fight.ReleaseSlot(member);
            fight.LoseRole(member);
            if (member == null) continue;   // destroyed: nothing more to clear
            member.Fight = null;
            DebugLog.Info($"{member.name} leaves {fight}.", _intel);
        }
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
