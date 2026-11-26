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
/// all of this (AggroState), never gated by it.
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
    /// Their eyes are on the pocket, so what they have a clear line to counts as seen (HidingPocket.Refresh). Always,
    /// for now: discipline, where some officers look away, comes later.
    /// </summary>
    public bool Watching => true;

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

        Vector3 faceAt = inSight && _enemy.PlayerTransform != null ? _enemy.PlayerTransform.position : _aimTarget;
        if (_hasCover)
        {
            // Tall cover: watch from the peek, and step back behind it while the gun is down to reload.
            bool reloading = _enemy.IsArmed && _enemy.Arms.IsReloading;
            Approach(_cover.Low || reloading ? _cover.Stand : _cover.Peek, true, faceAt, inSight);
        }
        else if (_hasFiring) Approach(_firing, false, faceAt, inSight);
        else Hold(inSight);

        Aims = true;
        Vector3 forward = _enemy.transform.forward;
        forward.y = 0f;
        Vector3 position = _enemy.transform.position;
        Vector3 aim = position + forward.normalized * PathGrid.FlatDistance(position, _aimTarget);
        aim.y = _aimTarget.y;
        AimPoint = aim;
    }

    // Stand where they are: turned on Ruby in sight, else turning to the exit at Turn Speed.
    private void Hold(bool inSight)
    {
        _enemy.Stop();
        if (inSight) _enemy.Movement.FaceTarget();
        else _enemy.Movement.TurnToward(_aimTarget);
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
                Hold(inSight);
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
                Hold(inSight);
                return;
            }
        }

        NavResult result = _enemy.Movement.WalkFacing(place, exact ? CoverReach : FiringReach, speed, faceAt);
        if (result == NavResult.Moving) return;
        if (result == NavResult.Arrived)
        {
            // Cover: the steps take it from here. A firing spot: they hold.
            if (!exact) _atFiring = true;
            Hold(inSight);
            return;
        }

        // Blocked or unreachable: the spot is left alone for a while and they pick another at once.
        DebugLog.Info($"{_enemy.name} cannot get to their {(exact ? "cover" : "firing spot")} ({result}: {_enemy.Navigator.FailureReason}): they drop it and pick another.", _enemy);
        _avoid = exact ? _cover.Stand : _firing;
        _avoidUntil = Time.time + AvoidTime;
        DropPlace();
        _pickNow = true;
        Hold(inSight);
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
            Hold(inSight);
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
