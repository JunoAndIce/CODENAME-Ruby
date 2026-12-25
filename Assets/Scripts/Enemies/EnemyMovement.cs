using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One enemy's body movement: walking a heading, turning, facing and the walks the states ask for.
/// Kept out of EnemyController so the controller doesn't carry the steering. The tuning (Turn Speed,
/// the look sweep) and the player stay on the controller and are read on every
/// call: Start fills the player after Awake builds this, and retuning in the Inspector during Play
/// must keep working.
/// </summary>
public class EnemyMovement
{
    private const float WanderSpotRadius = 0.5f;
    private const float RoomStrength = 2f;      // how hard someone close bends their walk: at arm's length, about 60 degrees off their way
    private const float RoomLookAhead = 0.75f;  // how far along the bent walk must be open ground, or they don't bend
    private const float SameFloorHeight = 1f;   // farther apart than this in height, they aren't sharing a floor
    private const int FreeSpotTries = 4;

    private readonly EnemyController _enemy;
    private readonly CapsuleCollider _capsule;
    private readonly System.Func<Rigidbody, bool> _propStopsThem;   // PropStopsThem, cached so PushLimit's calls don't allocate

    // The sweeping walk: they walk along _sweepWay while their body, and so their view, swings across it. The way
    // has to be held apart from their facing, which every other walk reads it from. Each enemy has their own
    // phase, so a team doesn't swing together.
    private readonly float _sweepPhase = Random.Range(0f, Mathf.PI * 2f);
    private bool _sweepNextMove;
    private Vector3 _sweepWay;
    private float _lastSweepStep = float.NegativeInfinity;

    // The facing walk: they walk along _faceWay while their body turns to keep a point in front of it, a cover walk with
    // the gun on the pocket. As with the sweep, the way is held apart from their facing, which every other walk reads it from.
    private bool _faceNextMove;
    private Vector3 _faceAt;
    private Vector3 _faceWay;
    private float _lastFaceStep = float.NegativeInfinity;

    // The last physics step a walk went through MoveToward. A walk that didn't run the step before, or that
    // stopped or backed away since, is setting off, not bending (see MoveToward).
    private float _lastWalkStep = float.NegativeInfinity;

    // The speed up and slow down (the user, 2026-11-26: "enemies should have start up and slow down time"), as Ruby's
    // (PlayerController.RampMove): the velocity their legs are driving at moves toward the one asked for at Acceleration,
    // or Deceleration when that is slower, and is delivered through PushLimit as before. It shapes the intent, never what
    // was delivered: ramping off a speed a pushed crate or a mate cut down would collapse a shove to a crawl, each step
    // starting from the last step's cut speed. Along the heading only: the heading already turns at Turn Speed, and a
    // velocity lagging it would carry them wide of the corners the path was planned round. A new way off the old one
    // keeps only the speed that lies along it, so turning back on themselves starts from standing.
    private Vector3 _moveVelocity;
    private float _lastRampStep = float.NegativeInfinity;
    // Breaking out of a hold they speed up at Break Into Run Time's gentler rate until this time: from the hold's creep
    // to a chase at Speed Up Time's rate was a snap, several times their speed in a fraction of a second.
    private float _breakIntoRunUntil = float.NegativeInfinity;
    private float _steadyUntil = float.NegativeInfinity;   // a shot's slowdown runs until here (SteadyForShot)

    public EnemyMovement(EnemyController enemy, CapsuleCollider capsule)
    {
        _enemy = enemy;
        _capsule = capsule;
        _propStopsThem = PropStopsThem;
    }

    // Their legs follow their routes' rule (EnemyController.PropRule):
    // - Careful: any prop that blocks the grid stops their legs, as it always did. Before props had rules a
    //   prop only blocked while it rested, and one they pushed never rested, so the way through it stayed
    //   open and they kept pushing however good the way round. Stopped, it settles, blocks, and they path
    //   round it.
    // - Forceful: only a heavy prop (at or over the grid's Shove Limit) stops them: "certain weight objects
    //   they should not even try". A light one is shoved with PushLimit's mass ratio (a 10 kg crate in front
    //   of a 50 kg enemy moves at 80% of their speed), and told it is being pressed: PushLimit asks only about
    //   a body the move heads into, so this call is exactly "being pushed". One that won't move jams and
    //   counts as heavy for a while (GridObstacle.NotePressed), so a shove into a wall always ends.
    // Anything without a GridObstacle, such as a loose gun, stays pushable: nothing plans round it, so
    // treating it as a wall would leave them stuck on it.
    private bool PropStopsThem(Rigidbody body)
    {
        if (!body.TryGetComponent(out GridObstacle obstacle)) return false;
        if (_enemy.PropRule == PropRule.Careful || !obstacle.IsLight) return true;
        obstacle.NotePressed(Time.fixedTime);
        return false;
    }

    /// <summary>The speed of the last move it was told to make, 0 once stopped: how fast it's trying to go.</summary>
    public float IntendedSpeed { get; private set; }

    /// <summary>
    /// A hold they were creeping in has ended and they hunt again: for Break Into Run Time they speed up at its gentler
    /// rate, so the step from the creep to a chase reads as breaking into a run.
    /// </summary>
    public void BreakIntoRun() => _breakIntoRunUntil = Time.fixedTime + _enemy.BreakIntoRunTime;

    /// <summary>
    /// They fired: for Shot Slow Time every move goes at Shot Slow Factor of its speed, steadying the gun on the run.
    /// Ruby gains ground on each shot, so a chaser who keeps firing loses touch and one who holds fire keeps up.
    /// </summary>
    public void SteadyForShot() => _steadyUntil = Time.fixedTime + _enemy.ShotSlowTime;

    /// <summary>The speed a move asked for, slowed by the factor while a shot's steady runs (until steadyUntil).</summary>
    public static float SteadiedSpeed(float speed, float now, float steadyUntil, float factor) =>
        now < steadyUntil ? speed * factor : speed;

    /// <summary>The speed their legs are driving at, ramped (Acceleration, Deceleration): above 0 through a slide to a stop.</summary>
    public float Speed => _moveVelocity.magnitude;

    // One step's worth of ramp, once a physics step: a Stop in a state's Tick and a walk in its FixedTick, or two stops,
    // in one step mustn't speed up or brake twice.
    private float RampStep()
    {
        if (Time.fixedTime == _lastRampStep) return 0f;
        _lastRampStep = Time.fixedTime;
        return Time.fixedDeltaTime;
    }

    private static float Change(float rate, float step) => step > 0f ? rate * step : 0f;   // infinite rate × no step is no change, not NaN

    // Drives one step along a unit heading toward a speed, through the ramp.
    private void Drive(Vector3 heading, float speed)
    {
        float step = RampStep();
        // Through the ramp like any change of speed: Slow Down Time into the steady and Speed Up Time out of it, no snap.
        speed = SteadiedSpeed(speed, Time.fixedTime, _steadyUntil, _enemy.ShotSlowFactor);
        float carried = Mathf.Max(0f, Vector3.Dot(_moveVelocity, heading));
        float rate = speed < carried ? _enemy.Deceleration
            : Time.fixedTime < _breakIntoRunUntil ? _enemy.BreakIntoRunAcceleration
            : _enemy.Acceleration;
        _moveVelocity = heading * Mathf.MoveTowards(carried, speed, Change(rate, step));
        VelocityUtil.SetFlatVelocity(_enemy.Body, PushLimit.Limit(_capsule, _moveVelocity, _propStopsThem));
    }

    /// <summary>
    /// Curved Movement for realism.
    /// They turn their walking heading at Turn Speed, and slows to fit the turn only for a point they must reach.
    /// Setting off, they turn on the spot instead: the arc is for bends in a walk, and the facing they had
    /// standing isn't a walking heading. Holding or backing away they face Ruby, so an arc from there walked
    /// an enemy at the gun's Min Distance into her on their way to a spot behind them, got them backed away,
    /// and they dropped the spot and picked another, over and over with her standing still.
    /// Every path the navigator follows comes through here, so all of them keep Personal Space (MakeRoom).
    /// Braking to stop where the walk ends, stopIn along the path: no faster than they can lose over what is left,
    /// so they come to rest on the spot instead of sliding Slow Down Time past it. Braked only for the walk's end, not each
    /// corner the path turns at: those it bends round, at the speed Turn Speed fits.
    /// </summary>
    public void MoveToward(Vector3 target, float speed, bool mustReach, float stopIn)
    {
        Transform transform = _enemy.transform;
        Vector3 direction = target - transform.position;
        direction.y = 0f;

        bool settingOff = Time.fixedTime - _lastWalkStep > Time.fixedDeltaTime * 1.5f;
        _lastWalkStep = Time.fixedTime;

        // Picked up from their facing when a sweeping walk begins, then kept: they stray from it to look.
        bool sweeping = _sweepNextMove;
        _sweepNextMove = false;
        if (sweeping && Time.fixedTime - _lastSweepStep > Time.fixedDeltaTime * 1.5f) _sweepWay = transform.forward;

        // Likewise picked up when a facing walk begins.
        bool facing = _faceNextMove;
        _faceNextMove = false;
        if (facing && Time.fixedTime - _lastFaceStep > Time.fixedDeltaTime * 1.5f) _faceWay = transform.forward;

        Vector3 heading = sweeping ? _sweepWay : facing ? _faceWay : transform.forward;
        heading.y = 0f;
        float fitted = speed;
        // Closer than 10 cm there is no direction worth turning to: keep the heading and speed.
        if (direction.sqrMagnitude > 0.01f)
        {
            float distance = direction.magnitude;
            direction = MakeRoom(direction);
            // The sweeping walk keeps its own way, picked up as it begins.
            if (settingOff && !sweeping) heading = direction.normalized;
            // Fit the speed only to a point they must reach. A flow-field step rolls ahead every
            // step, so there is nothing to orbit and the cap would only slow a chase on ordinary
            // bends; its last step, the goal cell, stops rolling and is a point they must reach.
            if (mustReach)
                fitted = Steering.SpeedToFit(speed, _enemy.TurnSpeed, distance, Vector3.Angle(heading, direction));
            if (!float.IsInfinity(stopIn) && !float.IsInfinity(_enemy.Deceleration))
                fitted = Mathf.Min(fitted, Mathf.Sqrt(2f * _enemy.Deceleration * stopIn));
            heading = Steering.TurnToward(heading, direction, _enemy.TurnSpeed * Time.fixedDeltaTime);
            // A facing walk turns the body to its point below instead: the legs and the view don't follow the way.
            if (!facing) transform.rotation = Quaternion.LookRotation(heading, Vector3.up);
        }
        else if (heading.sqrMagnitude > 0.0001f)
            heading.Normalize();

        if (facing)
        {
            _faceWay = heading;
            _lastFaceStep = Time.fixedTime;
            TurnToward(_faceAt);
        }

        if (sweeping)
        {
            _sweepWay = heading;
            _lastSweepStep = Time.fixedTime;
            float sweep = _enemy.WalkSweepAngle * Mathf.Sin(_sweepPhase + Time.fixedTime * Mathf.PI * 2f / _enemy.LookSweepPeriod);
            if (heading.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(heading, Vector3.up) * Quaternion.Euler(0f, sweep, 0f);
        }

        // The fitted speed, so the animation sees them slow in a tight turn.
        IntendedSpeed = fitted;
        Drive(heading, fitted);
    }

    // Bends a walk away from any enemy inside Personal Space, harder the closer they are, so they curve round
    // each other instead of walking into each other's capsules and pushing. Equal weights block each other
    // (PushLimit), so without this two in a doorway stood grinding until a timer ran out. One dead ahead also
    // adds a step to their own right: met head-on, pushing straight back would only stop them both, and each
    // going right is how two people pass. Only for one on their feet: a body down or on the chain isn't anyone
    // to make room for. A bend into a wall isn't taken: they keep to their way and the push rule handles it,
    // because a corridor too narrow to pass in has no room to make. With no Intel there is no list of who
    // else is here, which Start has already reported.
    private Vector3 MakeRoom(Vector3 direction)
    {
        float space = _enemy.PersonalSpace;
        Intel intel = _enemy.Intel;
        if (space <= 0f || intel == null) return direction;

        Vector3 position = _enemy.transform.position;
        Vector3 forward = direction.normalized;
        Vector3 right = new(forward.z, 0f, -forward.x);
        Vector3 away = Vector3.zero;
        IReadOnlyList<EnemyController> enemies = intel.Enemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            EnemyController other = enemies[i];
            if (other == null || other == _enemy || other.Health.IsDead || other.IsOverridden) continue;

            Vector3 offset = position - other.transform.position;
            if (Mathf.Abs(offset.y) > SameFloorHeight) continue;
            offset.y = 0f;
            float gap = offset.magnitude;
            if (gap >= space) continue;

            float press = 1f - gap / space;
            // Standing exactly on them there is no way out to read: back the way they were going.
            Vector3 outward = gap > 0.001f ? offset / gap : -forward;
            away += outward * press;
            float ahead = Vector3.Dot(-outward, forward);
            if (ahead > 0f) away += right * (ahead * press);
        }
        if (away == Vector3.zero) return direction;

        Vector3 bent = forward + away * RoomStrength;
        if (bent.sqrMagnitude < 0.0001f) return direction;

        PathGrid grid = PathGrid.At(position);
        if (grid == null || !grid.HasLineOfSight(position, position + bent.normalized * RoomLookAhead, 1, PropRule.Careful)) return direction;
        return bent;
    }

    /// <summary>Whether another enemy on their feet stands within Personal Space of a point.</summary>
    public bool IsSpaceTaken(Vector3 point)
    {
        Intel intel = _enemy.Intel;
        if (intel == null) return false;

        // Floors, not heights: an enemy's root stands about a metre above a cell's floor, which sits on
        // SameFloorHeight, so a sub-millimetre difference in resting height decided whether spots were
        // avoided at all. A point on no grid is on no floor, so nobody shares it.
        PathGrid floor = PathGrid.At(point);
        if (floor == null) return false;

        IReadOnlyList<EnemyController> enemies = intel.Enemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            EnemyController other = enemies[i];
            if (other == null || other == _enemy || other.Health.IsDead || other.IsOverridden) continue;
            Vector3 at = other.transform.position;
            if (PathGrid.At(at) == floor && VelocityUtil.FlatDistance(at, point) < _enemy.PersonalSpace) return true;
        }
        return false;
    }

    /// <summary>
    /// A random spot in an area, at least minDistance from where they stand, and not inside anyone's space
    /// when one can be found in a few tries. In a crowded area the last try stands: walking there and being
    /// blocked is already handled, and a false here means something else, that the area has no ground.
    /// </summary>
    public bool TryPickFreeSpot(GridArea area, float minDistance, out Vector3 spot)
    {
        spot = area.Centre;
        for (int i = 0; i < FreeSpotTries; i++)
        {
            if (!_enemy.Navigator.PickSpotInArea(area, minDistance, out spot)) return false;
            if (!IsSpaceTaken(spot)) return true;
        }
        return true;
    }

    /// <summary>
    /// Held on the chain: their flat slide slows by `deceleration` m/s² for this physics step, as
    /// feet dragging on the floor would, and never reverses. The chain still moves them: the rope
    /// re-closes any gap each step, so this only stops the coasting a yank, a stopped reel or a
    /// bump leaves behind, which their frictionless capsule otherwise kept forever.
    /// </summary>
    public void DragFeet(float deceleration)
    {
        Vector3 flat = VelocityUtil.Flatten(_enemy.Body.linearVelocity);
        float speed = flat.magnitude;
        if (speed < 0.0001f) return;
        float slower = Mathf.Max(0f, speed - deceleration * Time.fixedDeltaTime);
        VelocityUtil.SetFlatVelocity(_enemy.Body, flat * (slower / speed));
    }

    /// <summary>Stops walking: their legs brake at Deceleration, so they slide to a stop over Slow Down Time at most.</summary>
    public void Stop()
    {
        _lastWalkStep = float.NegativeInfinity;
        IntendedSpeed = 0f;
        _moveVelocity = Vector3.MoveTowards(_moveVelocity, Vector3.zero, Change(_enemy.Deceleration, RampStep()));
        VelocityUtil.SetFlatVelocity(_enemy.Body, PushLimit.Limit(_capsule, _moveVelocity, _propStopsThem));
    }

    /// <summary>
    /// Stops dead, legs and all, with no slide: for when something else takes the body (the chain's grab) or it is
    /// stood up from a ragdoll, where speed kept from before would carry into what comes after.
    /// </summary>
    public void Halt()
    {
        _lastWalkStep = float.NegativeInfinity;
        IntendedSpeed = 0f;
        _moveVelocity = Vector3.zero;
        VelocityUtil.SetFlatVelocity(_enemy.Body, Vector3.zero);
    }

    /// <summary>
    /// Backs toward a spot while facing the player: an armed enemy giving ground keeps its gun on
    /// her instead of turning its back, which MoveToward would do.
    /// </summary>
    public void StepAway(Vector3 spot, float speed)
    {
        // Backing away isn't walking a heading: the walk after it sets off afresh.
        _lastWalkStep = float.NegativeInfinity;
        IntendedSpeed = speed;
        FaceTarget();
        Vector3 direction = spot - _enemy.transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
        {
            Stop();
            return;
        }
        Drive(MakeRoom(direction).normalized, speed);
    }

    /// <summary>
    /// Turns their body toward a heading about Y, at Turn Speed, and says whether they're facing it.
    /// For standing at their post: facing the way they started once they're back.
    /// </summary>
    public bool TurnToYaw(float yaw)
    {
        Transform transform = _enemy.transform;
        Vector3 goal = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        Vector3 heading = transform.forward;
        heading.y = 0f;
        if (heading.sqrMagnitude > 0.0001f && Vector3.Angle(heading, goal) < 1f) return true;

        heading = Steering.TurnToward(heading, goal, _enemy.TurnSpeed * Time.fixedDeltaTime);
        transform.rotation = Quaternion.LookRotation(heading, Vector3.up);
        return false;
    }

    /// <summary>
    /// Turns their body toward a point at Turn Speed, flat, and says whether they're facing it. For a beat, which
    /// turns them toward what caused it rather than snapping them round. A point on top of them leaves them as
    /// they are.
    /// </summary>
    public bool TurnToward(Vector3 point)
    {
        Vector3 direction = point - _enemy.transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) return true;
        return TurnToYaw(Quaternion.LookRotation(direction, Vector3.up).eulerAngles.y);
    }

    /// <summary>
    /// Moves at a flat velocity they are letting run down, not one they are walking at: the draw's coast to a
    /// stop. The speed it reads as is that velocity's, so the legs slow with it.
    /// </summary>
    public void Coast(Vector3 flatVelocity)
    {
        _lastWalkStep = float.NegativeInfinity;
        IntendedSpeed = flatVelocity.magnitude;
        _moveVelocity = flatVelocity;
        RampStep();
        VelocityUtil.SetFlatVelocity(_enemy.Body, flatVelocity);
    }

    /// <summary>Face a point at once, ignoring height: forward must never tilt, or the body drives vertically.</summary>
    public void FaceToward(Vector3 point)
    {
        Transform transform = _enemy.transform;
        Vector3 direction = point - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) return;
        transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
    }

    /// <summary>
    /// Stops and turns their body side to side about where they were facing, baseYaw, so a look reads as
    /// looking about. The look lasts duration, and the sweep is stretched to a whole number of
    /// sweeps within it, so they end facing the way they began: a fixed period left a 1.5 s look 70
    /// degrees off the spot they'd been looking at. It sets the heading about Y alone: their root never
    /// pitches in play, and a tilt would drive them off the floor. For FixedTick, where the walk also
    /// writes the heading.
    /// </summary>
    public void LookAround(float baseYaw, float elapsed, float duration)
    {
        Stop();
        duration = Mathf.Max(duration, 0.01f);
        float sweeps = Mathf.Max(1f, Mathf.Round(duration / _enemy.LookSweepPeriod));
        float sweep = _enemy.LookSweepAngle * Mathf.Sin(Mathf.Min(elapsed, duration) * Mathf.PI * 2f * sweeps / duration);
        _enemy.transform.rotation = Quaternion.Euler(0f, baseYaw + sweep, 0f);
    }

    /// <summary>Face the player, ignoring height — otherwise forward tilts and we drive vertically.</summary>
    public void FaceTarget()
    {
        PlayerController player = _enemy.Player;
        if (player == null) return;

        Vector3 target = player.transform.position;
        target.y = _enemy.transform.position.y;
        _enemy.transform.LookAt(target);
    }

    // The navigator steps with physics and takes the time from its caller; the states call these from their physics tick.

    /// <summary>Pathfind to a fixed point around walls; stops on arrival.</summary>
    public NavResult PathTo(Vector3 target, float speed) => _enemy.Navigator.WalkTo(target, speed, Time.fixedTime);

    /// <summary>Walk to a patrol point's area.</summary>
    public NavResult PatrolTo(PatrolPoint point, float speed) => _enemy.Navigator.WalkToArea(point.Area, speed, Time.fixedTime);

    /// <summary>
    /// A random spot in a wandered area, at least a quarter of the way across it from here (half a
    /// circle's radius), so each walk reads as roaming rather than shuffling.
    /// </summary>
    public bool TryPickWanderSpot(PatrolPoint point, out Vector3 spot)
    {
        GridArea area = point.Area;
        return TryPickFreeSpot(area, area.Span * 0.25f, out spot);
    }

    /// <summary>
    /// Walk to a wander spot, as an area just big enough to arrive in: with a wider one, another
    /// enemy standing on the spot would count as arrived instead of blocked.
    /// </summary>
    public NavResult WanderTo(Vector3 spot, float speed) => WalkTo(spot, WanderSpotRadius, speed);

    /// <summary>
    /// The same walk, at a search's creep, with their body and view sweeping side to side across their way
    /// instead of stopping to turn. Only the next move sweeps, so it can't outlive the walk that asked for it.
    /// </summary>
    public NavResult SweepTo(Vector3 spot, float speed)
    {
        _sweepNextMove = true;
        NavResult result = WanderTo(spot, speed);
        _sweepNextMove = false;
        return result;
    }

    /// <summary>
    /// The same walk with their body turned to a point instead of their way, at Turn Speed: a cover walk keeps the gun on
    /// the pocket. Only the next move faces, so it can't outlive the walk that asked for it.
    /// </summary>
    public NavResult WalkFacing(Vector3 spot, float reach, float speed, Vector3 faceAt)
    {
        _faceNextMove = true;
        _faceAt = faceAt;
        NavResult result = WalkTo(spot, reach, speed);
        _faceNextMove = false;
        return result;
    }

    /// <summary>
    /// One straight step toward a point, body turned to another, never along a route: the last few steps of a cover walk,
    /// from where the route left them to the exact spot, or to the peek beside it. The caller checked the way is open.
    /// </summary>
    public void StepFacing(Vector3 spot, float speed, Vector3 faceAt)
    {
        _faceNextMove = true;
        _faceAt = faceAt;
        Vector3 left = spot - _enemy.transform.position;
        left.y = 0f;
        MoveToward(spot, speed, true, left.magnitude);
        _faceNextMove = false;
    }

    /// <summary>Walk until within reach of a point.</summary>
    public NavResult WalkTo(Vector3 point, float reach, float speed) => _enemy.Navigator.WalkToArea(GridArea.Circle(point, reach), speed, Time.fixedTime);

    /// <summary>Chase the player along this floor's shared flow field, or as near as they can get when she stands where the grid has no way in.</summary>
    public void PathToPlayer(float speed)
    {
        PlayerController player = _enemy.Player;
        if (player != null) _enemy.Navigator.ChaseTo(player.transform, speed, Time.fixedTime, getClose: true);
    }

    /// <summary>
    /// Chase another body along its floor's shared field, which every chaser of it reads (a team
    /// following its checker). Stops and warns once when it is on another floor or no grid.
    /// </summary>
    public void ChaseTo(Transform target, float speed) => _enemy.Navigator.ChaseTo(target, speed, Time.fixedTime);
}
