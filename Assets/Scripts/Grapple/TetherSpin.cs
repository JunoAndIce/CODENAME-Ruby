using UnityEngine;
using static VelocityUtil;

/// <summary>The spin's tuning, handed to each tether by the grapple.</summary>
public readonly struct SpinTuning
{
    /// <summary>A double tap's spin speed close in, at min length, in m/s.</summary>
    public readonly float SpinSpeed;
    /// <summary>A double tap's spin speed at Max Chain Length, in m/s.</summary>
    public readonly float SpinSpeedFar;
    /// <summary>A spin reeled all the way in and held, in m/s.</summary>
    public readonly float SpinSpeedHeld;
    /// <summary>Seconds to reach about 95% of full speed.</summary>
    public readonly float SpinUpTime;
    /// <summary>Seconds the hand holds the host in at min length before it spins.</summary>
    public readonly float SpinDelay;
    /// <summary>Her grip on a fan-out's running rope, in newtons.</summary>
    public readonly float ReleaseGrip;
    /// <summary>The share of its speed a bounce keeps.</summary>
    public readonly float SpinBounce;
    /// <summary>A double tap's swing, before it winds up, in m/s: the same at every distance, so it can be judged.</summary>
    public readonly float SwingSpeed;
    /// <summary>Seconds a double tap swings before it winds up into a spin.</summary>
    public readonly float SwingTime;

    public SpinTuning(float spinSpeed, float spinSpeedFar, float spinSpeedHeld, float spinUpTime, float spinDelay,
                      float releaseGrip, float spinBounce, float swingSpeed, float swingTime)
    {
        SpinSpeed = spinSpeed;
        SpinSpeedFar = spinSpeedFar;
        SpinSpeedHeld = spinSpeedHeld;
        SpinUpTime = spinUpTime;
        SpinDelay = spinDelay;
        ReleaseGrip = releaseGrip;
        SpinBounce = spinBounce;
        SwingSpeed = swingSpeed;
        SwingTime = swingTime;
    }
}

/// <summary>
/// The parked spin's rules and its state through one tether's life: when a held host parks, which way it goes round,
/// how it revs up, and when it bounces.
///
/// A host parks once the hand has held it in for Spin Delay (at once on a double tap), so tap, hold to pull and hold
/// to spin are three moves on one button. A double tap's starts as a swing, slow and the same speed all the way, so the
/// player can measure out how far it goes by how long they hold; held on, it winds up into the spin.
///
/// Its direction is chosen once per hold, when it arms, toward the reticle, and kept through bounces and re-parks, so the
/// reticle never undoes a bounce. The speed is the spin's own and is never read back off the host: the host moves in
/// straight steps round a circle, the rod takes some of its sideways speed each step, and a rev-up measured after that
/// loss stalls far below full speed.
/// </summary>
public sealed class TetherSpin
{
    // Within this many degrees of the line from her to the host, the reticle picks no side.
    private const float AimOnLineDegrees = 5f;
    // Slower than this, a lost step is a stall, not a hit worth bouncing off.
    private const float MinBounceSpeed = 2f;
    // A step that keeps less than this share of what an unobstructed one keeps was stopped by something.
    private const float StoppedShare = 0.5f;
    // How soon a swing is at its speed, and how soon one let go is at rest (about 95%): at once to the hand, with no snap.
    private const float SwingEase = 0.1f;
    /// <summary>The least a swing runs, however quick the press, so every double tap moves the host.</summary>
    public const float ShortestSwing = 0.1f;

    private readonly SpinTuning _tuning;
    private float _heldInFor;
    private bool _armed;
    private bool _started;
    private int _direction = 1;
    private int _chosen;

    private float _speed;
    private bool _swung;      // a double tap's, which swings before it spins
    private float _swungFor;
    public SpinTuning Tuning => _tuning;
    /// <summary>A double tap's, not yet wound up: let go, it stops where it is.</summary>
    public bool IsSwing => _swung && _swungFor < _tuning.SwingTime;

    public TetherSpin(SpinTuning tuning) => _tuning = tuning;

    /// <summary>A double tap's full speed at `radius`: `near` at min length, rising in a straight line to `far` at max,
    /// so a wide spin doesn't turn lazily.</summary>
    public static float SpinSpeedAt(float radius, float minLength, float maxLength, float near, float far) =>
        Mathf.Lerp(near, far, Mathf.InverseLerp(minLength, maxLength, radius));

    /// <summary>The share of the gap to full speed a step of `dt` closes: about 95% in Spin Up Time, like an arm winding
    /// up.</summary>
    public static float RevShare(float dt, float spinUpTime) =>
        spinUpTime > 0f ? 1f - Mathf.Exp(-3f * dt / spinUpTime) : 1f;

    /// <summary>The share of its speed a host let go of mid-swing loses over a step of `dt`.</summary>
    public static float SettleShare(float dt) => RevShare(dt, SwingEase);

    /// <summary>A double tap: the next park is a swing, from its start and toward the reticle as it is then, even one that
    /// takes over from another.</summary>
    public void BeginSwing()
    {
        _swung = true;
        _swungFor = 0f;
        _armed = false;
        _started = false;
    }

    /// <summary>
    /// +1 (counter-clockwise from above) or -1: the short way round toward `aim`, so the player picks which way it
    /// sweeps into a crowd. Within a few degrees of the line from her to the host, ahead or behind, the reticle picks no
    /// side and the host keeps its own way round, a stated rule that logs as such.
    /// </summary>
    public static int ChooseDirection(Vector3 player, Vector3 host, Vector3 aim, Vector3 hostVelocity)
    {
        Vector3 toHost = Flat(host - player), toAim = Flat(aim - player);
        float side = Vector3.SignedAngle(toHost, toAim, Vector3.up);   // positive: clockwise from above
        bool onLine = toAim.sqrMagnitude < 1e-6f || Mathf.Abs(side) < AimOnLineDegrees || Mathf.Abs(side) > 180f - AimOnLineDegrees;
        if (!onLine) return side > 0f ? -1 : 1;

        Vector3 counterClockwise = Vector3.Cross(toHost.normalized, Vector3.up);
        int own = Vector3.Dot(Flat(hostVelocity), counterClockwise) < 0f ? -1 : 1;
        DebugLog.Info($"Spin: the reticle is on the line ({side:0} deg), so the spin keeps the host's own way round.");
        return own;
    }

    /// <summary>The sideways speed an unobstructed host keeps through one step: it moves straight and the rod turns it
    /// back onto the circle, which costs more the further round it gets in a step.</summary>
    public static float ExpectedAfterStep(float spin, float radius, float dt)
    {
        float turn = spin * dt / Mathf.Max(radius, 0.01f);
        return spin / Mathf.Sqrt(1f + turn * turn);
    }

    /// <summary>Lost speed alone isn't a hit (a tumbling box snags its corners on the floor); a bounce also needs a
    /// wall-like contact that step.</summary>
    public static bool IsBounce(float along, float expected, bool wallContact, float spin) =>
        wallContact && spin > MinBounceSpeed && along < expected * StoppedShare;

    /// <summary>The servo's cap while parked: the plain cap plus the inward pull the fastest spin needs at min length,
    /// which covers every radius, since that pull is largest close in.</summary>
    public static float ParkedCap(float closeIn, float minLength, float dt) =>
        Tether.MaxCorrection + closeIn * closeIn / minLength * dt;

    /// <summary>
    /// One step's parking: `heldIn` is her hand holding the host in at the park distance. Arms after Spin Delay held in,
    /// or at once on `spinHere`, choosing the direction then; stays armed until the hand lets go. Returns whether the
    /// host is parked this step.
    /// </summary>
    public bool Park(bool gripped, bool heldIn, bool spinHere, float dt, Vector3 player, Vector3 host, Vector3 aim,
                     Vector3 hostVelocity)
    {
        _heldInFor = heldIn ? _heldInFor + dt : 0f;
        if (!gripped) _armed = _swung = false;
        else if (heldIn && !_armed && (spinHere || _heldInFor >= _tuning.SpinDelay))
        {
            _armed = true;
            _chosen = ChooseDirection(player, host, aim, hostVelocity);
        }
        bool parked = heldIn && _armed;
        if (!parked) _started = false;
        return parked;
    }

    /// <summary>
    /// One parked step: the velocity to add to the host so its sideways speed round her, along `outward`'s
    /// counter-clockwise tangent, is the spin's. `relative` is the host's velocity less hers, `wall` what it touched
    /// since the last step (null for nothing), `full` the speed it revs toward once it's past being a swing.
    /// </summary>
    public Vector3 Step(Vector3 outward, Vector3 relative, Collider wall, float full, float radius, float dt)
    {
        Vector3 counterClockwise = Vector3.Cross(outward, Vector3.up);
        float along = Vector3.Dot(relative, counterClockwise);

        if (!_started)
        {
            // Each park's first step: the way chosen this hold, from however fast it was already going that way.
            // A wall touched before the spin began isn't a hit on it.
            _started = true;
            if (_chosen != 0) _direction = _chosen;
            _chosen = 0;
            _speed = Mathf.Max(0f, along * _direction);
        }
        // A swing is for putting things down where they're wanted: what it meets stops it, and it leans there.
        else if (IsSwing) _speed = Mathf.Min(_speed, Mathf.Max(0f, along * _direction));
        else if (IsBounce(along * _direction, ExpectedAfterStep(_speed, radius, dt), wall != null, _speed))
        {
            DebugLog.Info($"SPIN BOUNCE off {wall.name} at {_speed:0.0} m/s");
            _direction = -_direction;
            _speed *= _tuning.SpinBounce;
        }

        if (IsSwing) _speed += (_tuning.SwingSpeed - _speed) * RevShare(dt, SwingEase);
        else _speed += (full - _speed) * RevShare(dt, _tuning.SpinUpTime);
        _swungFor += dt;
        return counterClockwise * (_direction * (_speed - along * _direction));
    }

}
