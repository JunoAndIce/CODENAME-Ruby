using UnityEngine;

/// <summary>
/// One enemy's part in holding the place Ruby went down (spec 2026-12-15-simple-hold): while they hold a pocket, AggroState
/// hands them here instead of the hunt. The fight decides the pocket and the check (FightBoard, HidingPocket) for everyone on
/// one frame; each enemy takes up a new hold in their own time (CatchUp), so a fight doesn't stop in lockstep, and leaves
/// one at once. A plain class the controller owns, like EnemyBeat: no serialized field lives here, and the tuning it needs
/// is read from the controller.
/// Once they hold, they close in on where she went down at Patrol Speed times Cover Move Factor, gun up on it and never firing at it (firing on
/// sight runs beside this in AggroState), and stand at their gun's Min Distance, where a mate's spot is too near ahead, or
/// where the walk can't go on. The lead of the check (Fight.Checker) walks on to where she went down instead.
/// </summary>
public class EnemyHold
{
    // What an enemy does about their fight's hold: hunt (no hold, or one they don't know of), hold it, or search, the
    // pocket they held having been found empty.
    private enum Order { Hunt, Hold, Search }

    private const float NoiseFaceTime = 0.5f;   // they face a noise of hers this long, then go back to watching
    private const float HoldSpacing = 1.2f;     // closing in, a mate's spot within this of a point this far ahead stops them: they string out down a corridor instead of stacking
    private const float MinAimReach = 1f;       // the gun's aim is never nearer than this: the lead walks onto the spot they face, and a point at their own feet gives no direction

    private readonly EnemyController _enemy;

    // What they act on, and the pocket it is about (null while they hunt).
    private Order _acted;
    private HidingPocket _pocket;

    // A hold the fight began that they haven't taken up yet, and when their pause for it runs out.
    private bool _pending;
    private Order _pendingOrder;
    private int _pendingHold;   // HidingPocket.HoldId of the change: a re-flood of it isn't a new change
    private float _pause;
    private float _due;

    private bool _warnedNoPocket;      // the misuse warning below, once per enemy: a caller stuck in it would warn every step

    // A noise of hers they face a moment, and the once-per-hold line for it: her revolver repeats.
    private float _noiseUntil;
    private Vector3 _noiseAt;
    private int _noiseHold = -1;

    // A noise of hers the board hasn't taken yet (TakeNoise): Hear runs outside its advance, so it is only recorded here.
    private bool _noiseUnreported;
    private bool _noisePlaced;       // the unreported noise told where she stands (her gunshot or whip), at _noiseHer
    private Vector3 _noiseHer;

    // Closing in: where they stopped (claimed in the fight, so mates' spacing sees it), and the place she went down it was
    // for: a re-flood that moves it has them close in again from where they stand.
    private bool _stopped;
    private Vector3 _stopSpot;
    private Vector3 _stopFor;
    private float _stoppedAt;        // when they stopped, for the board's Close In Beat
    private int _walkEndHold = -1;   // HoldId the "walk in can't go on" line was said for: once per enemy per hold
    private int _unarmedHold = -1;
    private int _nearHold = -1;      // HoldId the "within Min Distance" line was said for: a re-flood makes the walk end here again

    // Leading the check: the spot they walk to (picked once as they become the lead), and how it went.
    private bool _leading;
    private int _leadCheck = -1;   // Fight.CheckId the flags below were learnt in: flags of another check read as unset
    private bool _atSpot;
    private bool _leadFailed;
    private bool _hasCheckSpot;
    private Vector3 _checkSpot;

    public EnemyHold(EnemyController enemy)
    {
        _enemy = enemy;
    }

    /// <summary>
    /// They hold a pocket: their fight held one they know of (HidingPocket.KnownBy: they saw her go or were told, never
    /// psychic), their pause to take it up has run out, and the fight hasn't ended it (once taken up, only the fight ends
    /// it: HoldRules.ActsOnHold). Lose Sight Time waits
    /// meanwhile, and the hunt plan leaves them out. True too once they act on it being found empty (Searching), until
    /// they leave the hunt.
    /// </summary>
    public bool Holding => _acted != Order.Hunt;

    /// <summary>
    /// The pocket they held was found empty, or the check found nothing: AggroState.LostPlayer sends them to search, the
    /// same frame.
    /// </summary>
    public bool Searching => _acted == Order.Search;

    /// <summary>
    /// They hold the pocket proper: Holding without the search that follows a pocket found empty. What turns on eyes and ears
    /// (the cone gate on her sight, her noise turning them) is for a watch that is still on: an enemy about to leave Aggro
    /// to search has no pocket left to watch and keeps the all-round sight the hunt gives.
    /// </summary>
    public bool HoldsPocket => _acted == Order.Hold;

    /// <summary>
    /// The fight holds a pocket they know of and they haven't taken it up yet: their reaction pause before a hold is still
    /// running (CatchUp). Holding stays false meanwhile, so AggroState reads this not to leave for a search the moment
    /// they reach their place while their mates settle into the hold.
    /// </summary>
    public bool HoldPending => _pending && _pendingOrder == Order.Hold;

    /// <summary>
    /// In their pause to take up a hold (HoldPending), where she went down and the speed to make for it: AggroState keeps
    /// them on it until the pause runs out. The speed eases from the hunt's to the hold's over their own pause, so each
    /// slows at their own rate. Kept at a run, a third of them were on top of her before they had taken the hold up; all
    /// dropped to a walk when the fight decides, they slowed as one.
    /// </summary>
    public bool TryGetPendingSpot(out Vector3 wentDown, out float speed)
    {
        HidingPocket pocket = HoldPending ? _enemy.Fight?.Pocket : null;
        wentDown = pocket != null ? pocket.Fact.Position : default;
        speed = Mathf.Lerp(HoldSpeed, _enemy.HuntSpeed, _pause > 0f ? (_due - Time.time) / _pause : 0f);
        return pocket != null;
    }

    /// <summary>The pocket they hold. Null while they hunt.</summary>
    public HidingPocket Pocket => _pocket;

    /// <summary>
    /// Their eyes are on the pocket, so what is in their cone with a clear line counts as seen (HidingPocket.Refresh): they
    /// hold it and aren't reloading, their eyes on the gun. A way out their walk turns them from falls outside the cone,
    /// which Refresh tests for each exit.
    /// </summary>
    public bool Watching => HoldsPocket && !(_enemy.IsArmed && _enemy.Arms.IsReloading);

    /// <summary>They lead the check and stand where it goes (within HeldSpot.Reach of their check spot).</summary>
    public bool AtSpot => _atSpot && InLeadCheck;

    /// <summary>
    /// They lead the check and their walk there can't be made: no ground to stand on near where she went down, or the walk
    /// ended Blocked or with no path. Warned; the board bars them and the next nearest leads. Cleared when they stop leading.
    /// </summary>
    public bool LeadFailed => _leadFailed && InLeadCheck;

    // The flags are for the check they were set in. A new check (even one that picks them again) hasn't been noticed by their
    // own tick yet, and reading the last one's "standing there" judged the pocket looked at with nobody walking to it. No check has id -1, which a non-lead's unset id would match: the >= 0 keeps that from reading as a check (their flags are false then anyway).
    private bool InLeadCheck => _leadCheck >= 0 && _enemy.Fight != null && _leadCheck == _enemy.Fight.CheckId;

    /// <summary>
    /// They hold the pocket, don't lead, and have stopped closing in (at Min Distance, behind a mate, or where their walk
    /// ended), since `since`. The board sends the check in once every holder has, a Close In Beat after the last.
    /// </summary>
    public bool ClosedIn(out float since)
    {
        since = _stoppedAt;
        return HoldsPocket && _stopped && !_leading;
    }

    /// <summary>Where they stopped closing in, for the overlay. False while they walk, lead or hunt.</summary>
    public bool TryGetStopSpot(out Vector3 spot)
    {
        spot = _stopSpot;
        return _stopped;
    }

    /// <summary>Where they walk to check, as the lead, for the overlay. False unless they lead with a spot.</summary>
    public bool TryGetCheckSpot(out Vector3 spot)
    {
        spot = _checkSpot;
        return _leading && _hasCheckSpot;
    }

    /// <summary>
    /// A sound of Ruby's own reached them (EnemySenses.Hear: her gunshot or whip, or an impact that is no bullet's): they
    /// face it for Noise Face Time, then go back to watching. Hearing it is no notice of her: what they do about it is the
    /// stimulus map's business, as for any hearer. her is where the sound places Ruby herself, for her gunshot or whip
    /// (what Hear teaches them as Heard), and null for an impact, which lands where the thing fell, not where she stands:
    /// the board judges it against the pocket (near: the check goes in; elsewhere: the hold ends). Nothing unless they hold the pocket (HoldsPocket) or are in their pause to take it up (HoldPending): a noise of hers near the hold sends someone in whoever hears it.
    /// </summary>
    public void OnNoise(Vector3 at, Vector3? her)
    {
        if (!HoldsPocket && !HoldPending) return;
        Record(at, her, $"hears Ruby at {at}");
    }

    /// <summary>
    /// They see the chain drag or throw a mate (EnemyReactions.SeeAttack), which places her as surely as her gunshot: handed
    /// to the board the same way, judged near or elsewhere against the pocket. Their Heard fact of it once ended the hold
    /// through KnownBy; now that only the board ends a hold taken up (HoldRules.ActsOnHold), left here it would keep them
    /// watching a crate while she threw their mate from across the map. Nothing unless they hold the pocket or are in
    /// their pause to take it up.
    /// </summary>
    public void OnSeenAttack(Vector3 her, string what)
    {
        if (!HoldsPocket && !HoldPending) return;
        Record(her, her, $"sees {what} and so where Ruby is, {her}");
    }

    // A sign of her for the board to take (TakeNoise), turned to for Noise Face Time; heard says what it was, for the log.
    private void Record(Vector3 at, Vector3? her, string heard)
    {
        // A placed noise isn't overwritten by an unplaced one before the board takes it: the shot that told where she is still counts.
        if (!_noiseUnreported) _noisePlaced = false;
        if (her.HasValue)
        {
            _noisePlaced = true;
            _noiseHer = her.Value;
        }
        _noiseUnreported = true;
        _noiseAt = at;
        _noiseUntil = Time.time + NoiseFaceTime;
        // Once per enemy per hold: Hear already says each stimulus, and her revolver repeats.
        int hold = HoldsPocket ? _pocket.HoldId : _pendingHold;
        if (_noiseHold == hold) return;
        _noiseHold = hold;
        DebugLog.Info($"{_enemy.name} {heard}: they face it for {NoiseFaceTime:0.#} s, then watch the pocket again (said once per enemy per hold).", _enemy);
    }

    /// <summary>
    /// Where the gun points while they hold and don't have her: where the body faces, at the distance of what they turn
    /// to, so it settles on it as they turn and never jumps ahead of the body.
    /// </summary>
    public Vector3 AimPoint { get; private set; }

    /// <summary>The gun is up on AimPoint while they hold (AggroState.HoldShoot still keeps it within range, and never fires it).</summary>
    public bool Aims { get; private set; }

    /// <summary>
    /// A noise of hers they heard that the board hasn't taken yet, once: FightBoard's advance judges it against the pocket
    /// (near starts the check, elsewhere ends the hold; OnNoise runs in Hear, outside the advance, so it only records).
    /// placed, with her, when one of the noises since the last take told where she stands (OnNoise).
    /// </summary>
    public bool TakeNoise(out bool placed, out Vector3 her)
    {
        placed = _noiseUnreported && _noisePlaced;
        her = _noiseHer;
        bool pending = _noiseUnreported;
        _noiseUnreported = false;
        _noisePlaced = false;
        return pending;
    }

    /// <summary>
    /// Once a frame, from FightBoard's advance, after the fight has decided its hold (the user's pick 1A, after step 2's
    /// second play-test: "They all stop at the same time, all start moving at the same time"). What the fight says for
    /// them now is compared with what they act on. A hold beginning (or a new one replacing it) is taken up after a pause
    /// of their own, rolled between Reaction Time Min and Max when they first see it and rolled afresh if it changes again
    /// first; until then they keep making for where she went down. A hold ending, back to the hunt or to search a pocket found empty, is acted
    /// on at once (the user, 2026-12-08: no pause after a hold). Firing on sight is never held up: it doesn't come through
    /// here. Written in Intel's advance, before the enemies, so the table's LostPlayer reads
    /// this frame's answer. True when they let go of a hold, or of their pause for one, on this call (back to the hunt), so the fight's hunt plan
    /// can take them on this frame.
    /// </summary>
    public bool CatchUp()
    {
        HidingPocket fightPocket = _enemy.Fight?.Pocket;
        // KnownBy decides who takes a hold up; once they have (or are in their pause for it), only the board ends it
        // (HoldRules.ActsOnHold says why: a noise of hers the board judged near pulled each hearer off the hold).
        bool fightHolds = fightPocket != null;
        bool takenUp = fightHolds && _acted != Order.Hunt && _pocket != null && _pocket.HoldId == fightPocket.HoldId;
        bool pendingIt = fightHolds && HoldPending && _pendingHold == fightPocket.HoldId;
        bool knows = HoldRules.ActsOnHold(fightHolds, _enemy.CurrentState is AggroState,
            fightHolds && fightPocket.KnownBy(_enemy), takenUp, pendingIt);
        Order wanted = !knows ? Order.Hunt : _enemy.Fight.PocketFoundEmpty ? Order.Search : Order.Hold;
        int hold = wanted == Order.Hunt ? 0 : fightPocket.HoldId;

        if (wanted == _acted && (wanted == Order.Hunt || hold == _pocket.HoldId))
        {
            // Nothing to act on. A re-flood of the hold they hold is the same hold: they take its newest flood at once,
            // so the aim follows it, and a change they hadn't acted on that changed back is forgotten.
            if (wanted != Order.Hunt) _pocket = fightPocket;
            // A hold that ended in their pause for it: they were making for it, not hunting, so the plan takes them now too.
            bool dropped = HoldPending && wanted == Order.Hunt;
            _pending = false;
            return dropped;
        }

        // Only taking up a hold waits: leaving one, to hunt or to search, is acted on this frame.
        if (wanted == Order.Hold)
        {
            if (!_pending || _pendingOrder != wanted || _pendingHold != hold)
            {
                _pending = true;
                _pendingOrder = wanted;
                _pendingHold = hold;
                _pause = Random.Range(_enemy.ReactionTimeMin, _enemy.ReactionTimeMax);
                _due = Time.time + _pause;
            }
            if (Time.time < _due) return false;
        }

        Order was = _acted;
        HidingPocket left = _pocket;
        _acted = wanted;
        if (was == Order.Hold && wanted == Order.Hunt) _enemy.Movement.BreakIntoRun();
        _pocket = wanted == Order.Hunt ? null : fightPocket;
        _pending = false;
        // Where they stood for the hold they have just let go of or replaced: its claim goes now.
        ClearPlace();
        // A noise of hers heard in their pause for this very hold (OnNoise keys it by _pendingHold) carries into it: cleared,
        // one who turned to her shot snapped back the moment they took the hold up, and said "hears Ruby" twice for it.
        if (wanted != Order.Hold || _noiseHold != hold) ClearNoise();

        switch (wanted)
        {
            case Order.Hold:
                DebugLog.Info($"{_enemy.name} holds where Ruby went down, {_pocket.Fact.Position}, after {_pause:0.##} s: they close in on it, slowly, gun up and holding their fire.", _enemy);
                break;
            case Order.Hunt:
                DebugLog.Info($"{_enemy.name} lets go of the pocket at {left.Fact.Position}: back to the hunt.", _enemy);
                break;
            // Order.Search: AggroState.Exit says it as they leave the hunt to search.
        }
        return was != Order.Hunt && wanted == Order.Hunt;
    }

    /// <summary>
    /// A step of holding: the lead walks to check where she went down; everyone else closes in on it, or stands where they
    /// stopped. Body and gun are turned on Ruby when she is in sight (so the gun the hunt fires at her isn't turned across
    /// the body), on a noise of hers for Noise Face Time, else on where she went down (the lead: on their check spot). Never
    /// on a way out of the pocket: the nearest one was often beside or behind them, since ground they aren't facing counts
    /// as hidden, so they turned their back on her and walked in backwards.
    /// The gun is held where the body faces, so the body turns at Turn Speed and the aim follows it.
    /// </summary>
    public void FixedTick(bool inSight)
    {
        if (_pocket == null)
        {
            // Holding is the only way here and needs a pocket: a caller that skipped it would hold nothing.
            if (!_warnedNoPocket)
            {
                _warnedNoPocket = true;
                Debug.LogWarning($"{_enemy.name} was asked to hold a hiding pocket while holding none: they stand where they are (said once).", _enemy);
            }
            _enemy.Stop();
            Aims = false;
            return;
        }

        Fight fight = _enemy.Fight;
        bool leads = fight != null && fight.Pocket == _pocket && fight.Checker == _enemy;
        int check = leads ? fight.CheckId : -1;
        if (leads != _leading || check != _leadCheck) SetLeading(leads, check);

        Vector3 look = _leading && _hasCheckSpot ? _checkSpot : _pocket.Fact.Position;
        Vector3 faceAt = inSight && _enemy.PlayerTransform != null ? _enemy.PlayerTransform.position
            : Time.time < _noiseUntil ? _noiseAt
            : look;

        if (_leading) Lead(fight, inSight, faceAt);
        else CloseIn(fight, inSight, faceAt);

        Aims = true;
        Vector3 forward = _enemy.transform.forward;
        forward.y = 0f;
        Vector3 position = _enemy.transform.position;
        Vector3 aim = position + forward.normalized * Mathf.Max(VelocityUtil.FlatDistance(position, faceAt), MinAimReach);
        aim.y = _pocket.Fact.Position.y;   // her root height, as the pocket's sight is tested at
        AimPoint = aim;
    }

    // Not the lead: towards where she went down, slowly, gun on it, until the gun's Min Distance, a mate's spot too near
    // ahead, or a walk that can't go on. Then they stand there, claiming it, until the place she went down moves (a re-flood)
    // or they lead. Already inside Min Distance they stand where they are: backing off would be a step away from the crate
    // with nothing to gain. Unarmed, no Min Distance to stop at: they stand where they took it up.
    private void CloseIn(Fight fight, bool inSight, Vector3 faceAt)
    {
        Vector3 target = _pocket.Fact.Position;
        if (_stopped && VelocityUtil.FlatDistance(_stopFor, target) > 0.01f) Unstop(fight);
        if (_stopped)
        {
            Stand(inSight, faceAt);
            return;
        }

        if (!FiringSpots.TryGetBand(_enemy, out float near, out _))
        {
            if (_unarmedHold != _pocket.HoldId)
            {
                _unarmedHold = _pocket.HoldId;
                DebugLog.Info($"{_enemy.name} has no gun, so no Min Distance to close in to: they hold where they stand (said once per hold).", _enemy);
            }
            StopHere(fight, target);
            Stand(inSight, faceAt);
            return;
        }

        Vector3 position = _enemy.transform.position;
        NavResult result = NavResult.Moving;
        if (VelocityUtil.FlatDistance(position, target) > near)
        {
            // A point a spacing ahead along the way they are going: a mate who stopped there first has them stop behind, so a
            // corridor strings out instead of two walking into one place.
            if (fight != null && fight.IsTakenNear(position + Heading(position, target) * HoldSpacing, HoldSpacing, _enemy))
            {
                StopHere(fight, target);
                DebugLog.Info($"{_enemy.name} has a mate's spot within {HoldSpacing:0.#} m ahead: they stand where they are, {VelocityUtil.FlatDistance(position, target):0.#} m from where Ruby went down.", _enemy);
                Stand(inSight, faceAt);
                return;
            }
            result = _enemy.Movement.WalkFacing(target, Mathf.Max(near, HeldSpot.Reach), HoldSpeed, faceAt);
            if (result == NavResult.Moving) return;
        }

        // Within Min Distance (the walk's Arrived is the same), or a walk that can't go on: they stand where they are.
        StopHere(fight, target);
        if (result == NavResult.Moving || result == NavResult.Arrived)
        {
            if (_nearHold != _pocket.HoldId)
            {
                _nearHold = _pocket.HoldId;
                DebugLog.Info($"{_enemy.name} is within their gun's Min Distance ({near:0.#} m) of where Ruby went down: they stand there, gun on it (said once per enemy per hold).", _enemy);
            }
        }
        else if (_walkEndHold != _pocket.HoldId)
        {
            _walkEndHold = _pocket.HoldId;
            DebugLog.Info($"{_enemy.name}'s walk in on where Ruby went down can't go on ({result}: {_enemy.Navigator.FailureReason}): they stand where they are, {VelocityUtil.FlatDistance(_enemy.transform.position, target):0.#} m from it (said once per enemy per hold).", _enemy);
        }
        Stand(inSight, faceAt);
    }

    // The lead: to their check spot, slowly, facing it, until they stand there. No spacing: the lead goes where nobody else
    // does. A walk that ends anywhere but there fails, warned, and the board hands the check on.
    private void Lead(Fight fight, bool inSight, Vector3 faceAt)
    {
        if (_leadFailed || _atSpot || !_hasCheckSpot)
        {
            Stand(inSight, faceAt);
            return;
        }

        NavResult result = _enemy.Movement.WalkFacing(_checkSpot, HeldSpot.Reach, HoldSpeed, faceAt);
        if (result == NavResult.Moving) return;
        if (result == NavResult.Arrived)
        {
            _atSpot = true;
            DebugLog.Info($"{_enemy.name} stands where Ruby went down, {_checkSpot}, and looks.", _enemy);
        }
        else
        {
            _leadFailed = true;
            Debug.LogWarning($"{_enemy.name} can't get to where Ruby went down, {_checkSpot}, to check it ({result}: {_enemy.Navigator.FailureReason}): they stand where they are, and the next nearest leads.", _enemy);
        }
        Stand(inSight, faceAt);
    }

    // Becoming the lead picks the check spot once: the nearest walkable ground to where she went down that they can reach
    // (inside a prop, the ground beside it), so it doesn't move under them as the pocket re-floods. Their stop spot goes:
    // mates' spacing is for where people stand, and they are leaving it. Stopping leading forgets the check: they close in
    // again from wherever they stand, which inside Min Distance means they stand.
    private void SetLeading(bool leads, int check)
    {
        _leading = leads;
        _leadCheck = check;
        _atSpot = false;
        _leadFailed = false;
        _hasCheckSpot = false;
        if (!leads) return;

        Unstop(_enemy.Fight);
        Vector3 target = _pocket.Fact.Position;
        PathGrid floor = _enemy.Fight.Floor;
        string reason = null;
        if (floor == null) reason = "their fight is on no grid";
        else if (!floor.NearestReachable(_enemy.transform.position, target, _enemy.Intel.PocketReach, _enemy.PropRule, out _checkSpot))
            reason = "no reachable ground within Pocket Reach of where she went down";
        if (reason != null)
        {
            _leadFailed = true;
            Debug.LogWarning($"{_enemy.name} leads the check of where Ruby went down, {target}, but can't walk there: {reason}. The next nearest leads.", _enemy);
            return;
        }
        _hasCheckSpot = true;
        DebugLog.Info($"{_enemy.name} leads the check: they walk, slowly, to where Ruby went down, {_checkSpot}, gun up.", _enemy);
    }

    // The way they are going, flat: their velocity while they move, else straight at the target.
    private Vector3 Heading(Vector3 position, Vector3 target)
    {
        Vector3 velocity = VelocityUtil.Flatten(_enemy.Body.linearVelocity);
        if (velocity.sqrMagnitude > 0.01f) return velocity.normalized;
        Vector3 toward = target - position;
        toward.y = 0f;
        return toward.sqrMagnitude > 0.0001f ? toward.normalized : Vector3.zero;
    }

    // Hold movement is slow everywhere, closing in and leading alike: she sees them coming (spec: never Chase Speed).
    private float HoldSpeed => _enemy.PatrolSpeed * _enemy.CoverMoveFactor;

    private void StopHere(Fight fight, Vector3 target)
    {
        _stopped = true;
        _stoppedAt = Time.time;
        _stopSpot = _enemy.transform.position;
        _stopFor = target;
        fight?.Claim(_enemy, _stopSpot, target);
    }

    private void Unstop(Fight fight)
    {
        if (_stopped) fight?.Release(_enemy);
        _stopped = false;
    }

    // Stand where they are: turned on Ruby in sight, else turning at Turn Speed to where they face (where she went down, a noise).
    private void Stand(bool inSight, Vector3 faceAt)
    {
        _enemy.Stop();
        if (inSight) _enemy.Movement.FaceTarget();
        else _enemy.Movement.TurnToward(faceAt);
    }

    // Nothing of where they stood to hold carries over: a hold that ended, was replaced or left behind.
    private void ClearPlace()
    {
        Unstop(_enemy.Fight);
        _walkEndHold = -1;
        _unarmedHold = -1;
        _nearHold = -1;
        _leading = false;
        _hasCheckSpot = false;
        _leadCheck = -1;
        _atSpot = false;
        _leadFailed = false;
    }

    // The noise they face and its once-per-hold line: kept apart from ClearPlace so CatchUp can carry a noise heard in the
    // pause into the hold it was heard for.
    private void ClearNoise()
    {
        _noiseUntil = 0f;
        _noiseHold = -1;
    }

    /// <summary>Entering or leaving Aggro: nothing they were holding, or about to act on, carries over.</summary>
    public void Reset()
    {
        ClearPlace();
        ClearNoise();
        _acted = Order.Hunt;
        _pocket = null;
        _pending = false;
        Aims = false;
        AimPoint = default;
        _noiseUnreported = false;
        _noisePlaced = false;
    }
}
