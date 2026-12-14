using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One officer's part in holding the place Ruby went down (spec 2026-11-25-crate-fight): while they hold a pocket,
/// AggroState hands them here instead of the hunt, and they keep their gun on the pocket rather than walking to where
/// they guess she went. The fight decides the pocket (FightBoard, HidingPocket) for everyone on one frame; each officer
/// takes up a new hold in their own time (CatchUp), so a fight doesn't stop in lockstep, and leaves one at once. A plain class the
/// controller owns, like EnemyBeat: no serialized field lives here, and the tuning it needs is read from the controller.
/// Once they hold, they move to cover round the pocket (CoverSpots) at Cover Move Speed, gun up on it: cover that shields
/// them from her and still sees it, low (seen from the spot) or tall (seen from a step beside it, stepping back to reload).
/// With no cover they hold at a firing spot round the pocket and look for cover each second. Firing on sight runs beside
/// all of this (AggroState), never gated by it. They don't watch without a break: how often and how long they look away
/// from the pocket is their Discipline (spec 3), and Ruby's noise snaps their eyes back (OnNoise). The fight deals each a role by
/// headcount (CoverRoles): it decides what side of the band they ask cover on, whether they fire at the pocket while they hold
/// her down (Suppressing), and, for a lone Watcher, when they move to look again (Cover Patience). A pinching Flanker works round
/// to their side a hop at a time; in a double peek the Charger rushes the pocket's corner once the fight says so (Fight.Peek),
/// and the Coverer stops firing for the charge and steps out to peek after their Peek Delay.
/// </summary>
public class EnemyCover
{
    // What an officer does about their fight's hold: hunt (no hold, or one they don't know of), hold it, or search,
    // the pocket they held having been found empty.
    private enum Order { Hunt, Hold, Search }

    private const float CoverReach = 0.35f;    // how close a route to cover gets before they step the rest (the navigator stops within 0.5 m anyway)
    private const float StepRange = 0.6f;      // within this of cover the route has done its part: they step in a straight line the rest
    private const float Exact = 0.15f;         // on the spot: shielding is judged at it, not half a metre short
    private const float StepStuckTime = 0.75f; // a step that makes no progress this long is given up, and they watch from where they are
    private const float CornerReach = 0.4f;    // how close the Charger's rush gets to the corner before they count as there

    // Looking away. Discipline is the one knob (a model's, on the controller); these are its ends. A fixed rhythm would be a
    // timing to learn and walk by, so each interval and length is drawn about its value.
    private const float LookInterval = 3f;         // seconds between looks away at discipline 0; it stretches by 1 / (1 - discipline), so 0.5 looks every 6 s and 0.9 every 30 s
    private const float LookLongest = 1.5f;        // a look away at discipline 0 lasts this long, the sloppy officer's long glance
    private const float LookShortest = 0.3f;       // and at discipline 1 this long: a flick, were they ever to look
    private const float LookSpread = 0.2f;         // each interval and length is drawn within this share either side
    private const float NeverLooksAt = 0.999f;     // from here up they never look away: the interval would run past any fight, and 1 would divide by zero
    private const float LookDistance = 3f;         // how far off the point they turn to is put: only its direction turns them, the overlay draws it
    private const float NoiseFaceTime = 0.5f;      // they face a noise of hers this long, then go back to watching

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

    private bool _warnedNoPocket;      // the misuse warning below, once per officer: a caller stuck in it would warn every step

    // Looking away: when they next do, whether they are and until when, and what they turn to (a mate, else 90 degrees off the
    // pocket). A noise of hers has them face it a moment instead.
    private bool _lookScheduled;
    private float _nextLook;
    private bool _lookingAway;
    private float _lookEnd;
    private Vector3 _lookAt;
    private bool _lookAtMate;
    private float _noiseUntil;
    private Vector3 _noiseAt;
    private int _lookHold = -1;                // HoldId the once-per-hold look line was said for
    private int _noiseHold = -1;               // and the once-per-hold line for her noise: her revolver repeats
    private bool _warnedNoLookFacing;

    // Their role in the hold (the fight's CoverRoles deal) and the side it asked: a change repicks their cover. A Watcher out of
    // patience asks for a new look, once per Cover Patience.
    private CoverRole _role;
    private float? _bearing;
    private bool _lookPick;
    private bool _firingLook;        // walking to a no-cover look's firing spot (LookFromFiringSpot): the pick keeps it until they arrive
    private float _nextLookMove;
    private float _lookSince;                  // when the look spot they walk to was picked: a sign of her after it ends the look
    private bool _saidLookKept;                // once per look
    private int _noLookHold = -1;              // HoldId the once-per-hold "no cover, so no new look" line was said for

    // The last sign of Ruby they met themselves: a sighting, or a noise of hers (which the board also folds into the fight's Hold
    // Time clock in its advance: Hear runs outside it, so it only records the noise here).
    private float _lastSign = float.NegativeInfinity;
    private bool _noiseUnreported;
    private float _noiseSignAt;
    private bool _noisePlaced;       // the unreported noise told where she stands (her gunshot or whip), at _noiseHer
    private Vector3 _noiseHer;

    // Suppressing fire: standing exactly where they watch from (set by the walk, this step), and where the shots go.
    private bool _settled;
    // A Flanker who has stood at a place of theirs in this hold: the walk in was slow, and every hop round the pocket from
    // here is at Chase Speed (the user's ruling, 2026-12-14). The slow walk in gives her time to see them coming; the pinch
    // itself, at cover pace, crept round with no pressure on her, worst of all with no cover to creep between.
    private bool _flankRushes;
    private bool _hasSuppressAt;
    private Vector3 _suppressAt;
    private bool _warnedNoMuzzle;

    // Where they stand to hold. Cover first; with none, a firing spot round the pocket; with neither, where they are.
    private bool _hasCover;
    private CoverSpot _cover;
    private readonly HeldSpot _firing = new();
    private bool _noCover;
    private int _noCoverHold = -1;             // HoldId they said it for: said once per hold, not for each re-flood of it
    private int _noSpotHold = -1;
    private int _foundHold = -1;               // HoldId each once-only line was said for, so a spot flickering at the margin can't repeat it
    private int _firingHold = -1;
    private int _flankFarHold = -1;
    private int _flankOpenHold = -1;
    private int _seenHold = -1;
    private readonly PickCadence _picks = new();   // one cadence for cover and the firing spot: a pick tries cover first
    private Vector3 _aimTarget;                // the exit nearest them, where the gun is kept: refreshed with each pick
    // With neither cover nor a firing spot, closing in until they have the pocket in a clear line and in range: the HoldId each
    // once-only line was said for, and the hold whose walk in failed, so a blocked walk isn't asked again every step.
    private int _closeInHold = -1;
    private int _closeInSeenHold = -1;
    private int _closeInFailedHold = -1;
    private bool _hasAimTarget;

    // The Charger's rush (the double peek): the corner they run to, picked once a charge, and whether they got there or gave it up.
    // Pocket cells by grid cell, for the corner's "outside the pocket": shared, as one officer picks at a time on the main thread.
    private bool _hasCorner;
    private Vector3 _corner;
    private bool _atCorner;
    private bool _chargeGaveUp;
    private int _noCornerHold = -1;
    private static readonly HashSet<Vector2Int> Hidden = new();

    // The last bit of a walk to cover is a step, not a route: a watchdog gives it up when it makes no progress.
    private Vector3 _stepFor;
    private float _stepBest = float.PositiveInfinity;
    private float _stepSince;
    private bool _stepGaveUp;

    public EnemyCover(EnemyController enemy)
    {
        _enemy = enemy;
    }

    /// <summary>
    /// They hold a pocket: their fight held one they know of (HidingPocket.KnownBy: they saw her go or were told, never
    /// psychic), their pause to take it up has run out, and the fight hasn't ended it. Lose Sight Time waits
    /// meanwhile, and the hunt plan leaves them out. True too once they act on it being found empty (Searching), until
    /// they leave the hunt.
    /// </summary>
    public bool Holding => _acted != Order.Hunt;

    /// <summary>
    /// The pocket they held was found empty: AggroState.LostPlayer sends them to search, the same frame.
    /// </summary>
    public bool Searching => _acted == Order.Search;

    /// <summary>
    /// They hold the pocket proper: Holding without the search that follows a pocket found empty. What turns on eyes and ears
    /// (the cone gate on her sight, her noise snapping them round) is for a watch that is still on: an officer about to leave
    /// Aggro to search has no pocket left to watch and keeps the all-round sight the hunt gives.
    /// </summary>
    public bool HoldsPocket => _acted == Order.Hold;

    /// <summary>
    /// The fight holds a pocket they know of and they haven't taken it up yet: their reaction pause before a hold is still
    /// running (CatchUp). Holding stays false meanwhile, so AggroState reads this not to leave for a search the moment
    /// they reach their place while their mates settle into the hold.
    /// </summary>
    public bool HoldPending => _pending && _pendingOrder == Order.Hold;

    /// <summary>They have a cover spot claimed (CoverSpots), walking to it or standing at it.</summary>
    public bool HasCover => _hasCover;

    /// <summary>
    /// They stand where they hold, as of their last step: at their cover's watch point, at their firing spot, or where they hold with
    /// neither; for the Charger, at the corner or where they gave the charge up. The double peek's Pin Time waits for both of the pair.
    /// </summary>
    public bool InPlace => _settled;

    /// <summary>The Charger has reached the pocket's corner.</summary>
    public bool AtCorner => _atCorner;

    /// <summary>The Charger's rush is over, at the corner or given up where they stand: the board moves the peek on to the Coverer.</summary>
    public bool ChargeOver => _atCorner || _chargeGaveUp;

    /// <summary>The corner the Charger rushes, for the overlay. False with no charge under way.</summary>
    public bool TryGetCorner(out Vector3 corner)
    {
        corner = _corner;
        return _hasCorner;
    }

    /// <summary>
    /// The pick found no cover round the pocket: the user's pick A, a rule and not a fault. They hold at a firing spot in range
    /// and look for cover each second. The overlay marks them. False again once they find some.
    /// </summary>
    public bool NoCover => _noCover;

    /// <summary>Their cover spot, for the overlay. False with none.</summary>
    public bool TryGetSpot(out CoverSpot spot)
    {
        spot = _cover;
        return _hasCover;
    }

    /// <summary>The pocket they hold. Null while they hunt.</summary>
    public HidingPocket Pocket => _pocket;

    /// <summary>
    /// Their eyes are on the pocket, so what is in their cone with a clear line counts as seen (HidingPocket.Refresh): they
    /// hold it, aren't looking away (LookingAway) and aren't reloading, their eyes on the gun. A walk between covers isn't a
    /// look away of its own: a way out it turns them from falls outside the cone, which Refresh tests for each exit.
    /// </summary>
    public bool Watching => Holding && !LookingAway && !(_enemy.IsArmed && _enemy.Arms.IsReloading);

    /// <summary>
    /// They are looking away from the pocket at the moment, a rule of their Discipline. Ends by itself, so a hold that
    /// leaves them unticked (a draw beat between steps) can't keep them looking away.
    /// </summary>
    public bool LookingAway => _lookingAway && Time.time < _lookEnd;

    /// <summary>What they turn to while looking away, for the overlay.</summary>
    public Vector3 LookPoint => _lookAt;

    /// <summary>
    /// A sound of Ruby's own reached them (EnemySenses.Hear: her gunshot or whip, or an impact that is no bullet's): any look
    /// away ends and they face it for Noise Face Time, then go back to watching. Hearing it is no notice of her: what they do
    /// about it is the stimulus map's business, as for any hearer. her is where the sound places Ruby herself, for her gunshot
    /// or whip (what Hear teaches them as Heard), and null for an impact, which lands where the thing fell, not where she
    /// stands: the board ends the hold when it places her beyond the pocket's reach. Nothing unless they hold the pocket (HoldsPocket).
    /// </summary>
    public void OnNoise(Vector3 at, Vector3? her)
    {
        if (!HoldsPocket) return;
        bool wasAway = LookingAway;
        // A sign of her, for Cover Patience and the fight's Hold Time (the user's pick, 2026-11-26): recorded here, taken by the board.
        _lastSign = Time.time;
        _noiseSignAt = Time.time;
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
        _lookingAway = false;
        // No look away begins while the noise is being faced: one at the moment of a shot would look away from it.
        if (_lookScheduled) _nextLook = Mathf.Max(_nextLook, _noiseUntil);
        // Once per officer per hold: Hear already says each stimulus, and her revolver repeats.
        if (_noiseHold == _pocket.HoldId) return;
        _noiseHold = _pocket.HoldId;
        DebugLog.Info($"{_enemy.name} hears Ruby at {at}: {(wasAway ? "they stop looking away and " : "")}they face it for {NoiseFaceTime:0.#} s, then watch the pocket again (said once per officer per hold).", _enemy);
    }

    /// <summary>
    /// Where the gun points while they hold and don't have her: where the body faces, at the nearest exit's distance, so
    /// it settles on the exit as they turn to it and never jumps ahead of the body.
    /// </summary>
    public Vector3 AimPoint { get; private set; }

    /// <summary>The gun is up on AimPoint while they hold (AggroState.HoldShoot still keeps it within range).</summary>
    public bool Aims { get; private set; }

    /// <summary>
    /// They hold her down with fire (spec 6): a Watcher, a Holder, a Flanker standing still (the pinch: whoever isn't moving), or the
    /// Coverer before the charge, settled where they hold (their cover's watch point, or with no cover a firing spot or where they
    /// stand, in range of the pocket) with their eyes on the pocket (not looking away, not facing a noise). AggroState.HoldShoot adds what only it knows (not tracking her, the gun loaded, Ruby on her feet) and fires at
    /// SuppressPoint. The Charger never does: they go in.
    /// </summary>
    public bool Suppressing { get; private set; }

    /// <summary>
    /// Where suppressing fire goes: the pocket's exit nearest them, raised to Ruby's muzzle height over where she went down, so
    /// the bullets strike the cover. Refreshed with each pick, not each step, as the aim target is.
    /// </summary>
    public Vector3 SuppressPoint => _suppressAt;

    /// <summary>
    /// A Watcher's Cover Patience has run out and they have no cover to look from (a rule, said once per hold): the overlay marks
    /// them, since nothing else shows why no look follows.
    /// </summary>
    public bool NoLook => _role == CoverRole.Watcher && !_hasCover && !_firingLook && _pocket != null && _noLookHold == _pocket.HoldId
        && Time.time - LastSign >= _enemy.CoverPatience;

    /// <summary>
    /// The last time they, or their fight, had a sign of Ruby: the newest of the fight's (her in contact, or a noise of hers a
    /// holder heard, as the board saw it), the pocket's own sighting, and their own noise or sighting not yet folded into the
    /// fight's. A Watcher's Cover Patience counts from it. Read in steps and never by the table, so LostPlayer reads nothing it wrote.
    /// </summary>
    public float LastSign
    {
        get
        {
            float sign = _lastSign;
            if (_enemy.Fight != null) sign = Mathf.Max(sign, _enemy.Fight.LastContact);
            if (_pocket != null) sign = Mathf.Max(sign, _pocket.Fact.Time);
            return sign;
        }
    }

    /// <summary>
    /// A noise of hers they heard that the board hasn't taken yet, once: FightBoard's advance folds it into the fight's Hold Time
    /// clock (Fight.NoteSign), where the global rule allows it (OnNoise runs in Hear, outside the advance). placed, with her,
    /// when one of the noises since the last take told where she stands (OnNoise).
    /// </summary>
    public bool TakeNoise(out float at, out bool placed, out Vector3 her)
    {
        at = _noiseSignAt;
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
    /// first; until then they carry on as they were. A hold ending, back to the hunt or to search a pocket found empty, is acted
    /// on at once (the user, 2026-12-08: no pause after a hold). Firing on sight is never held up: it doesn't come through
    /// here. Written in Intel's advance, before the enemies, so the table's LostPlayer reads
    /// this frame's answer. True when they let go of a hold on this call (back to the hunt), so the fight's hunt plan
    /// can take them on this frame.
    /// </summary>
    public bool CatchUp()
    {
        HidingPocket fightPocket = _enemy.Fight?.Pocket;
        bool knows = fightPocket != null && _enemy.CurrentState is AggroState && fightPocket.KnownBy(_enemy);
        Order wanted = !knows ? Order.Hunt : _enemy.Fight.PocketFoundEmpty ? Order.Search : Order.Hold;
        int hold = wanted == Order.Hunt ? 0 : fightPocket.HoldId;

        if (wanted == _acted && (wanted == Order.Hunt || hold == _pocket.HoldId))
        {
            // Nothing to act on. A re-flood of the hold they hold is the same hold: they take its newest flood at once,
            // so the aim follows it, and a change they hadn't acted on that changed back is forgotten.
            if (wanted != Order.Hunt) _pocket = fightPocket;
            _pending = false;
            return false;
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
        _pocket = wanted == Order.Hunt ? null : fightPocket;
        _pending = false;
        // The cover and firing spot they held were for the hold they have just let go of or replaced: claims go now.
        ClearPlace();

        switch (wanted)
        {
            case Order.Hold:
                DebugLog.Info($"{_enemy.name} holds where Ruby went down, {_pocket.Fact.Position}, after {_pause:0.##} s: they go to cover round it and keep their gun on it.", _enemy);
                break;
            case Order.Hunt:
                DebugLog.Info($"{_enemy.name} lets go of the pocket at {left.Fact.Position}: back to the hunt.", _enemy);
                break;
            // Order.Search: AggroState.Exit says it as they leave the hunt to search.
        }
        return was != Order.Hunt && wanted == Order.Hunt;
    }

    /// <summary>
    /// A step of holding: they go to their cover (or, with none, a firing spot round the pocket) slowly, body and gun
    /// turned on the pocket's nearest exit the whole way, and stand there. With Ruby in sight (she popped out within reach
    /// of it) they face her instead, so the gun the hunt fires at her
    /// isn't turned across the body. The gun is held where the body faces, at the exit's distance: a re-flood or a patch
    /// shrinking under the watch moves the exits, and fed straight to the body and the gun it snapped both round, so the
    /// body turns at Turn Speed and the aim follows it. Should the fight have let the pocket go before CatchUp acts on it,
    /// they go on to the spot they had and pick no new one: the claims went with the pocket.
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
            Suppressing = false;
            return;
        }

        Fight fight = _enemy.Fight;
        bool live = fight != null && fight.Pocket == _pocket;
        TakeRole(fight, live, inSight);
        // The Charger's rush once the fight has started it: no cover picks meanwhile, and no look away, which would turn them from
        // the corner they run at.
        bool charging = live && _role == CoverRole.Charger && fight.PeekCharger == _enemy && fight.Peek != PeekPhase.Settling;
        // The check before the hold gives up (FightBoard, Hold Time): the same walk to the corner as a charge, but slowly, so she
        // has time to see them coming round. A Charger already charging keeps their rush.
        bool checking = live && !charging && fight.Checker == _enemy;
        if (!charging && !checking) ClearCharge();
        if (live && !charging && !checking && (_picks.Asked || _picks.Scheduled) && _picks.Ready) Pick(fight);
        if (!_hasAimTarget) RefreshAimTarget();
        TickLook(inSight || charging || checking);

        // Ruby in sight first, then a noise of hers, then a look away; otherwise the exit. Everything below turns through
        // this one point, at Turn Speed, so a look away is a turn of the body (the cone follows it) and a walk's own turn
        // can't fight a second one.
        Vector3 faceAt = inSight && _enemy.PlayerTransform != null ? _enemy.PlayerTransform.position
            : Time.time < _noiseUntil ? _noiseAt
            : LookingAway ? _lookAt
            : _aimTarget;
        _settled = false;
        if (charging) Charge(fight, inSight, faceAt, _enemy.ChaseSpeed, "rushes");
        else if (checking) Charge(fight, inSight, faceAt, _enemy.PatrolSpeed * _enemy.CoverMoveFactor, "walks, slowly, to");
        else if (_hasCover)
        {
            // Tall cover: watch from the peek, and step back behind it while the gun is down to reload. The Coverer stays behind it
            // too from the charge until their Peek Delay after the Charger reaches the corner, then steps out: her turning on the
            // Charger shows her to them.
            bool reloading = _enemy.IsArmed && _enemy.Arms.IsReloading;
            bool waitingToPeek = live && _role == CoverRole.Coverer
                && (fight.Peek == PeekPhase.Charging || (fight.Peek == PeekPhase.Peeking && Time.time < fight.PeekSince + _enemy.PeekDelay));
            Approach(_cover.Low || reloading || waitingToPeek ? _cover.Stand : _cover.Peek, true, faceAt, inSight);
        }
        else if (_firing.Has) Approach(_firing.Spot, false, faceAt, inSight);
        else HoldOrCloseIn(inSight, faceAt);
        if (_settled && _role == CoverRole.Flanker && !_flankRushes)
        {
            _flankRushes = true;
            DebugLog.Info($"{_enemy.name} is in place for the pinch: every hop round the pocket from here is at Chase Speed.", _enemy);
        }

        Aims = !LookingAway;
        // Holding her down needs the gun up on the pocket and eyes on it: not while they look away or face a noise of hers.
        // Not once the pocket is found empty (HoldsPocket): they are about to search, and nothing is left to hold down. The
        // Coverer stops once the Charger starts moving (the user's ruling), so nobody fires past a mate running in. Without cover
        // they hold her down from a firing spot too (the user's ruling: a role that pins her pins her from wherever it holds), but
        // only in range: out of range the no-spot rule has their gun down. A cover stand is always inside the band.
        bool holdsDown = _role is CoverRole.Watcher or CoverRole.Holder or CoverRole.Flanker
            || (_role == CoverRole.Coverer && live && fight.Peek == PeekPhase.Settling);
        bool inRange = _hasCover || (_enemy.IsArmed && _enemy.Arms.InRange(_pocket.Centre));
        Suppressing = live && HoldsPocket && _settled && inRange && _hasSuppressAt && Aims && Time.time >= _noiseUntil && holdsDown && !checking;
        Vector3 forward = _enemy.transform.forward;
        forward.y = 0f;
        Vector3 position = _enemy.transform.position;
        Vector3 aim = position + forward.normalized * VelocityUtil.FlatDistance(position, _aimTarget);
        aim.y = _aimTarget.y;
        AimPoint = aim;
    }

    // What the fight dealt them for this hold (CoverRoles). A change repicks their cover at once: a role asks for a side of the band
    // (the Watcher the far half, an extra Holder a side nobody watches). Not live (the fight has let the pocket go) they hold no
    // role, so nothing is fired at a pocket the fight no longer holds. A Watcher with no sign of her for Cover
    // Patience (the user: "they need to see Ruby again after 8 or so seconds") asks for a new look: they walk to another cover,
    // slowly, that sees the ground nobody has seen, still in the far half. It is a careful look from range, never a charge, and it
    // is what lets one officer do more than hold an empty crate for the Hold Time that remains.
    private void TakeRole(Fight fight, bool live, bool inSight)
    {
        CoverRole role = live ? fight.RoleOf(_enemy) : CoverRole.None;
        float? bearing = null;
        if (live && fight.TryGetBearing(_enemy, out float side)) bearing = side;
        if (role != _role || bearing != _bearing)
        {
            DebugLog.Info($"{_enemy.name}'s role in the hold is now {role}{(bearing.HasValue ? $", asking cover on the side at {bearing.Value:0} degrees" : "")}.", _enemy);
            if (role != CoverRole.Flanker) _flankRushes = false;
            _role = role;
            _bearing = bearing;
            _picks.Ask();
            ClearCharge();
        }
        if (inSight) _lastSign = Time.time;

        // A look spot is held only until they arrive or a sign of her comes: after either the ordinary rule judges it.
        if (_hasCover && _cover.ForLook && (_settled || LastSign > _lookSince)) EndLook(fight, live);
        if (_firingLook && (!_firing.Has || _hasCover || _firing.At || LastSign > _lookSince)) _firingLook = false;

        if (_role != CoverRole.Watcher || inSight || Time.time < _nextLookMove) return;
        float quiet = Time.time - LastSign;
        if (quiet < _enemy.CoverPatience) return;
        _nextLookMove = Time.time + _enemy.CoverPatience;
        if (!_hasCover)
        {
            // No cover to move from, so the look is a walk to a firing spot that sees the ground nobody sees (the user's pick,
            // 2026-12-14). Skipped, a lone Watcher with no cover held a crate for the whole Hold Time without seeing one cell of
            // it, then hunted the ways out with her still behind it, or long gone, and nobody the wiser.
            if (!live) return;
            LookFromFiringSpot(fight, quiet);
            return;
        }
        _lookPick = true;
        _picks.Ask();
        DebugLog.Info($"{_enemy.name} has had no sign of Ruby for {quiet:0.#} s (Cover Patience {_enemy.CoverPatience:0.#} s): they look for another cover, slowly, that sees the ground nobody has seen, still in the far half of their band.", _enemy);
    }

    // A no-cover Watcher's look: slowly, to a firing spot in range that has the pocket in a clear line and sees some of the
    // ground nobody sees now (CoverSpots.SeesPocket, hiddenNow: the cover look's own test). The ordinary pick keeps it while they
    // walk (_firingLook), or the nearer spots it favours would turn the walk round; arriving or a sign of her ends it. None to be
    // had keeps the place they hold, said once per hold; the fight's Hold Time is still running out, and the check at its
    // end (FightBoard.CheckRunning) still looks.
    private void LookFromFiringSpot(Fight fight, float quiet)
    {
        HidingPocket pocket = _pocket;
        EnemyController who = _enemy;
        Vector3? avoid = _firing.Has ? _firing.Spot : who.transform.position;
        bool found = FiringSpots.TryPick(who, fight, pocket.Centre, fight.PocketReach(pocket), out Vector3 spot, avoid,
            must: at => CoverSpots.SeesPocket(who, at, pocket, hiddenNow: true));
        if (!found)
        {
            // The picker let go of their claim; the spot they hold stands.
            if (_firing.Has) fight.Claim(who, _firing.Spot, pocket.Centre);
            if (_noLookHold != pocket.HoldId)
            {
                _noLookHold = pocket.HoldId;
                DebugLog.Info($"{who.name} has had no sign of Ruby for {quiet:0.#} s (Cover Patience {who.CoverPatience:0.#} s) and has no cover: no firing spot in range sees the ground nobody sees either, so they keep their place and try again in {who.CoverPatience:0.#} s (said once per hold).", who);
            }
            return;
        }
        _firing.Take(spot);
        _firingLook = true;
        _lookSince = Time.time;
        RefreshAimTarget();
        DebugLog.Info($"{who.name} has had no sign of Ruby for {quiet:0.#} s (Cover Patience {who.CoverPatience:0.#} s) and has no cover: they walk, slowly, to a firing spot {VelocityUtil.FlatDistance(spot, pocket.Centre):0.#} m from the pocket that sees the ground nobody has seen.", who);
    }

    // The look spot is held no longer by the look's rule: the claim goes back to the ordinary one, so the next pick judges it as any
    // other spot. `live` is false once the fight has let the pocket go, and its claims went with it.
    private void EndLook(Fight fight, bool live)
    {
        _cover.ForLook = false;
        if (live) fight.ClaimCover(_enemy, _cover);
    }

    // The look-away clock. Discipline is read live, so retuning it in Play takes at the next look. In sight of her they never
    // begin a look away (she is in their cone, which is what they would turn from) and one under way ends. The clock is
    // pushed back for as long as they see her: left running, it would have run out by the time she ducks back after a long
    // exchange, and the glance would be a reaction to losing her instead of a random event. The interval is counted from the
    // start of a look, so the time between the starts is the interval and the gap is that less the look.
    private void TickLook(bool inSight)
    {
        float discipline = _enemy.Discipline;
        if (discipline >= NeverLooksAt)
        {
            _lookingAway = false;
            if (FirstLookOfHold()) DebugLog.Info($"{_enemy.name} never looks away from the pocket (Discipline {discipline:0.###}).", _enemy);
            return;
        }
        if (!_lookScheduled) ScheduleLook();

        if (inSight)
        {
            _lookingAway = false;
            ScheduleLook();
            return;
        }
        if (_lookingAway)
        {
            if (Time.time >= _lookEnd) _lookingAway = false;
            return;
        }
        if (Time.time < _nextLook) return;

        ScheduleLook();
        if (!TryPickLookPoint(out Vector3 at)) return;
        _lookAt = at;
        _lookingAway = true;
        _lookEnd = Time.time + Spread(Mathf.Lerp(LookLongest, LookShortest, discipline));
        if (FirstLookOfHold()) DebugLog.Info($"{_enemy.name} looks away from the pocket about every {LookInterval / (1f - discipline):0.#} s (from one look's start to the next) for about {Mathf.Lerp(LookLongest, LookShortest, discipline):0.##} s (Discipline {discipline:0.###}): they turn to {(_lookAtMate ? "a fight mate" : "90 degrees off it")}.", _enemy);
    }

    private void ScheduleLook()
    {
        _lookScheduled = true;
        _nextLook = Time.time + Spread(LookInterval / (1f - Mathf.Min(_enemy.Discipline, NeverLooksAt)));
    }

    // About a value, within Look Spread either side.
    private static float Spread(float value) => value * Random.Range(1f - LookSpread, 1f + LookSpread);

    // Once per officer per hold: the look away comes round every few seconds, and a re-flood of the hold is the same hold.
    private bool FirstLookOfHold()
    {
        if (_lookHold == _pocket.HoldId) return false;
        _lookHold = _pocket.HoldId;
        return true;
    }

    // Where a look away turns them: the nearest fight mate on their feet, if there is one, else 90 degrees off the pocket,
    // to a side drawn at random. False only for a body with no flat facing to turn from, which warns.
    private bool TryPickLookPoint(out Vector3 at)
    {
        Vector3 position = _enemy.transform.position;
        IReadOnlyList<EnemyController> members = _enemy.Fight != null ? _enemy.Fight.Members : null;
        EnemyController nearest = null;
        float best = float.PositiveInfinity;
        for (int i = 0; members != null && i < members.Count; i++)
        {
            EnemyController mate = members[i];
            if (mate == null || mate == _enemy || mate.Health.IsDead) continue;
            float d = VelocityUtil.FlatDistance(position, mate.transform.position);
            if (d >= best) continue;
            best = d;
            nearest = mate;
        }
        _lookAtMate = nearest != null;
        if (_lookAtMate)
        {
            at = nearest.transform.position;
            return true;
        }

        Vector3 toPocket = _aimTarget - position;
        toPocket.y = 0f;
        if (toPocket.sqrMagnitude < 0.0001f && !EnemyVision.TryFlatForward(_enemy.transform, out toPocket))
        {
            at = default;
            if (!_warnedNoLookFacing)
            {
                _warnedNoLookFacing = true;
                Debug.LogWarning($"{_enemy.name} stands on the pocket's aim point and has no flat facing, so there is no side to look away to: they go on watching (said once per officer).", _enemy);
            }
            return false;
        }
        at = position + Quaternion.Euler(0f, Random.value < 0.5f ? -90f : 90f, 0f) * toPocket.normalized * LookDistance;
        return true;
    }

    // Stand where they are: turned on Ruby in sight, else turning at Turn Speed to where they face (the exit, a noise, a look away).
    private void Hold(bool inSight, Vector3 faceAt)
    {
        _enemy.Stop();
        if (inSight) _enemy.Movement.FaceTarget();
        else _enemy.Movement.TurnToward(faceAt);
    }

    // To a place, slowly, facing: a route while it is far, then straight steps for the last bit of cover (exact), where
    // half a metre short can be out of the shield. A walk that cannot get there drops the spot and asks for another.
    private void Approach(Vector3 place, bool exact, Vector3 faceAt, bool inSight)
    {
        float distance = VelocityUtil.FlatDistance(_enemy.transform.position, place);
        // Slow, at Cover Move Speed, so she sees them coming; a Flanker in place rushes the hops round (see _flankRushes).
        float speed = _role == CoverRole.Flanker && _flankRushes ? _enemy.ChaseSpeed : _enemy.PatrolSpeed * _enemy.CoverMoveFactor;

        if (exact)
        {
            if (distance > StepRange) _stepGaveUp = false;
            if (distance <= Exact || (_stepGaveUp && VelocityUtil.FlatDistance(place, _stepFor) < 0.01f))
            {
                _settled = true;
                Hold(inSight, faceAt);
                return;
            }
            if (distance <= StepRange)
            {
                Step(place, distance, speed, faceAt, inSight);
                return;
            }
        }
        else
        {
            // Not exact means the firing spot: place is _firing.Spot, which StillAt reads.
            if (_firing.StillAt(_enemy.transform.position))
            {
                _settled = true;
                Hold(inSight, faceAt);
                return;
            }
        }

        NavResult result = _enemy.Movement.WalkFacing(place, exact ? CoverReach : HeldSpot.Reach, speed, faceAt);
        if (result == NavResult.Moving) return;
        if (result == NavResult.Arrived)
        {
            // Cover: the steps take it from here. A firing spot: they hold, in place.
            if (!exact)
            {
                _firing.Arrived();
                _settled = true;
            }
            Hold(inSight, faceAt);
            return;
        }

        // Blocked or unreachable: the spot is left alone for a while and they pick another at once.
        DebugLog.Info($"{_enemy.name} cannot get to their {(exact ? "cover" : "firing spot")} ({result}: {_enemy.Navigator.FailureReason}): they drop it and pick another.", _enemy);
        _picks.Failed(exact ? _cover.Stand : _firing.Spot);
        DropPlace();
        Hold(inSight, faceAt);
    }

    // One straight step at the spot, watched for progress: a prop or a mate in the way would have them pushing at it for
    // good, so after StepStuckTime without gaining ground they watch from where they stand, and say so.
    private void Step(Vector3 place, float distance, float speed, Vector3 faceAt, bool inSight)
    {
        if (VelocityUtil.FlatDistance(place, _stepFor) > 0.01f)
        {
            _stepFor = place;
            _stepBest = float.PositiveInfinity;
            _stepSince = Time.time;
            _stepGaveUp = false;
        }
        if (distance < _stepBest - 0.03f)
        {
            _stepBest = distance;
            _stepSince = Time.time;
        }
        else if (Time.time - _stepSince > StepStuckTime)
        {
            _stepGaveUp = true;
            _settled = true;
            DebugLog.Info($"{_enemy.name} cannot step the last {distance:0.##} m to their cover spot (something is in the way): they watch from where they stand.", _enemy);
            Hold(inSight, faceAt);
            return;
        }
        _enemy.Movement.StepFacing(place, speed, faceAt);
    }

    // The Charger's rush (spec 5, the double peek): at Chase Speed to the pocket's corner on their side, body and gun turned round it,
    // and there they stop and hold; firing on sight runs beside it, as everywhere. A walk that can't get there is given up where they
    // stand, said, and the charge counts as over, so the Coverer still peeks.
    private void Charge(Fight fight, bool inSight, Vector3 faceAt, float speed, string how)
    {
        if (ChargeOver)
        {
            _settled = true;
            Hold(inSight, faceAt);
            return;
        }
        if (!_hasCorner && !PickCorner(fight, how))
        {
            _chargeGaveUp = true;
            _settled = true;
            Hold(inSight, faceAt);
            return;
        }

        NavResult result = _enemy.Movement.WalkFacing(_corner, CornerReach, speed, faceAt);
        if (result == NavResult.Moving) return;
        _settled = true;
        if (result == NavResult.Arrived)
        {
            _atCorner = true;
            DebugLog.Info($"{_enemy.name} reaches the corner of the pocket at {_corner} and aims round it.", _enemy);
        }
        else
        {
            _chargeGaveUp = true;
            DebugLog.Info($"{_enemy.name} cannot get to the corner of the pocket ({result}: {_enemy.Navigator.FailureReason}): they give the charge up and hold where they stand.", _enemy);
        }
        Hold(inSight, faceAt);
    }

    // The corner (spec 5): the walkable cell just outside the pocket beside its exit nearest them, so on their own side: of that
    // exit's eight neighbours, those walkable and not hidden ground now, the one nearest them. Picked once a charge, so it doesn't
    // move under them as the watch shrinks the pocket; the gun is turned on that exit. False with no exit or no such cell (a
    // ruled case: the pocket is all but seen, or walled round), said once per hold.
    private bool PickCorner(Fight fight, string how)
    {
        PathGrid grid = fight.Floor;
        Vector3 position = _enemy.transform.position;
        bool hasExit = false;
        Vector3 exit = default;
        float best = float.PositiveInfinity;
        foreach (PocketExit candidate in _pocket.Exits)
        {
            float d = VelocityUtil.FlatDistance(position, candidate.Cell);
            if (d >= best) continue;
            best = d;
            exit = candidate.Cell;
            hasExit = true;
        }

        bool found = false;
        if (hasExit && grid != null && grid.WorldToCell(exit, out Vector2Int exitCell))
        {
            Hidden.Clear();
            foreach (Vector3 cell in _pocket.Cells)
                if (grid.WorldToCell(cell, out Vector2Int hidden)) Hidden.Add(hidden);
            best = float.PositiveInfinity;
            foreach (Vector2Int step in PathGrid.Steps)
            {
                Vector2Int next = exitCell + step;
                if (Hidden.Contains(next) || !grid.IsWalkable(next, PropRule.Careful)) continue;
                Vector3 world = grid.CellToWorld(next);
                float d = VelocityUtil.FlatDistance(position, world);
                if (d >= best) continue;
                best = d;
                _corner = world;
                found = true;
            }
        }

        if (!found)
        {
            if (_noCornerHold != _pocket.HoldId)
            {
                _noCornerHold = _pocket.HoldId;
                DebugLog.Info($"{_enemy.name} has no corner of the pocket at {_pocket.Fact.Position} to rush ({(hasExit ? "no walkable ground outside it beside its nearest way out" : "it has no way out left")}): they give the charge up and hold where they stand (said once per hold).", _enemy);
            }
            return false;
        }
        _hasCorner = true;
        _aimTarget = new Vector3(exit.x, _pocket.Centre.y, exit.z);
        _hasAimTarget = true;
        DebugLog.Info($"{_enemy.name} {how} the corner of the pocket at {_corner}, beside its way out nearest them.", _enemy);
        return true;
    }

    // Nothing of a charge carries past it: a new role, the peek starting over, or a hold let go.
    private void ClearCharge()
    {
        _hasCorner = false;
        _atCorner = false;
        _chargeGaveUp = false;
    }

    // Their spot, picked again about once a second: cover that shields and sees, else (the user's pick A, "no cover") a
    // firing spot round the pocket, looking for cover again each second.
    private void Pick(Fight fight)
    {
        Vector3? avoid = _picks.Begin();

        // The role's ask: a Watcher never closes in (the far half), an extra Holder takes the side it was given, and a Watcher out of
        // patience wants another spot that sees what nobody has.
        bool look = _lookPick;
        _lookPick = false;
        float? bearing = _bearing;
        SpotSide? hop = null;
        SpotSide? wayRound = null;
        FlankPlan flank = default;
        if (_role == CoverRole.Flanker && _bearing.HasValue)
        {
            // The pinch, cover to cover, working round to their side (FlankPlan). Settled is as of their last step.
            flank = FlankPlan.For(SpotFrame.BearingOf(_enemy.transform.position, _pocket.Centre), _bearing.Value, _settled);
            bearing = flank.Bearing;
            hop = flank.Hop;
            wayRound = flank.WayRound;
        }
        var ask = new CoverAsk { Avoid = avoid, FarHalf = _role == CoverRole.Watcher, Bearing = bearing, Look = look, Side = hop };
        bool picked = CoverSpots.TryPick(_enemy, fight, _pocket, ask, out CoverSpot spot, out CoverFailure why);
        if (look && !picked && why == CoverFailure.NoNewLook)
        {
            // A ruled case: no other spot in the far half shields them and sees the hidden ground. They keep the one they hold and
            // look again after another Cover Patience; the fight's Hold Time is still running out.
            DebugLog.Info($"{_enemy.name} finds no other cover in the far half of their band that shields them and sees the ground nobody has seen: they keep their spot and try again in {_enemy.CoverPatience:0.#} s.", _enemy);
            return;
        }
        if (!picked && why == CoverFailure.PocketSeen)
        {
            // No ground is hidden at this moment (she is in sight within reach, or the members' eyes cover it all): nothing to
            // take cover from, which is a ruled moment, not a missing cover. They keep what they have (a claim included) and
            // it neither uses up their no-cover line nor sends them to a firing spot; the next pick looks again.
            if (_seenHold != _pocket.HoldId)
            {
                _seenHold = _pocket.HoldId;
                DebugLog.Info($"{_enemy.name} keeps their place: no ground round the pocket at {_pocket.Fact.Position} is hidden at the moment, so there is no cover to judge until some is.", _enemy);
            }
            return;
        }
        if (picked)
        {
            ReleaseFiring();
            if (_noCover && _foundHold != _pocket.HoldId)
            {
                _foundHold = _pocket.HoldId;
                DebugLog.Info($"{_enemy.name} has found cover round the pocket after holding without: they walk to it.", _enemy);
            }
            _noCover = false;
            if (!_hasCover || VelocityUtil.FlatDistance(spot.Stand, _cover.Stand) > 0.01f)
                DebugLog.Info($"{_enemy.name} {(look ? "moves to another cover for a new look," : "takes cover")} {VelocityUtil.FlatDistance(spot.Stand, _pocket.Centre):0.#} m from the pocket, {(spot.Low ? "low: they see over it" : "tall: they step out to see")}.", _enemy);
            if (look)
            {
                _lookSince = Time.time;
                _saidLookKept = false;
            }
            else if (spot.ForLook && !_saidLookKept)
            {
                _saidLookKept = true;
                DebugLog.Info($"{_enemy.name} keeps the look spot they walk to: it is judged by what it sees of the hidden ground until they arrive, so the walk isn't turned round by the ordinary rule (said once per look).", _enemy);
            }
            _cover = spot;
            _hasCover = true;
            RefreshAimTarget();
            return;
        }

        _hasCover = false;
        _noCover = true;
        if (flank.MovingOn && why == CoverFailure.NoneShields)
        {
            // The user's ruling (2026-11-28): the pinch needs the angle more than the cover. Settled short of their side, the stand
            // they hold is out of the hop, so with no cover further round they leave it for a firing spot on the way.
            if (_flankOpenHold != _pocket.HoldId)
            {
                _flankOpenHold = _pocket.HoldId;
                DebugLog.Info($"{_enemy.name} stands {flank.ShortBy:0}° short of their side of the pinch and no cover further round shields them: they leave cover for a firing spot on the way, since the pinch needs the angle more than the cover (said once per officer per pocket).", _enemy);
            }
        }
        else SayNoCover(why);
        // On the way to a look's firing spot: kept, as a look's cover is, so the ordinary pick can't turn the walk round.
        if (_firingLook && _firing.Has) return;
        PickFiring(fight, avoid, hop, wayRound);
        RefreshAimTarget();
    }

    // No cover: a firing spot round the pocket's centre, with the clear line firing spots always need. In range they hold
    // there; out of range they walk toward it, slowly. The cover pick runs again at the next one. A Flanker (hop given) keeps
    // to their side: a firing spot in this hop's arc, else anywhere on the way round to their side (wayRound), else the no-spot rules.
    private void PickFiring(Fight fight, Vector3? avoid, SpotSide? hop, SpotSide? wayRound)
    {
        Vector3 centre = _pocket.Centre;
        FlowField reach = fight.PocketReach(_pocket);
        bool found = FiringSpots.TryPick(_enemy, fight, centre, reach, out Vector3 spot, avoid, hop);
        if (!found && wayRound.HasValue)
        {
            found = FiringSpots.TryPick(_enemy, fight, centre, reach, out spot, avoid, wayRound);
            if (found && _flankFarHold != _pocket.HoldId)
            {
                _flankFarHold = _pocket.HoldId;
                DebugLog.Info($"{_enemy.name} finds neither cover nor a firing spot within a hop toward their side of the pinch: they take a firing spot farther round, still on the way to their side (said once per officer per pocket).", _enemy);
            }
        }
        if (found)
        {
            if (_firing.Take(spot) && _firingHold != _pocket.HoldId)
            {
                _firingHold = _pocket.HoldId;
                DebugLog.Info($"{_enemy.name} has no cover and takes a firing spot {VelocityUtil.FlatDistance(spot, centre):0.#} m from the pocket.", _enemy);
            }
            return;
        }

        _firing.Clear();
        if (_noSpotHold == _pocket.HoldId) return;
        _noSpotHold = _pocket.HoldId;
        DebugLog.Info($"{_enemy.name} has no cover and no firing spot {(hop.HasValue ? "on their side of " : "round ")}the pocket at {centre} either (none walkable, reachable, unclaimed and in a clear line, or they are cut off): they hold from where they stand if they have it in a clear line and in range, and close in on it until they do otherwise (said once per officer per pocket).", _enemy);
    }

    // Neither cover nor a firing spot: where they stand, but only with the pocket's exit in a clear line and the pocket in range.
    // Standing anywhere else held a wall: an officer past a wall from the pocket stood 14 s firing into it, and three more who
    // joined stood out of range behind it, gun down (play-test 2026-12-12). Otherwise they walk in on the pocket, slowly and facing
    // it as to a firing spot, and stop where the line opens; the pick still runs each second, so a spot found on the way is taken.
    // The walk ends no nearer than the gun's Min Distance; one that can't go on is said once and they hold where they stand.
    private void HoldOrCloseIn(bool inSight, Vector3 faceAt)
    {
        Vector3 position = _enemy.transform.position;
        bool inRange = _enemy.IsArmed && _enemy.Arms.InRange(_pocket.Centre);
        if (inSight || (inRange && FiringSpots.HasClearShot(_enemy, position, _aimTarget)))
        {
            if (_closeInHold == _pocket.HoldId && _closeInSeenHold != _pocket.HoldId)
            {
                _closeInSeenHold = _pocket.HoldId;
                DebugLog.Info($"{_enemy.name} has closed in to a clear line on the pocket, {VelocityUtil.FlatDistance(position, _pocket.Centre):0.#} m from it: they hold there (said once per officer per pocket).", _enemy);
            }
            _settled = true;
            Hold(inSight, faceAt);
            return;
        }
        if (_closeInFailedHold == _pocket.HoldId || !FiringSpots.TryGetBand(_enemy, out float near, out _))
        {
            // No gun has no band and nothing to close in for: SayNoCover has said so.
            _settled = true;
            Hold(inSight, faceAt);
            return;
        }

        if (_closeInHold != _pocket.HoldId)
        {
            _closeInHold = _pocket.HoldId;
            DebugLog.Info($"{_enemy.name} has the pocket at {_pocket.Centre} {(inRange ? "in range but no clear line to it" : "out of range")} from where they stand: they close in on it until they have it in a clear line and in range (said once per officer per pocket).", _enemy);
        }
        NavResult result = _enemy.Movement.WalkFacing(_pocket.Centre, Mathf.Max(near, HeldSpot.Reach), _enemy.PatrolSpeed * _enemy.CoverMoveFactor, faceAt);
        if (result == NavResult.Moving) return;

        _closeInFailedHold = _pocket.HoldId;
        if (result == NavResult.Arrived)
            Debug.LogWarning($"{_enemy.name} closed in to their gun's Min Distance of the pocket at {_pocket.Centre} and still has no clear line to its exit {_aimTarget}: they hold where they stand (said once per officer per pocket).", _enemy);
        else
            DebugLog.Info($"{_enemy.name} cannot close in on the pocket at {_pocket.Centre} ({result}: {_enemy.Navigator.FailureReason}): they hold where they stand (said once per officer per pocket).", _enemy);
        _settled = true;
        Hold(inSight, faceAt);
    }

    // Once per officer per hold: a re-flood of the hold is the same hold. Faults warn, the stated rules log.
    private void SayNoCover(CoverFailure why)
    {
        if (_noCoverHold == _pocket.HoldId) return;
        _noCoverHold = _pocket.HoldId;
        switch (why)
        {
            case CoverFailure.NoneShields:
                DebugLog.Info($"{_enemy.name} has no cover round the pocket at {_pocket.Fact.Position}: no spot in {(_role == CoverRole.Watcher ? "the far half of " : "")}their gun's band shields them from where she went down and still sees it. They hold at a firing spot in range and look for cover each second.", _enemy);
                break;
            case CoverFailure.NoGun:
                DebugLog.Info($"{_enemy.name} has no gun, so no band to take cover in: they hold where they are.", _enemy);
                break;
            case CoverFailure.CutOff:
                DebugLog.Info($"{_enemy.name} is cut off from the ground round the pocket (they are not on the pocket's reach): no cover to walk to.", _enemy);
                break;
            case CoverFailure.NoMuzzleHeight:
                DebugLog.Info($"{_enemy.name} can't take cover: Ruby's muzzle height is unknown (warned once per fight).", _enemy);
                break;
            case CoverFailure.NoPlayer:
                Debug.LogWarning($"{_enemy.name} can't take cover: they have no player to hold the pocket against (said once per officer per pocket).", _enemy);
                break;
            case CoverFailure.NoGrid:
                Debug.LogWarning($"{_enemy.name} can't take cover: they or the pocket at {_pocket.Centre} stand off every PathGrid, or the pocket has no reach (said once per officer per pocket).", _enemy);
                break;
            case CoverFailure.NoExits:
                Debug.LogWarning($"{_enemy.name} can't take cover: the pocket at {_pocket.Fact.Position} has no exits to shield from (said once per officer per pocket).", _enemy);
                break;
        }
    }

    // The nearest exit to them, at the pocket's height: where the gun is kept, so the shots strike the cover's face and a
    // pocket with no exit left is held at its centre. Refreshed with each pick, not each step, or two near-equal exits
    // swapped the aim as they walked.
    private void RefreshAimTarget()
    {
        _hasAimTarget = true;
        _aimTarget = _pocket.Centre;
        float best = float.PositiveInfinity;
        Vector3 position = _enemy.transform.position;
        foreach (PocketExit exit in _pocket.Exits)
        {
            float d = VelocityUtil.FlatDistance(position, exit.Cell);
            if (d >= best) continue;
            best = d;
            _aimTarget = exit.Cell;
        }
        _aimTarget.y = _pocket.Centre.y;

        // Suppressing fire goes at the same exit, raised to Ruby's muzzle height over where she went down. A gun of hers that was never
        // found is a hole (cover can't be judged either, which the fight warns of once): they hold her down with no fire, and say so once.
        _hasSuppressAt = false;
        float muzzle = _enemy.Player != null ? _enemy.Player.MuzzleHeight : float.NaN;
        if (float.IsNaN(muzzle))
        {
            if (_warnedNoMuzzle) return;
            _warnedNoMuzzle = true;
            Debug.LogWarning($"{_enemy.name} can't tell how high Ruby's muzzle is (no player or no gun found on her), so they fire no suppressing fire at the pocket (said once per officer).", _enemy);
            return;
        }
        _suppressAt = _aimTarget;
        _suppressAt.y = _pocket.Fact.Position.y + muzzle;
        _hasSuppressAt = true;
    }

    private void ReleaseFiring() => _firing.Release(_enemy);

    // Gives up the spot they walk to and its claim: a walk that failed.
    private void DropPlace()
    {
        if (_hasCover) _enemy.Fight?.ReleaseCover(_enemy);
        _hasCover = false;
        ReleaseFiring();
    }

    // Nothing of where they stood to hold carries over: a hold that ended, was replaced or left behind.
    private void ClearPlace()
    {
        _enemy.Fight?.ReleaseCover(_enemy);
        ReleaseFiring();
        _hasCover = false;
        _noCover = false;
        _noCoverHold = -1;
        _noSpotHold = -1;
        _closeInHold = -1;
        _closeInSeenHold = -1;
        _closeInFailedHold = -1;
        _foundHold = -1;
        _firingHold = -1;
        _flankFarHold = -1;
        _flankOpenHold = -1;
        _seenHold = -1;
        _picks.Reset(ask: true);
        _hasAimTarget = false;
        _stepGaveUp = false;
        _stepFor = default;
        // The role was for the hold they have just taken or let go of.
        _role = CoverRole.None;
        _bearing = null;
        _flankRushes = false;
        _lookPick = false;
        _firingLook = false;
        _nextLookMove = 0f;
        _noLookHold = -1;
        _saidLookKept = false;
        _settled = false;
        _hasSuppressAt = false;
        Suppressing = false;
        ClearCharge();
        _noCornerHold = -1;
        // No look away carries into a hold they have just taken or let go of: the clock starts with their first step of it.
        _lookScheduled = false;
        _lookingAway = false;
        _noiseUntil = 0f;
        _lookHold = -1;
        _noiseHold = -1;
    }

    /// <summary>Entering or leaving Aggro: nothing they were holding, or about to act on, carries over.</summary>
    public void Reset()
    {
        _acted = Order.Hunt;
        _pocket = null;
        _pending = false;
        Aims = false;
        AimPoint = default;
        _lastSign = float.NegativeInfinity;
        _noiseUnreported = false;
        _noisePlaced = false;
        ClearPlace();
    }
}
