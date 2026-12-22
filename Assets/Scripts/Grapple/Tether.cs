using System;
using System.Collections.Generic;
using UnityEngine;
using static VelocityUtil;

/// <summary>
/// The rope between Ruby and a hooked node, solved as a velocity constraint once a physics step. It writes velocity
/// onto the host and never onto her: where the host can't follow, the walk limit it returns is what stops her.
///
/// Loose, the rope pays out as the ends separate, up to Max Chain Length, and never takes slack back. Held (Gripped),
/// it keeps its length and drags the host after her, yielding slowly only under a pull the host can't follow in a
/// step. The host is corrected toward her at no more than a servo cap that shrinks with its weight against hers, the
/// same share the walking push rule lets through, so a heavy host comes slowly and a fixed one not at all.
///
/// The correction has two parts. Keeping pace with her stays on the host, as momentum should. Closing the gap is taken
/// back off at the next step: left on, it would carry the host past the length and into her. Her walk limit counts the
/// gap the host closes this step, so the two don't both close it and leave the rope short.
///
/// The rope is measured along its pivots (RopeWraps). Wrapped, her walk limit runs along the first span and the host
/// is pulled toward the last pivot, so a crate dragged round a corner comes round it instead of through the wall.
///
/// Distances are flat: this is a top-down game, and a node on a tall post shouldn't shorten the rope.
/// </summary>
public sealed class Tether : IDisposable
{
    internal const float MaxCorrection = 20f;
    private const float YieldSpeed = 2.5f;
    // Kept between Ruby and the host's colliders at the rope's shortest.
    private const float Clearance = 0.1f;
    // How long a yank keeps hauling, so one step's contact with the floor can't eat it.
    private const float YankBite = 0.2f;
    // A yank stops hauling this near the rope's shortest, so it doesn't slam the host into her.
    private const float ParkMargin = 0.05f;
    // How fast someone held is hauled up onto a thing the chain goes over: up it at a pull's own pace, not snapped onto it.
    private const float HaulUpSpeed = 8f;
    // How near its side they are before the haul starts, so they come up against it first.
    private const float HaulReach = 0.1f;
    // Feet this little below or above a top count as clear of it: skirting boards and the floor itself aren't climbed.
    private const float FootRoom = 0.05f;
    // A swing let go is at rest once slower than this over the ground.
    private const float SettledSpeed = 0.3f;
    // A fan-out slower than this over the ground is done.
    private const float FanOutDoneSpeed = 0.5f;

    private static readonly List<Collider> Colliders = new();
    private static readonly Collider[] InTheWay = new Collider[32];

    private readonly Rigidbody _player;
    private readonly GrappleNode _node;
    private readonly Rigidbody _host;
    private readonly IGrabbable _grabbable;
    private bool _thrown;   // a throw or an aimed release sent the host, for Released
    private readonly bool _hasHost;
    private readonly CollisionDetectionMode _hostCollisionMode;
    private readonly float _maxChainLength;
    private readonly float _servoCap;
    private readonly RopeWraps _wraps;
    private readonly TetherSpin _spin;
    // The faster of the two close-in spin speeds, which sizes the parked cap.
    private readonly float _closeIn;
    private readonly HostContacts _contacts;
    private readonly PassThrough _passThrough = new();
    private readonly Collider[] _playerColliders;
    private readonly Collider[] _hostColliders;
    // A double tap's swing and spin: at the radius it's at, for as long as the hand holds.
    private bool _spinHere;
    // What is left of the shortest swing: until it has run, the rope is held for her even if the press is already over.
    private float _swingOwed;
    private bool _settling;
    // The charge's shake: how far it has the host off its own path now, how far round it is, and when it was last set.
    private Vector3 _jiggleOffset;
    private float _jigglePhase;
    private float _jiggleLast = float.NaN;
    private bool _disposed;
    // Last step's gap-closing velocity on the host, taken back off before this step's correction.
    private Vector3 _catchUpDirection;
    private float _catchUp;
    // The rope's path last step: what a pull starts from, so slack goes first.
    private float _path;
    private float _yankSpeed;
    private float _yankLeft;
    // The upward part of the yank's haul along the rope: all the lift KeepDown lets a host keep, and only in a bite.
    private float _yankLift;
    // How far up someone being hauled over a thing still has to come.
    private float _rise;
    private bool _warnedCrowd, _warnedNoBody;
    private bool _stopApproach;

    public float Length { get; private set; }
    /// <summary>The shortest the rope gets: Min Chain Length, or the length that keeps the host's colliders clear of
    /// hers, whichever is longer.</summary>
    public float MinLength { get; }
    /// <summary>Her hand is on the chain: the rope keeps its length instead of paying out.</summary>
    public bool Gripped { get; set; }
    /// <summary>The node or its host was destroyed or switched off; the tether no longer acts on it. Read live, so a
    /// frame with no physics step since the host went still knows.</summary>
    public bool HostGone =>
        _node == null || !_node.isActiveAndEnabled || (_hasHost && (_host == null || !_host.gameObject.activeInHierarchy));
    /// <summary>The share of her outward walk the host lets through by being dragged (0 for static world).</summary>
    public float DragFraction { get; }
    /// <summary>The body the rope holds; null on static world.</summary>
    public Rigidbody Host => _host;
    /// <summary>Where the rope is caught, nearest her first.</summary>
    public IReadOnlyList<Vector3> Wraps => _wraps.Points;
    /// <summary>She can move the host by pulling: false for static world and anything as heavy as her.</summary>
    public bool CanPull => DragFraction > 0f;
    // The rope's length with its slack taken in.
    private float Taut => Mathf.Min(Length, _path);
    /// <summary>Spinning round her: she is the pivot and walks freely, carrying it.</summary>
    public bool IsParked { get; private set; }
    /// <summary>A spin the hand let go of, running out, braked by her grip.</summary>
    public bool IsFanningOut { get; private set; }
    /// <summary>The reticle, which a spin starts toward. The grapple sets it before each solve.</summary>
    public Vector3 AimPoint { private get; set; }
    private bool FullyReeled => Length <= MinLength + 0.001f;

    public static float MinLengthFor(float minChainLength, float playerReach, float hostReach) =>
        Mathf.Max(minChainLength, playerReach + hostReach + Clearance);

    public static float LaunchLength(float distance, float minLength, float maxChainLength) =>
        Mathf.Clamp(distance, minLength, maxChainLength);

    /// <summary>Hooks `node` with a rope of `length`, clamped to the host's min length and Max Chain Length.</summary>
    public Tether(Rigidbody player, GrappleNode node, float length, float minChainLength, float maxChainLength,
                  SpinTuning spin)
    {
        _player = player;
        _node = node;
        _maxChainLength = maxChainLength;
        _host = node.IsStaticWorld ? null : node.Host;
        _hasHost = _host != null;

        if (_hasHost)
        {
            // Weighed whole: a downed or dead enemy's capsule carries a sliver of their weight while their bones carry
            // the rest, and the grab that hangs them back on it comes after this.
            DragFraction = PushLimit.Share(Weight.MassOf(_host), player.mass);
            // A host hauled at the servo cap would tunnel through thin walls under discrete detection.
            _hostCollisionMode = _host.collisionDetectionMode;
            _host.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            // Told first, so the host takes the shape it will be held in before it is measured: a corpse at rest has only
            // trigger colliders, and a ragdolled enemy's capsule is off until the grab hangs them on it.
            _grabbable = node.Grabbable;
            _grabbable?.Grabbed();

            Footprint.SolidColliders(player, Colliders);
            _playerColliders = Colliders.ToArray();
            float playerReach = Footprint.Reach(Colliders, player.worldCenterOfMass);
            Footprint.SolidColliders(_host, Colliders);
            _hostColliders = Colliders.ToArray();
            float hostReach = Footprint.Reach(Colliders, node.AnchorPoint);
            MinLength = MinLengthFor(minChainLength, playerReach, hostReach);

            _contacts = _host.gameObject.AddComponent<HostContacts>();
            _contacts.IgnoreBody(player);
        }
        else MinLength = minChainLength;

        _spin = new TetherSpin(spin);
        _closeIn = Mathf.Max(spin.SpinSpeed, spin.SpinSpeedHeld);

        _servoCap = MaxCorrection * Mathf.Sqrt(DragFraction);
        _wraps = new RopeWraps(player, node);
        _path = Flat(node.AnchorPoint - player.worldCenterOfMass).magnitude;
        Length = LaunchLength(length, MinLength, maxChainLength);
        node.IsOccupied = true;
    }

    /// <summary>One physics step: pays out, corrects the host, and returns the limit on her walk for the step
    /// (`default`, which limits nothing, once the host is gone).</summary>
    public WalkLimit Solve(float dt)
    {
        if (HostGone) return default;
        if (_hasHost) KeepDown();

        Vector3 from = _player.worldCenterOfMass, anchor = _node.AnchorPoint;
        // A spun or fanning host's rope passes through anything that moves: the host is what should hit them.
        _wraps.Update(from, anchor, IsParked || IsFanningOut);
        bool wrapped = _wraps.Points.Count > 0;
        Vector3 firstPivot = wrapped ? _wraps.Points[0] : anchor;
        Vector3 outward = Flat(from - firstPivot);
        // Standing on the pivot, no direction is away from it, so this step limits nothing; the host is still solved.
        bool onPivot = outward.sqrMagnitude < 1e-8f;
        if (onPivot) DebugLog.Info("Tether: she stands on the rope's pivot, so this step leaves her walk alone.");
        else outward.Normalize();

        float path = _wraps.PathLength(from, anchor);
        _path = path;

        bool wasParked = IsParked;
        // Taken once, whatever this step does; a spin let go fans out instead of stopping.
        bool stop = _stopApproach && !wasParked;
        _stopApproach = false;
        bool held = Gripped || _swingOwed > 0f;
        _swingOwed -= dt;
        // Let go mid-swing, the host stops where it is, parked or waiting on a caught rope.
        if (held) _settling = false;
        else if (_spinHere && _spin.IsSwing)
        {
            _settling = true;
            _yankLeft = 0f;
        }
        if (!held) _spinHere = false;
        bool runningOut = !held && path > Length && Length < _maxChainLength;

        // A caught rope never parks. Fully reeled and held counts as held in however wide the host swings, or a
        // swinging host reeled in orbits out there faster than the plain cap can pull it tighter, and never parks.
        float parkedCap = TetherSpin.ParkedCap(_closeIn, MinLength, dt);
        bool parkable = _hasHost && CanPull && held && !wrapped && (FullyReeled || _spinHere);
        PayOut(path, dt, held, parkable ? parkedCap : _servoCap);
        bool heldIn = parkable && (FullyReeled || path - Length <= parkedCap * dt);
        IsParked = _hasHost && _spin.Park(held, heldIn, _spinHere, dt, from, anchor, AimPoint, _host.linearVelocity);
        if (wasParked && !IsParked && !held && !_settling) IsFanningOut = true;
        else if (held || wrapped || _settling) IsFanningOut = false;   // caught on a corner, the corner takes the run
        if (IsParked != wasParked)
        {
            if (IsParked) _passThrough.Ignore(_playerColliders, _hostColliders, 0f, 0f);
            else _passThrough.Clear();
        }

        if (IsParked)
        {
            ParkedStep(from, anchor, parkedCap, dt);
            return default;   // she carries the spinning host wherever she walks
        }

        float hostCloses = 0f;
        if (_hasHost)
        {
            TakeBackCatchUp();
            // Wrapped, the host's span ends at a pivot that doesn't move, so it closes against that, not her.
            Vector3 lastPivot = wrapped ? _wraps.Points[_wraps.Points.Count - 1] : from;
            Vector3 pivotVelocity = wrapped ? Vector3.zero : _player.linearVelocity;
            Vector3 towardPivot = Flat(lastPivot - anchor).normalized;
            if (stop) StopApproach(towardPivot);
            if (_settling) Settle(dt);
            if (path > Length)
                hostCloses = PullHost(towardPivot, path - Length, pivotVelocity, dt);
            bool hauledUp = (path > Length || _yankLeft > 0f) && HaulOver(towardPivot);
            if (_yankLeft > 0f) YankStep(lastPivot - anchor, pivotVelocity, path, hauledUp ? 0f : dt);
            // After the yank, whose own pull up the rope would carry them past the top.
            if (hauledUp) RiseOver(dt);
            if (IsFanningOut) BrakeFanOut(-towardPivot, runningOut, dt);
        }

        if (onPivot) return default;
        float limit = held ? Length : _maxChainLength;
        return new WalkLimit(outward, (limit - path) / dt + hostCloses, DragFraction);
    }

    // Nothing on the chain rises off the floor by itself. At spin speed a hit on a low crate, a table or a corner kicks
    // the host upward, and kept, the kick carried it over the walls and past the floor's edge, where it fell for good.
    // Falling is left alone. A yank's bite keeps the lift it asked for along the rope, so a host below her still comes
    // up it: taken off each step, the yank's top-up along the rope put back only a sliver of it.
    private void KeepDown()
    {
        float allowed = _yankLeft > 0f ? _yankLift : 0f;
        Vector3 velocity = _host.linearVelocity;
        if (velocity.y > allowed) _host.linearVelocity = new Vector3(velocity.x, allowed, velocity.z);
    }

    // Someone pulled up against a counter comes over it, as the chain does: their feet are raised to its top and the pull
    // takes them across. Left to the pull alone they jammed against its side with the chain lying over it. Things jam
    // there still, being too stiff to come over, and whatever the chain goes through is shoved aside, not climbed.
    private bool HaulOver(Vector3 towardPivot)
    {
        if (_grabbable == null || towardPivot == Vector3.zero) return false;
        if (!Standing(out Bounds body))
        {
            if (!_warnedNoBody)
                Debug.LogWarning($"Tether: {_host.name} has nothing solid of their own (no enabled collider on their Rigidbody), so they can't be hauled over a counter and will jam against it.", _host);
            _warnedNoBody = true;
            return false;
        }

        float across = Mathf.Max(body.extents.x, body.extents.z);
        // Their own width less a little, so sliding along a counter's end isn't coming up against it.
        Vector3 half = new(across * 0.9f, body.extents.y - FootRoom, (across + HaulReach) * 0.5f);
        Vector3 centre = body.center + towardPivot * half.z + Vector3.up * FootRoom;
        int count = Physics.OverlapBoxNonAlloc(centre, half, InTheWay, Quaternion.LookRotation(towardPivot),
                                               Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (count == InTheWay.Length && !_warnedCrowd)
        {
            _warnedCrowd = true;
            Debug.LogWarning($"Tether: {count} or more colliders lie against {_host.name}, so they may jam against a counter they should come over.", _host);
        }

        float herHeight = _player.worldCenterOfMass.y, top = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            Collider thing = InTheWay[i];
            if (thing.attachedRigidbody == _player || ChainStops.LetsThrough(thing)) continue;
            if (!ChainStops.GoesOver(thing, herHeight)) return false;   // nothing to gain by going up it
            top = Mathf.Max(top, thing.bounds.max.y);
        }
        _rise = top + FootRoom - body.min.y;
        return _rise > 0f;
    }

    private void RiseOver(float dt)
    {
        Vector3 velocity = _host.linearVelocity;
        velocity.y = Mathf.Min(HaulUpSpeed, _rise / dt);   // KeepDown takes it off again next step
        _host.linearVelocity = velocity;
    }

    // The host's own solid shape, not the limbs hanging from it.
    private bool Standing(out Bounds body)
    {
        body = default;
        bool found = false;
        foreach (Collider collider in _hostColliders)
        {
            if (collider == null || !collider.enabled || collider.attachedRigidbody != _host) continue;
            if (found) body.Encapsulate(collider.bounds);
            else body = collider.bounds;
            found = true;
        }
        return found;
    }

    // Only what the host still carries in that direction: one stopped by a wall isn't pushed back off it.
    private void TakeBackCatchUp()
    {
        if (_catchUp <= 0f) return;
        float still = Mathf.Clamp(Vector3.Dot(_host.linearVelocity, _catchUpDirection), 0f, _catchUp);
        _host.linearVelocity -= _catchUpDirection * still;
        _catchUp = 0f;
    }

    // Drives the host along its span toward the pivot (her, unwrapped): first to keep pace with the pivot, then to close
    // `gap` at no more than the servo cap. Returns the speed at which it closes the gap this step.
    private float PullHost(Vector3 towardHer, float gap, Vector3 pivotVelocity, float dt)
    {
        _host.WakeUp();
        float closing = Vector3.Dot(Flat(_host.linearVelocity - pivotVelocity), towardHer);
        float keepPace = Mathf.Max(0f, -closing);
        float target = Mathf.Min(gap / dt, _servoCap);
        float catchUp = Mathf.Max(0f, target - Mathf.Max(closing, 0f));
        _host.linearVelocity += towardHer * (keepPace + catchUp);
        _catchUp = catchUp;
        _catchUpDirection = towardHer;
        return target;
    }

    /// <summary>Shortens the rope by `speed` (no faster than the host can be hauled) over `seconds`, from taut. Does
    /// nothing when she can't pull it.</summary>
    public void ReelIn(float speed, float seconds)
    {
        if (!CanPull) return;
        Length = Mathf.Max(MinLength, Taut - Mathf.Min(speed, _servoCap) * seconds);
    }

    /// <summary>Hauls the host toward her for a short bite at `impulse` over its mass, no faster than `maxSpeed`. Takes
    /// in the slack first, so a yank isn't spent on it. Does nothing when she can't pull it.</summary>
    public void Yank(float impulse, float maxSpeed)
    {
        if (!CanPull || HostGone) return;
        _settling = false;
        Length = Mathf.Max(MinLength, Taut);
        _yankSpeed = Mathf.Min(impulse / _host.mass, maxSpeed);
        _yankLeft = YankBite;
        _yankLift = 0f;
        _host.WakeUp();
    }

    /// <summary>Next step, takes off the host's approach toward her, measured against the ground, so a reel let go
    /// leaves the host where it is instead of coasting into her.</summary>
    public void StopReel()
    {
        if (CanPull) _stopApproach = true;
    }

    private void StopApproach(Vector3 towardPivot)
    {
        _yankLeft = 0f;
        float closing = Vector3.Dot(Flat(_host.linearVelocity), towardPivot);
        if (closing > 0f) _host.linearVelocity -= towardPivot * closing;
    }

    // Along the rope's own line, not flattened, so a host below her comes up the rope rather than into the floor. `dt` is
    // how much of the bite the step uses up: none while they're hauled up onto something, or it ran out at the top.
    private void YankStep(Vector3 alongRope, Vector3 pivotVelocity, float path, float dt)
    {
        _yankLeft -= dt;
        if (path <= MinLength + ParkMargin || alongRope.sqrMagnitude < 1e-8f)
        {
            _yankLeft = 0f;
            return;
        }
        Vector3 inward = alongRope.normalized;
        _yankLift = Mathf.Max(0f, inward.y) * _yankSpeed;
        float coming = Vector3.Dot(_host.linearVelocity - pivotVelocity, inward);
        if (coming < _yankSpeed) _host.linearVelocity += inward * (_yankSpeed - coming);
    }

    /// <summary>A double tap: swings the host round at the radius it's at, at once and without reeling in, for as long as
    /// the hand holds and never for less than the shortest swing. Held on, it winds up into a spin. Slack is taken up first.
    /// A rope caught on a corner waits, held, and swings once it comes clear. Does nothing when she can't pull it.</summary>
    public void SpinHere()
    {
        if (!CanPull) return;
        if (_wraps.Points.Count > 0) DebugLog.Info("Tether: the rope is caught on a corner, so the swing waits until it comes clear.");
        Length = Mathf.Max(MinLength, Taut);
        _spinHere = true;
        _swingOwed = TetherSpin.ShortestSwing;
        _spin.BeginSwing();
    }

    // A swing let go: eased to rest over the ground, not against her, so it stays where it was put while she walks on.
    private void Settle(float dt)
    {
        Vector3 ground = Flat(_host.linearVelocity);
        _host.linearVelocity -= ground * TetherSpin.SettleShare(dt);
        if (ground.magnitude < SettledSpeed) _settling = false;
    }

    /// <summary>Sends the host along `aimDirection` (flattened). Its flat velocity is replaced, not added to, so a spinning
    /// host leaves on the aim instead of curving off. The speed is split by mass, light things flying faster; her own
    /// velocity is untouched.</summary>
    public void Throw(Vector3 aimDirection, float impulse)
    {
        if (!_hasHost)
        {
            Debug.LogError("Tether.Throw on static world: there is nothing to throw.");
            return;
        }
        if (HostGone) return;   // the grapple lets go of a host that's gone
        _catchUp = 0f;          // replaced with the throw, so nothing is left to take back
        _thrown = true;
        float invPlayer = 1f / _player.mass, invHost = 1f / _host.mass;
        _host.WakeUp();
        VelocityUtil.SetFlatVelocity(_host, Flat(aimDirection).normalized * (impulse * invHost / (invPlayer + invHost)));
    }

    /// <summary>Letting go of a spin: the host keeps its flat speed but turns onto `aimDirection`, so a release goes
    /// where she points instead of off along the swing.</summary>
    public void AimRelease(Vector3 aimDirection)
    {
        if (!_hasHost)
        {
            Debug.LogError("Tether.AimRelease on static world: there is nothing to send.");
            return;
        }
        if (HostGone) return;   // the grapple lets go of a host that's gone
        _catchUp = 0f;          // its speed is turned onto the aim, so nothing is left to take back
        _thrown = true;
        float speed = Flat(_host.linearVelocity).magnitude;
        VelocityUtil.SetFlatVelocity(_host, Flat(aimDirection).normalized * speed);
    }

    /// <summary>
    /// Shakes the host across the rope, `amplitude` metres at `frequency` shakes a second, `now` the time; an amplitude
    /// of 0 settles it back onto its own path. It moves the body's position by the change in offset, never its velocity,
    /// because the parked spin resets sideways speed every step. Static world has nothing to shake.
    /// </summary>
    public void Jiggle(float amplitude, float frequency, float now)
    {
        if (!_hasHost || HostGone) return;
        Vector3 side = Vector3.Cross(Flat(_node.AnchorPoint - _player.worldCenterOfMass), Vector3.up);
        if (amplitude <= 0f || side.sqrMagnitude < 1e-8f)
        {
            // Only a shake to undo touches the body: a position write resets its interpolation, and done every step of
            // holding it, the host would stutter against the camera.
            if (_jiggleOffset != Vector3.zero) _host.position -= _jiggleOffset;
            _jiggleOffset = Vector3.zero;
            _jigglePhase = 0f;
            _jiggleLast = float.NaN;
            return;
        }

        // Round by the time since the last shake, so quickening at full charge doesn't jump the phase.
        if (!float.IsNaN(_jiggleLast)) _jigglePhase += 2f * Mathf.PI * frequency * (now - _jiggleLast);
        _jiggleLast = now;
        Vector3 offset = side.normalized * (amplitude * Mathf.Sin(_jigglePhase));
        _host.position += offset - _jiggleOffset;
        _jiggleOffset = offset;
    }

    // The rope is a rod while parked, both ways: it holds the host at the rope's length while she walks, then the spin
    // sets its sideways speed round her. Measured against her, since she is the pivot.
    private void ParkedStep(Vector3 from, Vector3 anchor, float cap, float dt)
    {
        _catchUp = 0f;
        _yankLeft = 0f;
        Vector3 offset = Flat(anchor - from);
        float radius = offset.magnitude;
        if (radius < 1e-4f) return;
        Vector3 outward = offset / radius;

        _host.WakeUp();
        Vector3 relative = _host.linearVelocity - _player.linearVelocity;
        float radial = Vector3.Dot(relative, outward);
        float wanted = Mathf.Clamp((Length - radius) / dt, -cap, cap);
        _host.linearVelocity += outward * (wanted - radial);

        SpinTuning tuning = _spin.Tuning;
        float full = _spinHere
            ? TetherSpin.SpinSpeedAt(radius, MinLength, _maxChainLength, tuning.SpinSpeed, tuning.SpinSpeedFar)
            : tuning.SpinSpeedHeld;
        _host.linearVelocity += _spin.Step(outward, relative, _contacts.TakeWall(), full, radius, dt);
    }

    // Let go of a spin, the chain runs out through her hand and her grip brakes it along the rope, so the host slows by
    // grip over its mass and curves round her as it fans out. Only while rope runs out, and only up to the host's own
    // run away from her, so it stops the run without hauling the host back. Measured against the ground: against her,
    // walking away after letting go read as the host running out, and the brake towed it behind her forever.
    private void BrakeFanOut(Vector3 awayFromPivot, bool runningOut, float dt)
    {
        Vector3 ground = Flat(_host.linearVelocity);
        if (Length >= _maxChainLength || ground.magnitude < FanOutDoneSpeed)
        {
            IsFanningOut = false;
            return;
        }
        if (!runningOut) return;   // slack: the host coasts inside the rope

        float runOut = Vector3.Dot(ground, awayFromPivot);
        if (runOut <= 0f) return;
        float slow = Mathf.Min(_spin.Tuning.ReleaseGrip / _host.mass * dt, runOut);
        _host.linearVelocity -= awayFromPivot * slow;
    }

    // Loose rope follows the ends apart. Held rope gives only to a pull `cap` couldn't absorb this step, and then
    // slowly, so a hard yank on a heavy host slips instead of standing like a rod, and a spin's own small outward drift
    // never creeps the rope longer.
    private void PayOut(float distance, float dt, bool held, float cap)
    {
        if (distance <= Length || Length >= _maxChainLength) return;
        if (!held)
            Length = Mathf.Min(distance, _maxChainLength);
        else if (distance - Length > cap * dt)
            Length = Mathf.Min(distance, Length + YieldSpeed * dt, _maxChainLength);
    }

    /// <summary>Frees the node and gives the host back its collision detection and the speed it carried before this
    /// step's catch-up, which left on would carry a host let go mid-drag on into her. Safe to call twice, and after the
    /// host is destroyed.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_node != null) _node.IsOccupied = false;
        if (_host != null)
        {
            TakeBackCatchUp();
            _host.collisionDetectionMode = _hostCollisionMode;
        }
        _passThrough.Clear();
        // Destroy waits for the frame's end, which edit mode never reaches, and refuses to run there.
        if (_contacts != null)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(_contacts);
            else UnityEngine.Object.DestroyImmediate(_contacts);
        }
        // Last, after any throw or aimed release has set the velocity. Told whenever it still exists, even when only the
        // node went away, or it would stay held for good; a destroyed one has no one left to tell.
        if (_grabbable is UnityEngine.Object alive && alive != null) _grabbable.Released(_thrown);
    }
}
