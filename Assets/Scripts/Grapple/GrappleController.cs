using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Ruby's whip grapple. The chain is the one exclusive thing she does, so it has phases rather than her having
/// states: moving and shooting carry on whatever the chain is doing.
///
/// Ready, it marks the node nearest her aim (see GrappleNode.FindBest) and shows the orb on it; a Grab press launches
/// the whip there. Flying, the whip strikes out. Attached, from the moment it lands, the Tether solves each physics
/// step and hands her the walk limit. Pull, read by PullReading, cracks the whip and then, once
/// it's clear no second press is coming, yanks (a tap) or reels (a hold). It does nothing on what she can't move, and nothing until the whip lands. Reeled all the
/// way in and held, the host spins round her (see TetherSpin); a double tap swings it where it is, and spins it if held on.
///
/// Grab held on a host charges a throw and Fire throws it along her aim; a quick Grab drops it, a longer one let go only
/// cancels, and on static world a Grab press lets go. The throw lands on the click and the chain detaches at once, so
/// the next hook can follow: Trailing, the whip rides the thrown host for a beat as a visual only, and a launch cuts
/// it short. A host thrown, or let go while spinning, passes through her for a moment, so one sent from behind her
/// doesn't hit her in the back.
///
/// Input is polled from her PlayerInput by action name, looked up once in Awake; a missing action throws there, so a
/// rename fails on entering Play instead of silently doing nothing. It runs before her controller each frame and
/// physics step, so the walk limit it sets is the one she applies that step.
/// </summary>
[DefaultExecutionOrder(-50)]
[RequireComponent(typeof(Rigidbody))]
public class GrappleController : MonoBehaviour
{
    [Header("Reach")]
    [Tooltip("The longest the rope gets, in metres: nodes further than this can't be hooked, and loose rope pays out no further. The pad's aim ring is this radius, so its edge marks the furthest node she can hook.")]
    [SerializeField, Min(0.1f)] private float _maxChainLength = 9f;
    [Tooltip("The shortest the rope gets, in metres. A hooked body's rope is never shorter than what keeps it clear of her, whatever this says.")]
    [SerializeField, Min(0.1f)] private float _minChainLength = 1f;
    [Tooltip("How near the aim a node must be to be marked, in metres.")]
    [SerializeField, Min(0f)] private float _snapRadius = 2f;

    [Header("Pull")]
    [Tooltip("The yank's impulse, in newton-seconds: a host comes in at this over its mass, so lighter ones come faster.")]
    [SerializeField, Min(0f)] private float _yankImpulse = 230f;
    [Tooltip("The fastest a yank brings anything in, in metres per second, however light.")]
    [SerializeField, Min(0f)] private float _yankMaxSpeed = 40f;
    [Tooltip("How fast a held pull reels the rope in, in metres per second. A heavier host comes slower, whatever this says.")]
    [SerializeField, Min(0f)] private float _reelSpeed = 10f;
    [Tooltip("Seconds from a pull's press until it's read, and nothing moves before then: pressed again inside it, the host swings where it is; let go by its end, it yanks; still held, it reels. Also how soon after a swing another press swings again. Longer makes double taps easier, and yanks and reels later.")]
    [SerializeField, Min(0.05f)] private float _pullWindow = 0.4f;

    [Header("Spin")]
    [Tooltip("A double tap's spin speed close in, at the rope's shortest, in metres per second. It rises to Spin Speed Far at Max Chain Length.")]
    [SerializeField, Min(0f)] private float _spinSpeed = 32f;
    [Tooltip("A double tap's spin speed at Max Chain Length, in metres per second, so a wide spin doesn't turn lazily.")]
    [SerializeField, Min(0f)] private float _spinSpeedFar = 40f;
    [Tooltip("The spin speed reeled all the way in and held, in metres per second: the full commitment, the hardest hitting.")]
    [SerializeField, Min(0f)] private float _spinSpeedHeld = 40f;
    [Tooltip("Seconds a spin takes to reach about 95% of its speed, winding up rather than snapping.")]
    [SerializeField, Min(0.01f)] private float _spinUpTime = 0.7f;
    [Tooltip("Seconds a host must be held all the way in before it spins, so holding to pull a little long doesn't spin it by accident. A double tap spins at once.")]
    [SerializeField, Min(0f)] private float _spinDelay = 0.25f;
    [Tooltip("Her grip on the rope as a let-go spin fans out, in newtons: the host slows by this over its mass, so light things are caught almost at once.")]
    [SerializeField, Min(0f)] private float _releaseGrip = 2500f;
    [Tooltip("The share of its speed a spun host keeps when it bounces off a wall and reverses.")]
    [SerializeField, Range(0f, 1f)] private float _spinBounce = 0.7f;
    [Tooltip("How fast a double tap swings a host round her before it winds up into a spin, in metres per second: the same at every distance, so how far it goes is how long it's held. Under the enemies' Notice Speed, moving things round a room draws no eyes.")]
    [SerializeField, Min(0f)] private float _swingSpeed = 6.5f;
    [Tooltip("Seconds a double tap can be held before its swing winds up into a full spin. Let go sooner, the host stops where it is.")]
    [SerializeField, Min(0f)] private float _swingTime = 0.4f;

    [Header("Throw")]
    [Tooltip("Throw strength at full charge, split by mass with hers: light things fly faster.")]
    [SerializeField, Min(0f)] private float _throwImpulse = 120f;
    [Tooltip("A right click released sooner than this, in seconds, drops what the chain holds. Held longer, letting go only cancels the charge.")]
    [SerializeField, Min(0f)] private float _tapThreshold = 0.3f;
    [Tooltip("Seconds right click must be held, from the press, before a throw goes at full strength.")]
    [SerializeField, Min(0.01f)] private float _fullChargeTime = 0.8f;
    [Tooltip("A throw just past the tap threshold goes at this share of Throw Impulse, so the weakest throw still flies.")]
    [SerializeField, Range(0f, 1f)] private float _minThrowFraction = 0.3f;
    [Tooltip("Seconds after a throw, or letting go of a spin, that the host can't hit her, so one sent from behind passes through her.")]
    [SerializeField, Min(0f)] private float _throwPassThrough = 0.15f;

    [Header("Charge Jiggle")]
    [Tooltip("How far the held thing shakes sideways, in metres, just past the tap threshold.")]
    [SerializeField, Min(0f)] private float _jiggleMinAmplitude = 0.03f;
    [Tooltip("How far it shakes at full charge, in metres.")]
    [SerializeField, Min(0f)] private float _jiggleMaxAmplitude = 0.1f;
    [Tooltip("Shakes per second while the charge builds.")]
    [SerializeField, Min(0f)] private float _jiggleFrequency = 12f;
    [Tooltip("Shakes per second once the charge is full, so reaching it can be felt without a meter.")]
    [SerializeField, Min(0f)] private float _jiggleFullFrequency = 22f;

    [Header("Look")]
    [Tooltip("Where the chain is drawn from: a child at her right side on the stand-in, her right hand on the rigged body. Only the drawing starts here; the rope's physics works from her centre of mass.")]
    [SerializeField] private Transform _chainHand;
    [Tooltip("Diameter of the orb shown on the marked node, in metres.")]
    [SerializeField, Min(0.01f)] private float _aimOrbSize = 0.4f;

    internal const string GrabActionName = "Grab";
    internal const string PullActionName = "Pull";
    // Public: the revolver reads its trigger from the same action, since one click either throws or fires.
    public const string FireActionName = "Fire";

    private enum Phase { Ready, Flying, Attached, Trailing }

    // How long the whip rides a thrown host.
    private const float TrailSeconds = 0.4f;
    private static readonly List<Collider> PlayerColliders = new();
    private static readonly List<Collider> HostColliders = new();

    private Rigidbody _body;
    private IGrappleUser _user;
    private GrappleVisuals _visuals;
    private InputAction _grab;
    private InputAction _pull;
    private InputAction _fire;
    private PullReading _reading;
    // The last host thrown or let go spinning, against her, briefly.
    private readonly PassThrough _sentOff = new();

    private Phase _phase;
    private GrappleNode _target;
    private WhipChain _whip;
    private Tether _tether;
    private int _throwId;   // this hold's throw (Disturbance.NewThrow): every stamp of the host while held carries it
    // Set when the whip is thrown, so the rope starts as long as the throw was, not as far as she has walked since.
    private float _launchLength;
    // This press came on a host running out from a spin, so it holds it while it's being read.
    private bool _catching;
    private bool _charging;
    private int _throwFrame = -1;   // the frame a throwing click was read, so the same click can't also fire
    // This charge began with the launching click still held: let go early, it only cancels, since as a tap it would
    // drop what was just grabbed.
    private bool _chargeBuffered;
    private float _chargeHeld;
    // Trailing: the thrown host's node the whip rides, until when, and the rope's length as it left.
    private GrappleNode _trailNode;
    private float _trailEnds;
    private float _trailLength;

    public float MaxChainLength => _maxChainLength;
    /// <summary>The node a Grab press would hook now. Null when none is in reach.</summary>
    public GrappleNode Marked { get; private set; }
    /// <summary>
    /// While a throw charges, left click throws instead of firing, and on the frame the throwing click is read it must not
    /// fire too. The grapple runs before the gun each frame, so the gun reads this after the click was handled.
    /// </summary>
    public bool BlocksGun => _charging || _throwFrame == Time.frameCount;

    /// <summary>
    /// Flat, from her centre through the aim point: the same direction for the same cursor wherever the host is in its
    /// swing, so throws and releases go where she points. Aimed at her own centre there's no direction to read, so it's
    /// the way she faces.
    /// </summary>
    public Vector3 AimDirection
    {
        get
        {
            Vector3 aim = _user.AimPoint - _body.worldCenterOfMass;
            aim.y = 0f;
            if (aim.sqrMagnitude > 1e-6f) return aim.normalized;
            DebugLog.Info($"{name}: aimed at her own centre, so she sends it the way she faces.", this);
            Vector3 facing = transform.forward;
            facing.y = 0f;
            return facing.normalized;
        }
    }

    /// <summary>A throw's share of Throw Impulse after Grab was held `held` seconds: from `minFraction` just past the tap
    /// threshold up to full at Full Charge Time, and held there.</summary>
    public static float ThrowFraction(float held, float tapThreshold, float fullChargeTime, float minFraction) =>
        Mathf.Lerp(minFraction, 1f, Mathf.InverseLerp(tapThreshold, fullChargeTime, held));

    private void Awake()
    {
        _body = GetComponent<Rigidbody>();
        _user = GetComponent<IGrappleUser>();
        var input = GetComponent<PlayerInput>();
        string missing = input == null ? "a PlayerInput"
            : input.actions == null ? "an Actions asset on her PlayerInput"
            : _user == null ? "an IGrappleUser (her PlayerController) on the same GameObject"
            : _chainHand == null ? "a Chain Hand to draw the chain from"
            : null;
        if (missing != null)
        {
            Debug.LogError($"{name}: GrappleController needs {missing}, so the grapple is disabled.", this);
            enabled = false;
            return;
        }

        _grab = input.actions.FindAction(GrabActionName, throwIfNotFound: true);
        _pull = input.actions.FindAction(PullActionName, throwIfNotFound: true);
        _fire = input.actions.FindAction(FireActionName, throwIfNotFound: true);
        _reading = new PullReading(_pullWindow);
        _visuals = new GrappleVisuals(_aimOrbSize);
    }

    private void OnValidate()
    {
        if (_minChainLength > _maxChainLength) _minChainLength = _maxChainLength;
        _fullChargeTime = Mathf.Max(_fullChargeTime, _tapThreshold + 0.01f);
    }

    /// <summary>
    /// Lets go of whatever it holds, drops a whip in flight and a charge, and switches the grapple off: for a holder who
    /// can no longer act. Done here rather than left to OnDisable, which edit mode doesn't run.
    /// </summary>
    public void StandDown()
    {
        LetGo();
        _visuals?.HideOrb();
        // Only LateUpdate hides the chain, and a switched-off grapple runs none: left to it, the chain hangs drawn in the air.
        _visuals?.HideChain();
        enabled = false;
    }

    private void OnDisable()
    {
        LetGo();
        _sentOff.Clear();
        _visuals?.HideOrb();
        _visuals?.HideChain();
    }

    private void OnDestroy() => _visuals?.Dispose();

    private void Update()
    {
        bool grabPressed = _grab.WasPressedThisFrame();
        // A throw's trail is only a visual, so the next hook can go straight out and cut it short.
        if (_phase is Phase.Ready or Phase.Trailing)
        {
            Marked = GrappleNode.FindBest(GrappleNode.All, _body.worldCenterOfMass, _user.AimPoint, _maxChainLength, _snapRadius, Marked, _body);
            if (grabPressed && Marked != null) Launch(Marked);
        }
        else
        {
            Marked = null;
            if (_phase == Phase.Attached && !TetherLost())
            {
                ReadPull(false);
                UpdateThrow(grabPressed);
            }
        }

        if (Marked != null) _visuals.ShowOrb(Marked.AnchorPoint);
        else _visuals.HideOrb();
    }

    private void FixedUpdate()
    {
        _sentOff.Tick(Time.time);
        if (_phase == Phase.Ready) return;
        float dt = Time.fixedDeltaTime;
        if (_phase == Phase.Trailing)
        {
            StepTrail(dt);
            return;
        }
        if (TargetLost()) return;

        if (_phase == Phase.Flying)
        {
            _whip.Step(_chainHand.position, _target.AnchorPoint, _launchLength, null, dt);
            if (_whip.Arrived)
            {
                var spin = new SpinTuning(_spinSpeed, _spinSpeedFar, _spinSpeedHeld, _spinUpTime, _spinDelay, _releaseGrip, _spinBounce, _swingSpeed, _swingTime);
                _tether = new Tether(_body, _target, _launchLength, _minChainLength, _maxChainLength, spin);
                _throwId = Disturbance.NewThrow();
                _phase = Phase.Attached;
                // The landing starts the hold, so it is the same throw: heard, then thrown, it counts once (final review, 2026-12-11).
                Stimuli.WhipLanding(_target.AnchorPoint, _body.transform, _throwId);
                ReadPull(true);
                if (_tether.Host != null && _grab.IsPressed()) StartCharge(buffered: true);
            }
            return;
        }

        if (TetherLost()) return;
        _tether.AimPoint = _user.AimPoint;
        WalkLimit limit = _tether.Solve(dt);
        _user.LimitMove(limit);
        if (_tether.Host != null)
        {
            _target.NoteHeld(_body.position, Time.fixedTime);
            // A held body leads back to her, and so does whatever it knocks into: the enemies' senses trace a
            // thrown body to its Disturbance origin. Unstamped, they searched where it was seen mid-flight.
            Disturbance.Stamp(_tether.Host, _body.position, _throwId);
        }
        Jiggle();
        _whip.Step(_chainHand.position, _target.AnchorPoint, _tether.Length, _tether.Wraps, dt);
    }

    private void LateUpdate()
    {
        if (_whip == null)
        {
            _visuals?.HideChain();
            return;
        }
        // Physics steps don't run every frame; the hand is drawn where it is posed now, so the chain never trails it.
        _whip.Points[0] = _chainHand.position;
        _visuals.DrawChain(_whip.Points, _whip.PointCount);
    }

    private void Launch(GrappleNode node)
    {
        _target = node;
        Vector3 toNode = node.AnchorPoint - _body.worldCenterOfMass;
        toNode.y = 0f;
        _launchLength = Mathf.Min(toNode.magnitude, _maxChainLength);
        _whip = new WhipChain(_chainHand.position, node.AnchorPoint, _launchLength, _body, node);
        _trailNode = null;
        _phase = Phase.Flying;
    }

    // Held on a host, Grab charges, full at Full Charge Time; Fire throws at the charge so far. Letting Grab go first
    // cancels, or drops the host if it was only a tap. Static world has nothing to throw, so the press lets go.
    private void UpdateThrow(bool grabPressed)
    {
        if (grabPressed)
        {
            if (_tether.Host == null)
            {
                LetGo();
                return;
            }
            StartCharge(buffered: false);
        }
        if (!_charging) return;

        _chargeHeld += Time.deltaTime;
        if (_fire.WasPressedThisFrame())
        {
            Throw();
            return;
        }
        if (_grab.IsPressed()) return;

        _charging = false;
        if (_chargeHeld < _tapThreshold && !_chargeBuffered) LetGo();
    }

    private void StartCharge(bool buffered)
    {
        _charging = true;
        _chargeBuffered = buffered;
        _chargeHeld = 0f;
    }

    // The held host shakes as the charge builds, growing with it and quickening at full. Not inside the tap window, so a
    // quick drop doesn't flicker.
    private void Jiggle()
    {
        float charge = Mathf.InverseLerp(_tapThreshold, _fullChargeTime, _chargeHeld);
        bool shaking = _charging && _chargeHeld >= _tapThreshold;
        float amplitude = shaking ? Mathf.Lerp(_jiggleMinAmplitude, _jiggleMaxAmplitude, charge) : 0f;
        _tether.Jiggle(amplitude, charge >= 1f ? _jiggleFullFrequency : _jiggleFrequency, Time.time);
    }

    private void Throw()
    {
        _throwFrame = Time.frameCount;
        float fraction = ThrowFraction(_chargeHeld, _tapThreshold, _fullChargeTime, _minThrowFraction);
        _tether.Throw(AimDirection, _throwImpulse * fraction);
        _whip.BeginCrack(WhipChain.CrackSeconds(_tether.Length));
        LetGo(thrown: true);
    }

    private void StepTrail(float dt)
    {
        if (Time.time >= _trailEnds || _trailNode == null || !_trailNode.isActiveAndEnabled)
        {
            _whip = null;
            _trailNode = null;
            _phase = Phase.Ready;
            return;
        }
        // It gives out at its longest, or when a wall comes between: still fixed to a body thrown hard, it was drawn the
        // length of the building and through its walls.
        if (VelocityUtil.FlatDistance(_body.worldCenterOfMass, _trailNode.AnchorPoint) > _maxChainLength
            || !GrappleNode.InSight(_body.worldCenterOfMass, _trailNode, _body))
            _whip.LetTailGo();
        _whip.Step(_chainHand.position, _trailNode.AnchorPoint, _trailLength, null, dt);
    }

    // On what she can't move, pull isn't read at all: no crack, no grip.
    private void ReadPull(bool landing)
    {
        if (!_tether.CanPull) return;
        float now = Time.time;
        if (landing) _reading.Begin(_pull.IsPressed(), now);
        else _reading.Update(_pull.IsPressed(), now, _pull.WasPressedThisFrame());

        if (_reading.CrackNow)
        {
            // As long as the press takes to read, so the wave reaches the host as the yank goes.
            _whip.BeginCrack(_pullWindow);
            _catching = _tether.IsFanningOut;
        }
        if (_reading.YankNow) _tether.Yank(_yankImpulse, _yankMaxSpeed);
        if (_reading.StopReelNow) _tether.StopReel();
        if (_reading.SpinNow)
        {
            // The one double tap that pulls: round a corner a swing can only wait, and the press would seem to do nothing.
            if (_tether.Wraps.Count > 0)
            {
                DebugLog.Info($"{name}: the rope is caught on a corner, so the double tap hauls what it holds toward the corner first.", this);
                _tether.Yank(_yankImpulse, _yankMaxSpeed);
            }
            _tether.SpinHere();
        }
        if (_reading.Current == PullReading.Reading.Reel) _tether.ReelIn(_reelSpeed, Time.deltaTime);
        // Only a host already running out is held before the press is read: left alone, it would run on for the whole window.
        _tether.Gripped = _reading.Gripped || (_catching && _reading.Current == PullReading.Reading.Deciding);
    }

    // A node switched off or destroyed in flight has nothing to land on; once attached, the tether reports it.
    private bool TargetLost()
    {
        if (_phase != Phase.Flying || (_target != null && _target.isActiveAndEnabled)) return false;
        DebugLog.Info($"{name}: the whip's node went away in flight, so the whip comes back.", this);
        LetGo();
        return true;
    }

    // Checked before anything reads the host, in Update as well as at the physics step: a frame with no step since the
    // host was destroyed would otherwise yank or throw a body that's gone.
    private bool TetherLost()
    {
        if (!_tether.HostGone) return false;
        string what = _target != null ? _target.name : "node";   // ?. would skip Unity's destroyed-object check
        DebugLog.Info($"{name}: the hooked {what} is gone, so the chain lets go.", this);
        LetGo();
        return true;
    }

    // Let go while spinning, the host keeps its speed but turns onto her aim, and like a throw it may start behind her.
    private void LetGo(bool thrown = false)
    {
        _charging = false;
        Rigidbody host = null;
        bool sentOff = false;
        float length = 0f;
        if (_tether != null)
        {
            // A host gone since the last step has nothing to aim, send off or trail.
            host = _tether.HostGone ? null : _tether.Host;
            // Once more as it leaves: where she stood at the release is where a throw came from.
            if (host != null && _target != null) _target.NoteHeld(_body.position, Time.fixedTime);
            if (host != null) Disturbance.Stamp(host, _body.position, _throwId);
            bool parked = host != null && _tether.IsParked;
            if (parked && !thrown) _tether.AimRelease(AimDirection);
            sentOff = host != null && (thrown || parked);
            length = _tether.Length;
            _tether.Dispose();
            _tether = null;
        }
        // After the dispose, which gives back the parked spin's pairs: set before it, they'd read as already ignored and
        // be skipped, then given back. Taken now, at the detach, from whatever the host collides through.
        if (sentOff)
        {
            Footprint.SolidColliders(_body, PlayerColliders);
            Footprint.SolidColliders(host, HostColliders);
            _sentOff.Ignore(PlayerColliders, HostColliders, _throwPassThrough, Time.time);
        }

        if (thrown && host != null)
        {
            _trailNode = _target;
            _trailLength = length;
            _trailEnds = Time.time + TrailSeconds;
            _phase = Phase.Trailing;
        }
        else
        {
            _whip = null;
            _phase = Phase.Ready;
        }
        _target = null;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.6f, 0.1f);
        DrawCircle(transform.position, _maxChainLength);
        if (Application.isPlaying && _user != null) DrawCircle(_user.AimPoint, _snapRadius);
    }

    private static void DrawCircle(Vector3 centre, float radius)
    {
        const int segments = 48;
        for (int i = 0; i < segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments, b = (i + 1) * Mathf.PI * 2f / segments;
            Gizmos.DrawLine(centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius,
                            centre + new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b)) * radius);
        }
    }
}
