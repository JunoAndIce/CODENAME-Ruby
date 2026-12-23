using UnityEngine;

/// <summary>
/// Plays a character's animations from what its IAnimatedCharacter reports. It sits on the model,
/// beside the Animator, and finds the character above it. It writes parameters, and turns the
/// model and its spine and gun arm; the clips and states come from the character's
/// CharacterAnimationSet, built into its controller.
///
/// The model's facing is its own. The body turns at once, as the game wants, and the model's legs
/// follow: standing, the upper body twists toward the target up to Twist Limit, past which it drags
/// the legs along, and then the feet step round; moving, the legs swing to the aim at Turn Speed. A
/// shot snaps the upper body and gun arm onto the target for the frame it fires (SnapToTarget).
/// </summary>
// After the game's own scripts each frame: PlayerController turns Ruby's body in its Update, and
// placing the model first let that turn carry the model a frame's worth off, then snap it back,
// a twitch that grew with the speed of the mouse.
[DefaultExecutionOrder(100)]
[RequireComponent(typeof(Animator))]
public class CharacterAnimator : MonoBehaviour
{
    // The names the controller builder writes and this reads, kept in one place so they can't drift.
    public const string MoveXParameter = "MoveX";
    public const string MoveZParameter = "MoveZ";
    public const string TurnParameter = "Turn";
    public const string StanceParameter = "Stance";
    public const string WeaponParameter = "Weapon";
    public const string GripLayer = "Grip";
    public const string BeatParameter = "Beat";
    public const string BeatTimeParameter = "BeatTime";
    // Notice, Lose and Stand Down plant the feet, so they cover the whole body; the Draw plays over moving legs.
    public const string BeatLayer = "Beat";
    public const string BeatUpperLayer = "Beat Upper";
    // Which get-up clip plays (0 based), and how far through it is. The count of them is the default value of its own
    // parameter, so this needn't hold the set to know how many the controller was built with.
    public const string GetUpVariantParameter = "GetUpVariant";
    public const string GetUpVariantsParameter = "GetUpVariants";
    public const string GetUpTimeParameter = "GetUpTime";

    /// <summary>A get-up state's name in the controller: its clip numbered from 1 among the built clips, and whether it plays mirrored.</summary>
    public static string GetUpStateName(int clip, bool mirrored) => $"Get Up {clip + 1}{(mirrored ? " Mirrored" : "")}";

    /// <summary>A beat's state name in the controller, the same on whichever beat layer holds it.</summary>
    public static string BeatStateName(AnimBeat beat) => beat switch
    {
        AnimBeat.Draw => "Draw",
        AnimBeat.Notice => "Notice",
        AnimBeat.Lose => "Lose",
        AnimBeat.StandDown => "Stand Down",
        AnimBeat.Confused => "Confused",
        _ => null,
    };

    /// <summary>The layer a beat's state is built on.</summary>
    public static string BeatLayerName(AnimBeat beat) => beat == AnimBeat.Draw ? BeatUpperLayer : BeatLayer;

    // A floor for the speed the blend divides by, so a character standing still reads as still.
    private const float MinMoveSpeed = 0.01f;
    // How long the grip takes to close or open, in seconds.
    private const float GripBlendTime = 0.15f;
    // A turn on the spot ends this close to the target, in degrees: an exact match would never settle.
    private const float SettleAngle = 5f;
    // The time constant the gun arm eases with, in seconds, so starting to aim swings it up.
    private const float ArmBlendTime = 0.1f;
    // The time constant the head and chest ease with, in seconds.
    private const float LookBlendTime = 0.1f;
    // The time constant the gun goes between at ease and ready with, in seconds: slower than aiming, as nobody is in a hurry.
    private const float CarryBlendTime = 0.2f;
    // How much of the arm's length the aimed hand reaches, keeping the elbow slightly bent.
    private const float ArmReachShare = 0.95f;
    // Nearer than this, the heading holds. Close to the character, a small move of the target is a
    // big turn (10 cm at half a metre is about 11 degrees), and set the chest twisting, the feet
    // stepping and the arm sweeping at every slight move of the mouse.
    private const float MinAimDistance = 1.5f;
    // The heading eases over this long, in seconds. The camera leans toward the cursor, so the point
    // under it keeps drifting a moment after the mouse stops, and the pose would twitch with it.
    private const float HeadingBlendTime = 0.08f;
    // How far ahead the head and chest look along the heading: far enough to read as level.
    private const float LookDistance = 10f;
    // Head height to look from when the model has no head bone, in metres above its feet.
    private const float FallbackEyeHeight = 1.6f;
    // Past this far round, a turn goes the gun hand's way, so the arm leads the turn instead of
    // being dragged across the chest.
    private const float TurnAroundAngle = 150f;
    // Get-ups within this many degrees of the best fit for a fallen body are picked between at random, so officers who
    // land alike don't all rise in one motion, while a clip that starts clearly wrong (from the back, lying face down)
    // never plays.
    private const float MatchSlack = 15f;
    // How long the last get-up's landed spine and facing stay drawn on a selected character.
    private const float GetUpGizmoTime = 2f;

    private static readonly int MoveXId = Animator.StringToHash(MoveXParameter);
    private static readonly int BeatId = Animator.StringToHash(BeatParameter);
    private static readonly int BeatTimeId = Animator.StringToHash(BeatTimeParameter);
    private static readonly int MoveZId = Animator.StringToHash(MoveZParameter);
    private static readonly int TurnId = Animator.StringToHash(TurnParameter);
    private static readonly int StanceId = Animator.StringToHash(StanceParameter);
    private static readonly int GetUpVariantId = Animator.StringToHash(GetUpVariantParameter);
    private static readonly int GetUpTimeId = Animator.StringToHash(GetUpTimeParameter);
    private static readonly int WeaponId = Animator.StringToHash(WeaponParameter);

    [Tooltip("Smoothing on the blend parameters, in seconds. Stops a sharp change of direction snapping between clips.")]
    [SerializeField, Min(0f)] private float _damping = 0.1f;

    [Header("Turning")]
    [Tooltip("How far the upper body twists toward the target, in degrees, before the feet step round. 0 keeps the legs with the body.")]
    [SerializeField, Range(0f, 180f)] private float _twistLimit = 70f;
    [Tooltip("How fast the legs turn to catch up, in degrees per second.")]
    [SerializeField, Min(0f)] private float _turnSpeed = 360f;
    [Tooltip("How much of the twist the chest takes.")]
    [SerializeField, Range(0f, 1f)] private float _bodyLookWeight = 0.8f;
    [SerializeField, Range(0f, 1f)] private float _headLookWeight = 1f;

    [Header("Gun arm")]
    [Tooltip("The hand that holds the gun: right for officers, left for Ruby.")]
    [SerializeField] private AvatarIKGoal _gunHand = AvatarIKGoal.RightHand;
    [Tooltip("How fully the gun arm reaches out toward the target while aiming. 0 leaves it to the animation.")]
    [SerializeField, Range(0f, 1f)] private float _aimArmWeight = 1f;

    [Header("Getting up")]
    [Tooltip("The animation set this character's controller was built from. A fallen body is matched to the get-up whose start fits how it lies, from the starts the set's Build Controller baked; without it every get-up is a random clip, with a warning.")]
    [SerializeField] private CharacterAnimationSet _animationSet;

    private Animator _animator;
    private IAnimatedCharacter _character;
    private int _gripLayer = -1;
    private int _beatLayer = -1;
    private int _beatUpperLayer = -1;
    private int _ikFrame = -1;    // the frame the IK easing last advanced: the Beat layer's pass reapplies, it doesn't ease twice
    private int _getUpVariants;   // get-up clips the controller was built with: 0 for none, or a controller built before them
    private AnimStance _lastStance;
#if RUBY_DEBUG_LOGS
    private AnimBeat _lastBeat;   // the beat seen last frame, to say once per beat when its slot is empty
#endif

    private bool _facing;      // the model's facing is its own (standing, aiming or running)
    private float _lowerYaw;   // the model's world yaw: where its legs point
    private bool _turning;     // stepping round on the spot
    private bool _hasTarget;
    private Vector3 _target;
    // Where the character aims, as a level heading, never a point: a point on the floor near her
    // pitched Ruby's head and spine down into her own body, and dragged the gun arm with them.
    private float _aimYaw;
    private bool _aiming;
    private bool _snapNow;     // asked to snap onto the target; taken up at the start of the next Update
    private bool _snapping;    // snapping this frame, through to the IK pass

    private Transform _head;
    private float _lookWeight;
    private float _lookYaw;      // where the head and chest look: eased as an angle, like the arm

    private Transform _gunShoulder;
    private float _armReach;
    private float _handWeight;
    private float _aimBlend;     // 0 carries the gun as its poses say, 1 reaches it along the aim
    private float _easeBlend;    // 0 carries it ready, 1 at ease
    private Transform _gunHandBone;
    private float _wristWeight;  // how fully the wrist is turned to point the barrel
    private Quaternion _barrel = Quaternion.identity;   // where the barrel should point, in the world
    private bool _warnedNoPalm;
    private float _armYaw;       // where the aimed arm points: eased as an angle, round the shoulder

    // Getting up. The variant matched to the body as it lay, waiting for the GettingUp edge (-1: none), and the fallen
    // pose the bones ease out of: every humanoid bone, parents first, captured in world space when the match was made.
    private int _pendingGetUp = -1;
    private bool _warnedGetUp;
    private HumanPoseHandler _poseHandler;
    private Transform[] _blendBones;
    private Quaternion[] _fallenRotations;
    private Quaternion[] _animatedRotations;
    private Transform _hips;
    private Vector3 _fallenHips;
    private bool _blending;
    private float _blendStart;
    private Vector3 _landedHips;     // for the gizmo: the landed spine and the facing it was placed to
    private Vector3 _landedHead;
    private Vector3 _placedAt;
    private Quaternion _placedFacing;
    private float _placedTime = float.NegativeInfinity;

    private void Awake()
    {
        _animator = GetComponent<Animator>();
        _character = GetComponentInParent<IAnimatedCharacter>();
        if (_animator == null || _character == null)
        {
            Debug.LogError($"{name}: CharacterAnimator needs {(_animator == null ? "an Animator on this object" : "an IAnimatedCharacter (a PlayerController or EnemyController) on this object or above it")}. It won't animate.", this);
            enabled = false;
            return;
        }
        // A set with no grip builds no grip layer; then there's nothing to close.
        _gripLayer = _animator.GetLayerIndex(GripLayer);
        // A set with no beat clips (or a controller built before beats) has no beat layers: every beat then holds
        // the stance, which the beat says when it starts (UpdateBeat).
        _beatLayer = _animator.GetLayerIndex(BeatLayer);
        _beatUpperLayer = _animator.GetLayerIndex(BeatUpperLayer);
        // None built (no clips, or a controller from before get-up variants): getting up holds the stance, or plays the
        // old controller's single state, and the variant and time parameters, which it lacks, are never written.
        foreach (AnimatorControllerParameter parameter in _animator.parameters)
            if (parameter.name == GetUpVariantsParameter) _getUpVariants = parameter.defaultInt;
    }

    // Start, not Awake: the Animator resolves its Avatar's bones in its own Awake.
    private void Start()
    {
        if (!_animator.isHuman)
        {
            Debug.LogWarning($"{name}: its model isn't Humanoid, so its head, chest and gun arm follow the clips alone and a held gun points wherever they swing it.", this);
            return;
        }
        _head = _animator.GetBoneTransform(HumanBodyBones.Head);
        FindBlendBones();
        bool left = _gunHand == AvatarIKGoal.LeftHand;
        Transform upper = _animator.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
        Transform lower = _animator.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
        Transform hand = _animator.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
        if (upper == null || lower == null || hand == null)
        {
            Debug.LogWarning($"{name}: its model has no {(upper == null ? "upper arm" : lower == null ? "lower arm" : "hand")} bone on its gun side, so the gun arm follows the clips alone and a held gun points wherever they swing it.", this);
            return;
        }

        _gunShoulder = upper;
        _gunHandBone = hand;
        _armReach = (Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, hand.position)) * ArmReachShare;
    }

    private void OnValidate()
    {
        if (_gunHand != AvatarIKGoal.LeftHand && _gunHand != AvatarIKGoal.RightHand) _gunHand = AvatarIKGoal.RightHand;
    }

    /// <summary>
    /// Puts the aim, head, chest and gun arm exactly on the target this frame, rather than letting
    /// them swing there, and drags the legs round as far as Twist Limit needs. A shot calls it in
    /// Update and fires from the muzzle in LateUpdate, once this frame's pose is on, so the bullet
    /// leaves the barrel along the line to the target however fast the aim moved.
    /// </summary>
    public void SnapToTarget() => _snapNow = true;

    private void Update()
    {
        _snapping = _snapNow;
        _snapNow = false;

        AnimStance stance = _character.Stance;
        // Frozen holds the pose the body tumbles in. Speed, never enabled: Ruby's ragdoll switches her
        // Animator off and back on by itself, and the two must not fight.
        _animator.speed = stance == AnimStance.Frozen ? 0f : 1f;
        UpdateGetUp(stance);
        _animator.SetInteger(StanceId, (int)stance);
        _animator.SetInteger(WeaponId, (int)_character.Weapon);

        // The grip closes the gun hand only while there's a gun in it.
        if (_gripLayer >= 0)
        {
            float grip = _character.Weapon == WeaponHold.None ? 0f : 1f;
            _animator.SetLayerWeight(_gripLayer, Mathf.MoveTowards(_animator.GetLayerWeight(_gripLayer), grip, Time.deltaTime / GripBlendTime));
        }

        UpdateBeat();

        _hasTarget = _character.TryFindTarget(out _target);
        UpdateAimHeading();
        UpdateFacing(stance);

        Vector3 velocity = _character.Body.linearVelocity;
        velocity.y = 0f;
        // In this transform's frame, not the body's: the model can face elsewhere than the body,
        // as its legs lag in a turn, and the blend has to read movement relative to the legs.
        Vector3 local = transform.InverseTransformDirection(velocity) / Mathf.Max(_character.MoveSpeed, MinMoveSpeed);
        // Pushed while standing (speed 0), it reads as full, never past it.
        local = Vector3.ClampMagnitude(local, 1f);

        _animator.SetFloat(MoveXId, local.x, _damping, Time.deltaTime);
        _animator.SetFloat(MoveZId, local.z, _damping, Time.deltaTime);
    }

    // Each time it starts getting up, the get-up matched to how the body lay (TryPlaceGetUp), or, when there was no
    // match, one at random: picked before the stance is written, so the transition the stance opens is the picked
    // clip's. A knockdown mid-rise goes through Frozen, so the next rise picks again. While it rises the clip is scrubbed
    // by the game's progress, so a 1.5 s clip and a 1.2 s one both end as Get Up Time does and the body moves off.
    private void UpdateGetUp(AnimStance stance)
    {
        bool rising = stance == AnimStance.GettingUp;
        if (rising && _getUpVariants > 0)
        {
            if (_lastStance != AnimStance.GettingUp)
            {
                int variant = _pendingGetUp >= 0 && _pendingGetUp < _getUpVariants ? _pendingGetUp : Random.Range(0, _getUpVariants);
                _animator.SetInteger(GetUpVariantId, variant);
            }
            _animator.SetFloat(GetUpTimeId, Mathf.Clamp01(_character.GetUpProgress));
        }
        if (rising != (_lastStance == AnimStance.GettingUp)) _pendingGetUp = -1;   // spent, or a stale one from a rise that never came
        _lastStance = stance;
    }

    /// <summary>
    /// Matches the fallen body, as it lies now, to the get-up whose first frame fits it best, and says where to stand
    /// the character and which way to face it so that clip starts where the body is. Call it just before the ragdoll
    /// stands up (IRagdollBody.Recover with this placement): it captures the fallen pose, which the bones then ease out
    /// of over the set's Get Up Blend. False, with a warning once, when there is nothing to match against (no set, a
    /// set changed since its controller was built, a model that isn't Humanoid): that rise is a random clip, stood up
    /// the plain way, as before.
    /// </summary>
    public bool TryPlaceGetUp(out Vector3 position, out Quaternion facing)
    {
        position = transform.position;
        facing = transform.rotation;
        // Awake found no Animator or character, said so, and switched this off: stand up the plain way.
        if (_animator == null || _character == null) return false;
        if (!CanMatchGetUp(out string why))
        {
            if (!_warnedGetUp)
            {
                _warnedGetUp = true;
                Debug.LogWarning($"{_character.Body.name} can't match how they fell to a get-up ({why}), so they get up with a random clip. Said once.", this);
            }
            return false;
        }

        // The body as it lies: the humanoid body's rotation, the same measure the clips' starts were baked in.
        _poseHandler ??= new HumanPoseHandler(_animator.avatar, transform);
        var pose = new HumanPose();
        _poseHandler.GetHumanPose(ref pose);
        Quaternion landed = transform.rotation * pose.bodyRotation;
        Vector3 centre = transform.position + transform.rotation * (pose.bodyPosition * _animator.humanScale);

        GetUpStart[] starts = _animationSet.GetUpStarts;
        var costs = new float[starts.Length];
        var yaws = new Quaternion[starts.Length];
        int best = 0;
        for (int i = 0; i < starts.Length; i++)
        {
            yaws[i] = YawBetween(landed, starts[i].BodyRotation);
            costs[i] = Quaternion.Angle(yaws[i] * starts[i].BodyRotation, landed);
            if (costs[i] < costs[best]) best = i;
        }

        int near = 0;
        foreach (float cost in costs) if (cost <= costs[best] + MatchSlack) near++;
        int pick = Random.Range(0, near);
        int chosen = best;
        for (int i = 0; i < costs.Length; i++)
        {
            if (costs[i] > costs[best] + MatchSlack) continue;
            if (pick-- == 0)
            {
                chosen = i;
                break;
            }
        }

        _pendingGetUp = chosen;
        facing = yaws[chosen];
        Vector3 offset = starts[chosen].BodyPosition * _animator.humanScale;
        offset.y = 0f;
        position = centre - facing * offset;

#if RUBY_DEBUG_LOGS
        int runnerUp = -1;
        for (int i = 0; i < costs.Length; i++)
            if (i != chosen && (runnerUp < 0 || costs[i] < costs[runnerUp])) runnerUp = i;
        Debug.Log($"{_character.Body.name} gets up with {StartName(starts, chosen)} ({costs[chosen]:0}° off how they lie, best {costs[best]:0}°){(runnerUp >= 0 ? $"; next {StartName(starts, runnerUp)} at {costs[runnerUp]:0}°" : "")}.", this);
#endif

        CaptureFallenPose();
        _landedHips = _hips != null ? _hips.position : centre;
        _landedHead = _head != null ? _head.position : centre;
        _placedAt = position;
        _placedFacing = facing;
        _placedTime = Time.time;

        // The model's facing is this script's: the root is about to turn to the placement, and the model with it, so the
        // clip's start lands on the body. Its own facing picks up from there once the character is upright again.
        transform.localRotation = Quaternion.identity;
        return true;
    }

    private bool CanMatchGetUp(out string why)
    {
        why = !_animator.isHuman || _animator.avatar == null ? "their model isn't Humanoid"
            : _animationSet == null ? "their CharacterAnimator has no Animation Set: assign the set their controller was built from"
            : !_animationSet.GetUpStartsCurrent ? $"{_animationSet.name}'s Get Ups changed since its controller was built: Build Controller again"
            : _animationSet.GetUpStarts.Length == 0 ? $"{_animationSet.name} has no get-up clips"
            : _animationSet.GetUpStarts.Length != _getUpVariants ? $"their controller has {_getUpVariants} get-ups and {_animationSet.name} has {_animationSet.GetUpStarts.Length}: the Animator's controller wasn't built from this set as it is now"
            : _blendBones == null ? "their model has no bones to ease out of the fall"
            : null;
        return why == null;
    }

    // The turn about world up that best lines a get-up's start up with the fallen body: the twist part of the rotation
    // between them. Lying flat, that puts the clip's head where the body's head is; sitting, its chest the way the
    // chest faces. When the two are a half turn apart about a level axis the twist is undefined, and the heading of
    // the rotated forward stands in.
    private static Quaternion YawBetween(Quaternion landed, Quaternion start)
    {
        Quaternion between = landed * Quaternion.Inverse(start);
        float length = Mathf.Sqrt(between.y * between.y + between.w * between.w);
        if (length > 0.001f) return new Quaternion(0f, between.y / length, 0f, between.w / length);

        Vector3 forward = between * Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = between * Vector3.right;
        forward.y = 0f;
        return forward.sqrMagnitude < 0.0001f ? Quaternion.identity : Quaternion.LookRotation(forward.normalized, Vector3.up);
    }

#if RUBY_DEBUG_LOGS
    private string StartName(GetUpStart[] starts, int index)
    {
        int clip = -1;
        for (int i = 0; i <= index; i++) if (!starts[i].Mirrored) clip++;
        return $"{GetUpStateName(clip, starts[index].Mirrored)} ({starts[index].Clip.name})";
    }
#endif

    // Every humanoid bone the model has, parents before children, so setting each one's world rotation in turn never
    // moves one already set. The enum isn't in that order (UpperChest, a parent of the neck and shoulders, comes last).
    private void FindBlendBones()
    {
        var bones = new System.Collections.Generic.List<Transform>();
        for (var bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++)
        {
            Transform found = _animator.GetBoneTransform(bone);
            if (found != null) bones.Add(found);
        }
        if (bones.Count == 0) return;
        bones.Sort((a, b) => Depth(a).CompareTo(Depth(b)));

        _blendBones = bones.ToArray();
        _fallenRotations = new Quaternion[_blendBones.Length];
        _animatedRotations = new Quaternion[_blendBones.Length];
        _hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
    }

    private static int Depth(Transform bone)
    {
        int depth = 0;
        for (Transform t = bone.parent; t != null; t = t.parent) depth++;
        return depth;
    }

    // The fallen pose, in world space: the body stays where it lies while the root turns and moves under it, so world
    // space is what the bones ease out of.
    private void CaptureFallenPose()
    {
        for (int i = 0; i < _blendBones.Length; i++) _fallenRotations[i] = _blendBones[i].rotation;
        if (_hips != null) _fallenHips = _hips.position;
        _blending = true;
        _blendStart = Time.time;
    }

    private void LateUpdate()
    {
        BlendGetUp();
        PointBarrel();
    }

    // The wrist turns to point the barrel, and the gun, fixed in the palm, goes with it. Turning the gun by itself instead
    // spun it in a fist the clip was swinging (64 degrees a second walking with it up), and leaving the wrist to the clip
    // waved the lowered gun about, as the walks and runs are unarmed ones. After the Animator, which writes the wrist
    // each frame; only on their feet, as a ragdoll's bones are the physics'. Through the Draw too: its clip has the arm,
    // but its wrist is drawing a sword, and swept a gun already in the hand round to the side.
    private void PointBarrel()
    {
        if (_gunHandBone == null || !IsUpright(_character.Stance)) return;
        if (_wristWeight <= 0.001f || _character.WeaponPoses == null) return;

        Transform palm = _character.Palm;
        if (palm == null || !palm.IsChildOf(_gunHandBone))
        {
            if (!_warnedNoPalm)
            {
                _warnedNoPalm = true;
                Debug.LogWarning($"{_character.Body.name}: {(palm == null ? "they have no palm for a held weapon" : $"their palm, {palm.name}, isn't under {_gunHandBone.name}, their gun hand's bone")}, so their wrist can't point the barrel and the gun goes wherever the clip swings it. Said once.", this);
            }
            return;
        }
        _gunHandBone.rotation = Quaternion.Slerp(_gunHandBone.rotation, WristFor(_gunHandBone.rotation, palm.rotation, _barrel), _wristWeight);
    }

    /// <summary>The rotation for a hand that brings the palm fixed to it onto the barrel's.</summary>
    public static Quaternion WristFor(Quaternion hand, Quaternion palm, Quaternion barrel) => barrel * Quaternion.Inverse(palm) * hand;

    // After the Animator has posed the get-up clip, the bones ease from the fallen pose into it, so the body doesn't
    // snap from how it lay to the clip's first frame. Any stance but GettingUp ends it at once: knocked down again,
    // the bones are the ragdoll's, and writing them would fight the physics.
    private void BlendGetUp()
    {
        if (!_blending) return;
        float length = _animationSet != null ? _animationSet.GetUpBlend : 0f;
        float elapsed = Time.time - _blendStart;
        if (_character.Stance != AnimStance.GettingUp || elapsed >= length)
        {
            _blending = false;
            return;
        }

        float w = Mathf.SmoothStep(0f, 1f, elapsed / length);
        // The animated pose is read whole before any bone is written: setting a parent moves its children's world pose.
        for (int i = 0; i < _blendBones.Length; i++) _animatedRotations[i] = _blendBones[i].rotation;
        Vector3 animatedHips = _hips != null ? _hips.position : Vector3.zero;
        for (int i = 0; i < _blendBones.Length; i++)
            _blendBones[i].rotation = Quaternion.Slerp(_fallenRotations[i], _animatedRotations[i], w);
        if (_hips != null) _hips.position = Vector3.Lerp(_fallenHips, animatedHips, w);
    }

    private void OnDestroy() => _poseHandler?.Dispose();

    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || Time.time - _placedTime > GetUpGizmoTime) return;
        // The spine as the body lay, and where and which way the get-up was placed.
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(_landedHips, _landedHead);
        Gizmos.DrawWireSphere(_landedHead, 0.1f);
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(_placedAt, 0.15f);
        Gizmos.DrawRay(_placedAt, _placedFacing * Vector3.forward * 0.8f);
    }

    // The beat's slot plays on its layer, scrubbed by the beat's progress, and the layer opens while it runs. An empty
    // slot has no state: the stance holds and the body still turns (the game does that), and it is said once.
    private void UpdateBeat()
    {
        AnimBeat beat = _character.Beat;
        // Ruby.Animation references nothing, so not DebugLog: the same define, checked here (as Pathing does).
#if RUBY_DEBUG_LOGS
        if (beat != AnimBeat.None && beat != _lastBeat && !HasBeatState(beat, _beatLayer) && !HasBeatState(beat, _beatUpperLayer))
            Debug.Log($"{name}'s {beat} beat has no clip in its animation set (or the controller wasn't rebuilt since one was added): they hold their stance for it.", this);
        _lastBeat = beat;
#endif

        if (_beatLayer < 0 && _beatUpperLayer < 0) return;
        _animator.SetInteger(BeatId, (int)beat);
        // Only while one runs: an ended beat's progress reads 0, and the layer, still open while it fades and still
        // in that state, would scrub back to the clip's first frame, popping the end pose to the start pose.
        if (beat != AnimBeat.None) _animator.SetFloat(BeatTimeId, _character.BeatProgress);
        BlendBeatLayer(_beatLayer, HasBeatState(beat, _beatLayer));
        BlendBeatLayer(_beatUpperLayer, HasBeatState(beat, _beatUpperLayer));
    }

    private bool HasBeatState(AnimBeat beat, int layer) =>
        beat != AnimBeat.None && layer >= 0 && _animator.HasState(layer, Animator.StringToHash(BeatStateName(beat)));

    private void BlendBeatLayer(int layer, bool open)
    {
        if (layer < 0) return;
        _animator.SetLayerWeight(layer, Mathf.MoveTowards(_animator.GetLayerWeight(layer), open ? 1f : 0f, Time.deltaTime / GripBlendTime));
    }

    // The level heading from the body to the target, steadied for the pose only: the body itself
    // still turns at once, so aiming stays as instant as the game makes it. Close in, the heading
    // holds; further out, it eases toward the target, turning TurnDelta's way so a big swing still
    // goes the gun hand's way round. Starting to aim, it starts where it's wanted, or at the body's
    // facing if the target is already on top of the character. A snap puts it straight on the
    // target, close in or not.
    private void UpdateAimHeading()
    {
        if (!_hasTarget)
        {
            _aiming = false;
            return;
        }

        Vector3 flat = _target - _character.Body.position;
        flat.y = 0f;
        bool far = flat.sqrMagnitude >= MinAimDistance * MinAimDistance;
        float wanted = far ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg : _character.Body.transform.eulerAngles.y;

        if (!_aiming)
        {
            _aimYaw = wanted;
            _aiming = true;
            return;
        }
        if (_snapping)
        {
            if (flat.sqrMagnitude > 0.0001f) _aimYaw += TurnDelta(_aimYaw, Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg);
            return;
        }
        if (!far) return;

        float t = 1f - Mathf.Exp(-Time.deltaTime / HeadingBlendTime);
        _aimYaw += TurnDelta(_aimYaw, wanted) * t;
    }

    private static bool IsUpright(AnimStance stance) => stance is AnimStance.Rest or AnimStance.Aim or AnimStance.Run;

    // Only on its feet does the model keep its own facing. Held, tumbling or getting up, it's left
    // alone and goes where its body goes: a ragdolled character's live bones hang under it, so
    // turning it then would snap the falling body round.
    private void UpdateFacing(AnimStance stance)
    {
        float rootYaw = _character.Body.transform.eulerAngles.y;
        if (!IsUpright(stance))
        {
            _facing = false;
            _turning = false;
            _animator.SetFloat(TurnId, 0f);
            return;
        }
        // Back on its feet, it carries on from where the model faces, and its legs ease round.
        if (!_facing)
        {
            _facing = true;
            _lowerYaw = transform.eulerAngles.y;
        }

        // The chest leads the legs by Twist Limit at most. Past it, the legs are dragged along rather
        // than the chest stopping and waiting for them, so the upper body, and the gun arm with it,
        // always reaches the aim; standing, the feet then step round the rest of the way.
        bool pastLimit = false;
        if (_aiming && _twistLimit > 0f)
        {
            float twist = AimDelta();
            if (Mathf.Abs(twist) > _twistLimit)
            {
                _lowerYaw += twist - Mathf.Sign(twist) * _twistLimit;
                pastLimit = true;
            }
        }

        // Every turn of the legs goes TurnDelta's way, so the legs and the arm always agree on which
        // way round a turn-around goes.
        float step = _turnSpeed * Time.deltaTime;
        float turn = 0f;
        if (_twistLimit <= 0f)
        {
            _lowerYaw = rootYaw;
            _turning = false;
        }
        else if (_character.MoveSpeed > 0f)
        {
            // Aiming, along the steadied heading, not the body's raw facing, which turns with every
            // twitch of the cursor.
            float follow = _aiming ? _aimYaw : rootYaw;
            _lowerYaw += Mathf.Clamp(TurnDelta(_lowerYaw, follow), -step, step);
            _turning = false;
        }
        else if (_aiming)
        {
            if (pastLimit) _turning = true;
            if (_turning)
            {
                float delta = AimDelta();
                _lowerYaw += Mathf.Clamp(delta, -step, step);
                turn = Mathf.Sign(delta);
                if (Mathf.Abs(AimDelta()) < SettleAngle) _turning = false;
            }
        }
        else
        {
            _lowerYaw += Mathf.Clamp(TurnDelta(_lowerYaw, rootYaw), -step, step);
            _turning = false;
        }

        transform.rotation = Quaternion.Euler(0f, _lowerYaw, 0f);
        _animator.SetFloat(TurnId, turn, _damping, Time.deltaTime);
    }

    // Where the model stands is its body's business, and how it faces is this script's, so a clip's
    // root motion never moves it. Handling root motion here, and doing nothing with it, holds
    // whatever the Animator's Apply Root Motion box says: Ruby's had it on, and the clips' baked
    // motion could walk her model out of her capsule, or turn it against the facing set above.
    private void OnAnimatorMove() { }

    private void OnAnimatorIK(int layerIndex)
    {
        // The base layer, and the full-body Beat layer while it is open: an Override layer replaces the base pose,
        // IK and all, so a Lose clip would drop the aimed arm and the gun would twist off the hand. The Draw's
        // layer gets no IK pass, so its clip owns the arm. The easing advances once a frame, however many passes run.
        bool beatPass = layerIndex == _beatLayer && _beatLayer > 0 && _animator.GetLayerWeight(_beatLayer) > 0f;
        if (layerIndex != 0 && !beatPass) return;
        float dt = _ikFrame == Time.frameCount ? 0f : Time.deltaTime;
        _ikFrame = Time.frameCount;

        bool upright = IsUpright(_character.Stance);
        bool looking = upright && _aiming && (_bodyLookWeight > 0f || _headLookWeight > 0f);

        // Eased like the gun arm, so the head and chest turn onto a target that appears, let go of
        // one that's lost, and swing across when the twist changes side, rather than snapping in a
        // frame. Rising from nothing, or snapping, the look goes straight where it's wanted.
        float t = 1f - Mathf.Exp(-dt / LookBlendTime);
        if (looking) _lookYaw = _lookWeight <= 0.001f || _snapping ? ClampedAimYaw() : Mathf.LerpAngle(_lookYaw, ClampedAimYaw(), t);
        _lookWeight = Mathf.Lerp(_lookWeight, looking ? 1f : 0f, t);

        if (_lookWeight > 0.001f)
        {
            // Level, from head height, along the heading twisted no further than the limit (past
            // it, the legs come along). Never down at the target itself.
            Vector3 eye = _head != null ? _head.position : transform.position + Vector3.up * FallbackEyeHeight;
            _animator.SetLookAtWeight(_lookWeight, _bodyLookWeight, _headLookWeight, 0f, 0f);
            _animator.SetLookAtPosition(eye + Quaternion.Euler(0f, _lookYaw, 0f) * Vector3.forward * LookDistance);
        }
        else
        {
            _animator.SetLookAtWeight(0f);
        }

        UpdateGunArm(upright, dt);
    }

    // Aiming, the gun arm reaches toward the target; armed but not aiming, it carries the gun as the
    // weapon's poses say, at ease or ready. Stand-ins, all, until weapon-holding animations fill the slots.
    //
    // Both points are worked out afresh each frame from where the body is now, and only the blend
    // between them, the weight and the arm's direction are eased. Easing a world position instead
    // left the hand trailing behind a running character, and moved it in a straight line that cut
    // through the chest whenever the aim swung across.
    private void UpdateGunArm(bool upright, float dt)
    {
        if (_gunShoulder == null) return;
        bool armed = upright && _character.Weapon != WeaponHold.None;
        bool aim = armed && _character.Stance == AnimStance.Aim && _aiming;
        // No poses (Ruby, whose gun is part of her model and always up): not aiming, the arm is the clip's.
        WeaponPoses poses = _character.WeaponPoses;
        float wantedBlend = aim ? 1f : 0f;
        float wantedEase = _character.AtEase ? 1f : 0f;
        float ease = 1f - Mathf.Exp(-dt / CarryBlendTime);
        // Both, as a pose that leaves the arm to the clip (Arm Weight 0) still points the barrel, and would snap it.
        bool rising = _handWeight <= 0.001f && _wristWeight <= 0.001f;
        _easeBlend = rising ? wantedEase : Mathf.Lerp(_easeBlend, wantedEase, ease);
        WeaponPoses.Carry carry = poses != null ? WeaponPoses.Carry.Blend(poses.Ready, poses.AtEase, _easeBlend) : default;
        float wantedWeight = !armed ? 0f : aim ? _aimArmWeight : carry.ArmWeight;
        float aimYaw = ClampedAimYaw();

        float t = 1f - Mathf.Exp(-dt / ArmBlendTime);
        // Rising from nothing, the arm starts where it's wanted rather than sweeping from a stale pose.
        // Snapping, it's on the target in this frame's pose, which the shot leaves from.
        _aimBlend = rising ? wantedBlend : Mathf.Lerp(_aimBlend, wantedBlend, t);
        _armYaw = rising || _snapping ? aimYaw : Mathf.LerpAngle(_armYaw, aimYaw, t);
        _handWeight = Mathf.Lerp(_handWeight, wantedWeight, t);

        // Level at shoulder height, along the eased heading: the hand sweeps round in front of the
        // body, and points where the character aims whatever the target's distance.
        Vector3 reached = _gunShoulder.position + Quaternion.Euler(0f, _armYaw, 0f) * Vector3.forward * _armReach;
        Vector3 carried = poses != null ? transform.TransformPoint(carry.Hand) : reached;

        // The wrist points the barrel fully however loosely the arm is held: a gun swinging in the hand is what it's for.
        _wristWeight = Mathf.Lerp(_wristWeight, armed && poses != null ? 1f : 0f, t);
        _barrel = Quaternion.Slerp(transform.rotation * Quaternion.Euler(carry.Barrel), Quaternion.Euler(0f, _armYaw, 0f), _aimBlend);

        _animator.SetIKPosition(_gunHand, Vector3.Lerp(carried, reached, _aimBlend));
        _animator.SetIKPositionWeight(_gunHand, _handWeight);
    }

    // The level aim heading, turned no further than Twist Limit off the legs.
    private float ClampedAimYaw() => _lowerYaw + Mathf.Clamp(AimDelta(), -_twistLimit, _twistLimit);

    // How far round the aim lies from the legs. The legs are dragged to stay within Twist Limit of
    // the aim, so it can't get round behind them and flip a turn from side to side.
    private float AimDelta() => TurnDelta(_lowerYaw, _aimYaw);

    // How far round to turn from one heading to another, the short way, except a turn-around past
    // TurnAroundAngle goes the gun hand's way: the arm leads the turn instead of crossing the chest.
    private float TurnDelta(float from, float to)
    {
        float delta = Mathf.DeltaAngle(from, to);
        if (_gunHand == AvatarIKGoal.LeftHand && delta > TurnAroundAngle) delta -= 360f;
        else if (_gunHand == AvatarIKGoal.RightHand && delta < -TurnAroundAngle) delta += 360f;
        return delta;
    }
}
