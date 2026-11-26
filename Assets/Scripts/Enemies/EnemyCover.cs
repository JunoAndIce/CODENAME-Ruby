using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One officer's part in holding the place Ruby went down (spec 2026-11-25-crate-fight): while they hold a pocket,
/// AggroState hands them here instead of the hunt, and they keep their gun on the pocket rather than walking to where
/// they guess she went. The fight decides the pocket (FightBoard, HidingPocket) for everyone on one frame; each officer
/// acts on a change in it in their own time (CatchUp), so a fight doesn't stop and start in lockstep. A plain class the
/// controller owns, like EnemyBeat: no serialized field lives here, and the tuning it needs is read from the controller.
/// Once they hold, they move to cover round the pocket (CoverSpots) at Cover Move Speed, gun up on it: cover that shields
/// them from her and still sees it, low (seen from the spot) or tall (seen from a step beside it, stepping back to reload).
/// With no cover they hold at a firing spot round the pocket and look for cover each second. Firing on sight runs beside
/// all of this (AggroState), never gated by it. They don't watch without a break: how often and how long they look away
/// from the pocket is their Discipline (spec 3), and Ruby's noise snaps their eyes back (OnNoise).
/// </summary>
public class EnemyCover
{
    // What an officer does about their fight's hold: hunt (no hold, or one they don't know of), hold it, or search,
    // the pocket they held having been found empty.
    private enum Order { Hunt, Hold, Search }

    private const float PickInterval = 1f;     // seconds between the picks of a spot they hold, staggered per officer
    private const float RepickGap = 0.25f;     // no pick sooner than this after the last, whatever asked for one
    private const float AvoidTime = 3f;        // a spot they couldn't reach is left alone this long, as AggroState's firing spots are
    private const float CoverReach = 0.35f;    // how close a route to cover gets before they step the rest (the navigator stops within 0.5 m anyway)
    private const float FiringReach = 0.5f;    // how close to a firing spot counts as there
    private const float FiringLeave = 1f;      // shoved this far off it, they walk back
    private const float StepRange = 0.6f;      // within this of cover the route has done its part: they step in a straight line the rest
    private const float Exact = 0.15f;         // on the spot: shielding is judged at it, not half a metre short
    private const float StepStuckTime = 0.75f; // a step that makes no progress this long is given up, and they watch from where they are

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

    // What they act on, and the pocket it is about (null while they hunt). Kept past the fight letting the pocket go,
    // so a holder whose pause hasn't run out goes on holding what they held.
    private Order _acted;
    private HidingPocket _pocket;

    // A change the fight made that they haven't acted on yet, and when their pause for it runs out.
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

    // Where they stand to hold. Cover first; with none, a firing spot round the pocket; with neither, where they are.
    private bool _hasCover;
    private CoverSpot _cover;
    private bool _hasFiring;
    private Vector3 _firing;
    private bool _atFiring;
    private bool _noCover;
    private int _noCoverHold = -1;             // HoldId they said it for: said once per hold, not for each re-flood of it
    private int _noSpotHold = -1;
    private int _foundHold = -1;               // HoldId each once-only line was said for, so a spot flickering at the margin can't repeat it
    private int _firingHold = -1;
    private int _seenHold = -1;
    private bool _pickNow;
    private float _nextPick;
    private float _lastPick = float.NegativeInfinity;
    private Vector3 _avoid;
    private float _avoidUntil;
    private Vector3 _aimTarget;                // the exit nearest them, where the gun is kept: refreshed with each pick
    private bool _hasAimTarget;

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
    /// psychic) and their pause to act on it has run out, and they haven't yet acted on its end. Lose Sight Time waits
    /// meanwhile, and the hunt plan leaves them out. True too once they act on it being found empty (Searching), until
    /// they leave the hunt.
    /// </summary>
    public bool Holding => _acted != Order.Hunt;

    /// <summary>
    /// The pocket they held was found empty and their pause has run out: AggroState.LostPlayer sends them to search.
    /// </summary>
    public bool Searching => _acted == Order.Search;

    /// <summary>
    /// They hold the pocket proper: Holding without the search that follows a pocket found empty. What turns on eyes and ears
    /// (the cone gate on her sight, her noise snapping them round) is for a watch that is still on: an officer about to leave
    /// Aggro to search has no pocket left to watch and keeps the all-round sight the hunt gives.
    /// </summary>
    public bool HoldsPocket => _acted == Order.Hold;

    /// <summary>They have a cover spot claimed (CoverSpots), walking to it or standing at it.</summary>
    public bool HasCover => _hasCover;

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

    /// <summary>The pocket they hold, which their fight may already have let go of while their pause runs. Null while they hunt.</summary>
    public HidingPocket Pocket => _pocket;

    /// <summary>The pause before the change they last acted on, in seconds, for the logs.</summary>
    public float LastPause { get; private set; }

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
    /// about it is the stimulus map's business, as for any hearer. Nothing unless they hold the pocket (HoldsPocket).
    /// </summary>
    public void OnNoise(Vector3 at)
    {
        if (!HoldsPocket) return;
        bool wasAway = LookingAway;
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
    /// Once a frame, from FightBoard's advance, after the fight has decided its hold (the user's pick 1A, after step 2's
    /// second play-test: "They all stop at the same time, all start moving at the same time"). What the fight says for
    /// them now is compared with what they act on; a change is taken in after a pause of their own, rolled between
    /// Reaction Time Min and Max when they first see it, and rolled afresh for every change, so a change that changes
    /// again before they act starts a new pause. Until then they carry on as they were. Firing on sight is never held
    /// up: it doesn't come through here. Written in Intel's advance, before the enemies, so the table's LostPlayer reads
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

        if (!_pending || _pendingOrder != wanted || _pendingHold != hold)
        {
            _pending = true;
            _pendingOrder = wanted;
            _pendingHold = hold;
            _pause = Random.Range(_enemy.ReactionTimeMin, _enemy.ReactionTimeMax);
            _due = Time.time + _pause;
        }
        if (Time.time < _due) return false;

        Order was = _acted;
        HidingPocket left = _pocket;
        _acted = wanted;
        _pocket = wanted == Order.Hunt ? null : fightPocket;
        _pending = false;
        LastPause = _pause;
        // The cover and firing spot they held were for the hold they have just let go of or replaced: claims go now, not
        // when the fight cleared the pocket, which may have been up to a pause ago.
        ClearPlace();

        switch (wanted)
        {
            case Order.Hold:
                DebugLog.Info($"{_enemy.name} holds where Ruby went down, {_pocket.Fact.Position}, after {_pause:0.##} s: they go to cover round it and keep their gun on it.", _enemy);
                break;
            case Order.Hunt:
                DebugLog.Info($"{_enemy.name} lets go of the pocket at {left.Fact.Position} after {_pause:0.##} s: back to the hunt.", _enemy);
                break;
            // Order.Search: AggroState.Exit says it, with the pause, as they leave the hunt to search.
        }
        return was != Order.Hunt && wanted == Order.Hunt;
    }

    /// <summary>
    /// A step of holding: they go to their cover (or, with none, a firing spot round the pocket) slowly, body and gun
    /// turned on the pocket's nearest exit the whole way, and stand there. With Ruby in sight (she popped out within reach
    /// of it, or their pause to let go of it hasn't run out yet) they face her instead, so the gun the hunt fires at her
    /// isn't turned across the body. The gun is held where the body faces, at the exit's distance: a re-flood or a patch
    /// shrinking under the watch moves the exits, and fed straight to the body and the gun it snapped both round, so the
    /// body turns at Turn Speed and the aim follows it. Once the fight has let the pocket go, while their pause to act on
    /// that runs, they go on to the spot they had and pick no new one: the claims went with the pocket.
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
        bool live = fight != null && fight.Pocket == _pocket;
        if (live && (_pickNow || Time.time >= _nextPick) && Time.time >= _lastPick + RepickGap) Pick(fight);
        if (!_hasAimTarget) RefreshAimTarget();
        TickLook(inSight);

        // Ruby in sight first, then a noise of hers, then a look away; otherwise the exit. Everything below turns through
        // this one point, at Turn Speed, so a look away is a turn of the body (the cone follows it) and a walk's own turn
        // can't fight a second one.
        Vector3 faceAt = inSight && _enemy.PlayerTransform != null ? _enemy.PlayerTransform.position
            : Time.time < _noiseUntil ? _noiseAt
            : LookingAway ? _lookAt
            : _aimTarget;
        if (_hasCover)
        {
            // Tall cover: watch from the peek, and step back behind it while the gun is down to reload.
            bool reloading = _enemy.IsArmed && _enemy.Arms.IsReloading;
            Approach(_cover.Low || reloading ? _cover.Stand : _cover.Peek, true, faceAt, inSight);
        }
        else if (_hasFiring) Approach(_firing, false, faceAt, inSight);
        else Hold(inSight, faceAt);

        Aims = !LookingAway;
        Vector3 forward = _enemy.transform.forward;
        forward.y = 0f;
        Vector3 position = _enemy.transform.position;
        Vector3 aim = position + forward.normalized * PathGrid.FlatDistance(position, _aimTarget);
        aim.y = _aimTarget.y;
        AimPoint = aim;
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
            float d = PathGrid.FlatDistance(position, mate.transform.position);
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
        float distance = PathGrid.FlatDistance(_enemy.transform.position, place);
        float speed = _enemy.PatrolSpeed * _enemy.CoverMoveFactor;

        if (exact)
        {
            if (distance > StepRange) _stepGaveUp = false;
            if (distance <= Exact || (_stepGaveUp && PathGrid.FlatDistance(place, _stepFor) < 0.01f))
            {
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
            if (_atFiring && distance > FiringLeave) _atFiring = false;
            if (_atFiring)
            {
                Hold(inSight, faceAt);
                return;
            }
        }

        NavResult result = _enemy.Movement.WalkFacing(place, exact ? CoverReach : FiringReach, speed, faceAt);
        if (result == NavResult.Moving) return;
        if (result == NavResult.Arrived)
        {
            // Cover: the steps take it from here. A firing spot: they hold.
            if (!exact) _atFiring = true;
            Hold(inSight, faceAt);
            return;
        }

        // Blocked or unreachable: the spot is left alone for a while and they pick another at once.
        DebugLog.Info($"{_enemy.name} cannot get to their {(exact ? "cover" : "firing spot")} ({result}: {_enemy.Navigator.FailureReason}): they drop it and pick another.", _enemy);
        _avoid = exact ? _cover.Stand : _firing;
        _avoidUntil = Time.time + AvoidTime;
        DropPlace();
        _pickNow = true;
        Hold(inSight, faceAt);
    }

    // One straight step at the spot, watched for progress: a prop or a mate in the way would have them pushing at it for
    // good, so after StepStuckTime without gaining ground they watch from where they stand, and say so.
    private void Step(Vector3 place, float distance, float speed, Vector3 faceAt, bool inSight)
    {
        if (PathGrid.FlatDistance(place, _stepFor) > 0.01f)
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
            DebugLog.Info($"{_enemy.name} cannot step the last {distance:0.##} m to their cover spot (something is in the way): they watch from where they stand.", _enemy);
            Hold(inSight, faceAt);
            return;
        }
        _enemy.Movement.StepFacing(place, speed, faceAt);
    }

    // Their spot, picked again about once a second: cover that shields and sees, else (the user's pick A, "no cover") a
    // firing spot round the pocket, looking for cover again each second.
    private void Pick(Fight fight)
    {
        _lastPick = Time.time;
        _nextPick = Time.time + PickInterval * Random.Range(0.8f, 1.2f);
        _pickNow = false;
        Vector3? avoid = Time.time < _avoidUntil ? _avoid : (Vector3?)null;

        bool picked = CoverSpots.TryPick(_enemy, fight, _pocket, new CoverAsk { Avoid = avoid }, out CoverSpot spot, out CoverFailure why);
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
            if (!_hasCover || PathGrid.FlatDistance(spot.Stand, _cover.Stand) > 0.01f)
                DebugLog.Info($"{_enemy.name} takes cover {PathGrid.FlatDistance(spot.Stand, _pocket.Centre):0.#} m from the pocket, {(spot.Low ? "low: they see over it" : "tall: they step out to see")}.", _enemy);
            _cover = spot;
            _hasCover = true;
            RefreshAimTarget();
            return;
        }

        _hasCover = false;
        _noCover = true;
        SayNoCover(why);
        PickFiring(fight, avoid);
        RefreshAimTarget();
    }

    // No cover: a firing spot round the pocket's centre, with the clear line firing spots always need. In range they hold
    // there; out of range they walk toward it, slowly. The cover pick runs again at the next one.
    private void PickFiring(Fight fight, Vector3? avoid)
    {
        Vector3 centre = _pocket.Centre;
        if (FiringSpots.TryPick(_enemy, fight, centre, out Vector3 spot, avoid))
        {
            if (!_hasFiring || PathGrid.FlatDistance(spot, _firing) > 0.01f)
            {
                if (_firingHold != _pocket.HoldId)
                {
                    _firingHold = _pocket.HoldId;
                    DebugLog.Info($"{_enemy.name} has no cover and takes a firing spot {PathGrid.FlatDistance(spot, centre):0.#} m from the pocket.", _enemy);
                }
                _atFiring = false;
            }
            _firing = spot;
            _hasFiring = true;
            return;
        }

        _hasFiring = false;
        _atFiring = false;
        if (_noSpotHold == _pocket.HoldId) return;
        _noSpotHold = _pocket.HoldId;
        bool inRange = _enemy.IsArmed && _enemy.Arms.InRange(centre);
        if (inRange)
            DebugLog.Info($"{_enemy.name} has no cover and no firing spot round the pocket either (none walkable, reachable, unclaimed and in a clear line, or they are cut off): they hold where they stand, in range, gun on it.", _enemy);
        else
            Debug.LogWarning($"{_enemy.name} has no cover and no firing spot in range of the pocket at {centre}, and stands out of their gun's range of it (none walkable, reachable, unclaimed and in a clear line, or they are cut off): they stand where they are, gun down (said once per officer per pocket).", _enemy);
    }

    // Once per officer per hold: a re-flood of the hold is the same hold. Faults warn, the stated rules log.
    private void SayNoCover(CoverFailure why)
    {
        if (_noCoverHold == _pocket.HoldId) return;
        _noCoverHold = _pocket.HoldId;
        switch (why)
        {
            case CoverFailure.NoneShields:
                DebugLog.Info($"{_enemy.name} has no cover round the pocket at {_pocket.Fact.Position}: no spot in their gun's band shields them from where she went down and still sees it. They hold at a firing spot in range and look for cover each second.", _enemy);
                break;
            case CoverFailure.NoGun:
                DebugLog.Info($"{_enemy.name} has no gun, so no band to take cover in: they hold where they are.", _enemy);
                break;
            case CoverFailure.CutOff:
                DebugLog.Info($"{_enemy.name} is cut off from the ground round the pocket (they are not on the floor's chase field): no cover to walk to.", _enemy);
                break;
            case CoverFailure.NoMuzzleHeight:
                DebugLog.Info($"{_enemy.name} can't take cover: Ruby's muzzle height is unknown (warned once per fight).", _enemy);
                break;
            case CoverFailure.NoPlayer:
                Debug.LogWarning($"{_enemy.name} can't take cover: they have no player to hold the pocket against (said once per officer per pocket).", _enemy);
                break;
            case CoverFailure.NoGrid:
                Debug.LogWarning($"{_enemy.name} can't take cover: they or the pocket at {_pocket.Centre} stand off every PathGrid (said once per officer per pocket).", _enemy);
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
            float d = PathGrid.FlatDistance(position, exit.Cell);
            if (d >= best) continue;
            best = d;
            _aimTarget = exit.Cell;
        }
        _aimTarget.y = _pocket.Centre.y;
    }

    private void ReleaseFiring()
    {
        if (!_hasFiring) return;
        _enemy.Fight?.Release(_enemy);
        _hasFiring = false;
        _atFiring = false;
    }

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
        _foundHold = -1;
        _firingHold = -1;
        _seenHold = -1;
        _pickNow = true;
        _nextPick = 0f;
        _lastPick = float.NegativeInfinity;
        _avoidUntil = 0f;
        _hasAimTarget = false;
        _stepGaveUp = false;
        _stepFor = default;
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
        ClearPlace();
    }
}
