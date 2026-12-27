using UnityEngine;

/// <summary>Why a hunt's sight of Ruby (EnemyVision.CanTrackPlayer) fails: EnemyVision.FightLoss.</summary>
public enum SightLoss
{
    None,            // they have her
    Blocked,         // no clear line (SightBlocker names what's in the way)
    TooFar,          // past View Range
    OutOfView,       // out of their cone and close circle, and not tracked within the glimpse grace
    OutOfHoldCone,   // holding a pocket, she is out of their cone (turned to a noise, or behind them)
    ProvokedUnseen,  // provoked and still blind to her until they lay eyes on her
}

/// <summary>
/// One enemy's sight: the view cone and close circle, and the line to a point. Kept out of
/// EnemyController so the controller doesn't carry the geometry. The tuning (View Range, View
/// Angle, Close Radius, Eye Height) and the player stay on the controller and are
/// read on every call: Start fills the player after Awake builds this, and retuning in the
/// Inspector during Play must keep working.
/// </summary>
public class EnemyVision
{
    private static readonly RaycastHit[] SightHits = new RaycastHit[16];

    private readonly EnemyController _enemy;
    private int _sightFrame = -1;
    private bool _canSeePlayer;
    private Collider _sightBlocker;

    // A fight's sight (FightSees), worked out once a frame: several transitions, the state and their fight mates ask.
    private int _fightFrame = -1;
    private bool _fightSees;
    private float _lastFightSight = float.NegativeInfinity;   // when they last had her by FightSees: tracking carries on from it
    private SightLoss _fightLoss;

    /// <summary>
    /// When they last lost sight of her in a fight, and where their eye was then (AggroState notes it as it logs the loss).
    /// The hunt plan judges what they watched as she went from here, not from where they have run to since.
    /// </summary>
    public float LostSightAt { get; private set; } = float.NegativeInfinity;
    public Vector3 LostSightEye { get; private set; }
    // Their body's flat facing then, for the cone (SawFromLostSight). Zero when they had none.
    public Vector3 LostSightForward { get; private set; }

    public void NoteLostSight()
    {
        LostSightAt = Time.time;
        LostSightEye = _enemy.EyePosition;
        LostSightForward = TryFlatForward(_enemy.transform, out Vector3 forward) ? forward : Vector3.zero;
    }

    /// <summary>
    /// Whether a point was in their view from where they lost her: the close circle all round, or the cone as they faced
    /// then, out to View Range, as InView judges Ruby. Without the cone the hunt counted ground behind them as watched,
    /// and cut 60 to 97% of where she could have gone, leaving a "dead end" behind a crate (play-test 2026-12-14).
    /// The line of sight is the caller's (HasClearSightFrom), since it costs a raycast.
    /// </summary>
    public bool SawFromLostSight(Vector3 point)
    {
        Vector3 offset = point - LostSightEye;
        offset.y = 0f;
        float distance = offset.magnitude;
        if (distance <= _enemy.CloseRadius) return true;
        if (distance > _enemy.ViewRange || LostSightForward == Vector3.zero) return false;
        return Vector3.Angle(LostSightForward, offset) <= _enemy.ViewAngle * 0.5f;
    }

    public EnemyVision(EnemyController enemy)
    {
        _enemy = enemy;
    }

    // Detection: noticed means in their view, and in sight.
    public bool DetectsPlayer() => _enemy.Player != null && InView(_enemy.Player.transform.position) && CanSeePlayer();

    /// <summary>
    /// Whether Ruby, at point, is in their view: the cone (InCone), or the close circle all round, which is
    /// there so she can't stand right behind them unnoticed. For Ruby only (and the ground a search counts
    /// as covered, SearchCoverage): everything else they notice must be in the cone. Measured flat, and
    /// only the shape: whether anything blocks the line is CanSeePlayer's business.
    /// </summary>
    public bool InView(Vector3 point) => FlatDistance(point) <= _enemy.CloseRadius || InCone(point);

    /// <summary>
    /// Whether a point is in the cone in front of them (View Angle, centred on their facing) out to View
    /// Range. Every visual notice of a thing asks this: corpses, loose guns, moving bodies, an enemy on the
    /// chain, seen killed or seen thrown (spec 2026-11-19-sight-through-the-cone). A 20 m all-round motion
    /// sweep and a separate corpse range gave them eyes in the back of their head; the one thing seen all round
    /// besides Ruby is a fast body inside the small Motion Radius (InMotionRing). With no horizontal facing
    /// there's no cone. Their root never pitches in play (its rotation is frozen and only turned about Y),
    /// so that only covers an enemy placed pitched in the scene.
    /// </summary>
    public bool InCone(Vector3 point)
    {
        Vector3 offset = point - _enemy.transform.position;
        offset.y = 0f;
        if (offset.magnitude > _enemy.ViewRange) return false;

        // No facing, no cone. Angle against a zero vector reads 0 and would put everything in range in front.
        if (!TryFlatForward(_enemy.transform, out Vector3 forward)) return false;
        return Vector3.Angle(forward, offset) <= _enemy.ViewAngle * 0.5f;
    }

    /// <summary>
    /// Whether a point is inside Motion Radius, all round: a body moving there at Notice Speed or faster is
    /// noticed whichever way they face (EnemySenses.Consider). Only the shape, measured flat; the line is
    /// still checked.
    /// </summary>
    public bool InMotionRing(Vector3 point) => FlatDistance(point) <= _enemy.MotionRadius;

    private float FlatDistance(Vector3 point)
    {
        Vector3 offset = point - _enemy.transform.position;
        offset.y = 0f;
        return offset.magnitude;
    }

    // Flattened so a tilted body can't skew the angle; the same reason FaceTarget flattens. False
    // when the body points straight up or down, which leaves nothing to flatten. InView and its
    // gizmo share this so they can't disagree about when the cone exists. Static because the gizmo
    // draws in edit mode, where Awake hasn't built an EnemyVision.
    public static bool TryFlatForward(Transform body, out Vector3 forward)
    {
        forward = body.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f) return false;
        forward.Normalize();
        return true;
    }

    /// <summary>
    /// Aggro's contact test: she is in a fight's sight (FightSees). Lose Sight Time ends the hunt, not a separate radius.
    /// Never for a provoked enemy who hasn't laid eyes on her (StillProvokedUnseen), which also keeps them from giving their
    /// fight mates contact (FightBoard.AnyInContact) that they haven't got. While they hold a hiding pocket she must also
    /// be in their cone (FacingHerWhileHolding).
    /// </summary>
    public bool InContactWithPlayer() => !StillProvokedUnseen() && FightSees() && FacingHerWhileHolding();

    /// <summary>
    /// Whether the hunt may use where Ruby really is: the same test as InContactWithPlayer. Every reader of sight in the
    /// hunt asks this and not CanSeePlayer (the chase, the firing spot, shooting, holding the band, the call-out), so a
    /// provoked enemy who hasn't laid eyes on her can't see her by any of them.
    /// </summary>
    public bool CanTrackPlayer() => !StillProvokedUnseen() && FightSees() && FacingHerWhileHolding();

    /// <summary>
    /// Why CanTrackPlayer is false, for the "lost sight" line, checked in its order: provoked and unseen, then FightSees' own
    /// reason (blocked, too far, out of view), then a holder's cone. None while they have her. All three gates are asked here:
    /// FightSees' reason alone went stale when a later gate failed, and the line named an old blocker for a holder turned from her.
    /// </summary>
    public SightLoss FightLoss
    {
        get
        {
            if (StillProvokedUnseen()) return SightLoss.ProvokedUnseen;
            if (!FightSees()) return _fightLoss;
            if (!FacingHerWhileHolding()) return SightLoss.OutOfHoldCone;
            return SightLoss.None;
        }
    }

    // A fight's sight (the user: "remove enemies' infinite vision", 2026-11-26). It used to be any clear line to her, at any
    // distance and all round, so an officer across the floor tracked her through a doorway 30 m off and one with their back
    // to her saw her step out behind them. Now a clear line within View Range (15 m on the officer, their gun's Range), and
    // either in their view (the cone or the close circle, as for noticing her) or tracked: while they have had her within
    // the glimpse grace they keep her all round, as anyone keeps their eyes on someone they are fighting while they walk
    // to a firing spot. Lost for longer than that, she must be spotted again in their view.
    private bool FightSees()
    {
        if (_fightFrame == Time.frameCount) return _fightSees;
        _fightFrame = Time.frameCount;
        _fightSees = false;
        PlayerController player = _enemy.Player;
        if (player == null)
        {
            _fightLoss = SightLoss.Blocked;
            return false;
        }
        Vector3 her = player.transform.position;
        if (!CanSeePlayer()) _fightLoss = SightLoss.Blocked;
        else if (FlatDistance(her) > _enemy.ViewRange) _fightLoss = SightLoss.TooFar;
        else if (!InView(her) && Time.time - _lastFightSight > EnemyAwareness.GlimpseGrace) _fightLoss = SightLoss.OutOfView;
        else _fightSees = true;
        if (_fightSees) _lastFightSight = Time.time;
        return _fightSees;
    }

    /// <summary>
    /// Holding the place she hid, their eyes are where they face and not all round: one turned to a noise or walking in
    /// isn't looking behind them, and a clear line to her there is no sight. True when they hold no pocket (the search
    /// that follows one found empty included), so the hunt keeps the sight it always had.
    /// </summary>
    private bool FacingHerWhileHolding()
    {
        if (_enemy.Hold == null || !_enemy.Hold.HoldsPocket) return true;
        return _enemy.Player != null && InCone(_enemy.Player.transform.position);
    }

    /// <summary>
    /// Provoked and still blind to her: EnemyController.ProvokedUnseen, cleared here the first time she is
    /// in their view with a clear line (DetectsPlayer), from which point every normal rule follows. Cleared
    /// by whoever asks first, so the table, the state, their awareness and their fight mates all read one
    /// answer within a frame, whatever order they run in.
    /// </summary>
    public bool StillProvokedUnseen()
    {
        if (!_enemy.ProvokedUnseen) return false;
        if (!DetectsPlayer()) return true;
        _enemy.ProvokedUnseen = false;
        DebugLog.Info($"{_enemy.name} lays eyes on Ruby: from here they see her as any hunter does.", _enemy);
        return false;
    }

    /// <summary>What blocked the last sight check, or null when the player was in view.</summary>
    public Collider SightBlocker => _sightBlocker;

    /// <summary>
    /// A line from eye height to the player that crosses nothing solid except characters. Checked
    /// fresh, so a crate can hide the player while a prop below the eye line can't. Cached per
    /// frame: several transitions and the aggro state all ask.
    /// </summary>
    public bool CanSeePlayer()
    {
        PlayerController player = _enemy.Player;
        if (player == null) return false;
        if (_sightFrame == Time.frameCount) return _canSeePlayer;
        _sightFrame = Time.frameCount;

        _sightBlocker = FindSightBlocker(_enemy.EyePosition, player.transform.position, player.transform);
        _canSeePlayer = _sightBlocker == null;
        return _canSeePlayer;
    }

    /// <summary>
    /// Whether the line from their eyes to a point is clear. The target's own colliders don't block
    /// it, so a body can be checked from its centre without its skin getting in the way.
    /// </summary>
    public bool HasClearSight(Vector3 point, Transform target) => FindSightBlocker(_enemy.EyePosition, point, target) == null;

    /// <summary>Whether they have a mate in view with a clear line, so would see them fire.</summary>
    public bool SeesMate(EnemyController mate) => InView(mate.transform.position) && HasClearSight(mate.EyePosition, mate.transform);

    /// <summary>
    /// The same test from an eye somewhere else, such as a firing spot they are thinking of walking to.
    /// </summary>
    public bool HasClearSightFrom(Vector3 eye, Vector3 point, Transform target) => FindSightBlocker(eye, point, target) == null;

    /// <summary>What stops a line from the eye to the point, or null when it is clear: for logs that name the wall or crate.</summary>
    public Collider BlockerOf(Vector3 eye, Vector3 point) => FindSightBlocker(eye, point, null);

    private Collider FindSightBlocker(Vector3 eye, Vector3 point, Transform target)
    {
        Vector3 toPoint = point - eye;
        float distance = toPoint.magnitude;
        if (distance < 0.01f) return null;

        int count = Physics.RaycastNonAlloc(eye, toPoint / distance, SightHits, distance, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (BlocksSight(SightHits[i].collider, target)) return SightHits[i].collider;
        return null;
    }

    /// <summary>
    /// What Ruby went out of sight behind (WhatHides). Null when the line is clear. Asked on the frame she is lost, once.
    /// </summary>
    public Collider WhatHidPlayer() => _enemy.Player == null ? null : WhatHides(_enemy.Player.transform.position, _enemy.Player.transform);

    /// <summary>
    /// Of everything solid between their eyes and a point, the one nearest the point, or null when the line is clear.
    /// SightBlocker takes the first hit it finds, which is enough to know the line is blocked but not what she is behind
    /// when two things are in the way. The target's own colliders don't count.
    /// </summary>
    public Collider WhatHides(Vector3 point, Transform target)
    {
        Vector3 toPoint = point - _enemy.EyePosition;
        float distance = toPoint.magnitude;
        if (distance < 0.01f) return null;

        int count = Physics.RaycastNonAlloc(_enemy.EyePosition, toPoint / distance, SightHits, distance, ~0, QueryTriggerInteraction.Ignore);
        int nearest = -1;
        for (int i = 0; i < count; i++)
        {
            if (!BlocksSight(SightHits[i].collider, target)) continue;
            if (nearest < 0 || SightHits[i].distance > SightHits[nearest].distance) nearest = i;
        }
        return nearest < 0 ? null : SightHits[nearest].collider;
    }

    private bool BlocksSight(Collider hit, Transform target)
    {
        if (IsCharacter(hit) || (target != null && hit.transform.IsChildOf(target))) return false;
        // Windows: solid to bodies and bullets, but they look through them.
        return !hit.TryGetComponent(out SeeThrough _);
    }

    // Characters see past each other, ragdoll bones included: each bone is a body of its own.
    private bool IsCharacter(Collider collider)
    {
        Rigidbody body = collider.attachedRigidbody;
        if (body == null) return false;
        // Player null would match every body with no PlayerController above it (null == null) and see through every prop.
        return (_enemy.Player != null && body.GetComponentInParent<PlayerController>() == _enemy.Player) || body.GetComponentInParent<EnemyController>() != null;
    }
}
 