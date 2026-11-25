using UnityEngine;

/// <summary>
/// One officer's part in holding the place Ruby went down (spec 2026-11-25-crate-fight): while they hold a pocket,
/// AggroState hands them here instead of the hunt, and they keep their gun on the pocket rather than walking to where
/// they guess she went. The fight decides the pocket (FightBoard, HidingPocket) for everyone on one frame; each officer
/// acts on a change in it in their own time (CatchUp), so a fight doesn't stop and start in lockstep. A plain class the
/// controller owns, like EnemyBeat: no serialized field lives here, and the tuning it needs is read from the controller.
/// </summary>
public class EnemyCover
{
    // What an officer does about their fight's hold: hunt (no hold, or one they don't know of), hold it, or search,
    // the pocket they held having been found empty.
    private enum Order { Hunt, Hold, Search }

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
    /// Where the gun points while they hold and don't have her: where the body faces, at the pocket centre's distance,
    /// so it settles on the centre as they turn to it and never jumps ahead of the body.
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

        switch (wanted)
        {
            case Order.Hold:
                DebugLog.Info($"{_enemy.name} holds where Ruby went down, {_pocket.Fact.Position}, after {_pause:0.##} s: they stop and keep their gun on it.", _enemy);
                break;
            case Order.Hunt:
                DebugLog.Info($"{_enemy.name} lets go of the pocket at {left.Fact.Position} after {_pause:0.##} s: back to the hunt.", _enemy);
                break;
            // Order.Search: AggroState.Exit says it, with the pause, as they leave the hunt to search.
        }
        return was != Order.Hunt && wanted == Order.Hunt;
    }

    /// <summary>
    /// A step of holding: they stop where they stand and keep their gun on the pocket. With Ruby in sight (she popped
    /// out within reach of it, or their pause to let go of it hasn't run out yet) they face her instead, so the gun the
    /// hunt fires at her isn't turned across the body. Out of sight they turn to the pocket's centre at Turn Speed, and
    /// the gun is held where the body faces, at the centre's distance: a re-flood or a patch shrinking under the watch
    /// moves the centre, and fed straight to the body and the gun it snapped both round.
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

        _enemy.Stop();
        Vector3 centre = _pocket.Centre;
        if (inSight) _enemy.Movement.FaceTarget();
        else _enemy.Movement.TurnToward(centre);
        Aims = true;
        Vector3 forward = _enemy.transform.forward;
        forward.y = 0f;
        Vector3 position = _enemy.transform.position;
        Vector3 aim = position + forward.normalized * PathGrid.FlatDistance(position, centre);
        aim.y = centre.y;
        AimPoint = aim;
    }

    /// <summary>Entering or leaving Aggro: nothing they were holding, or about to act on, carries over.</summary>
    public void Reset()
    {
        _acted = Order.Hunt;
        _pocket = null;
        _pending = false;
        Aims = false;
        AimPoint = default;
    }
}
