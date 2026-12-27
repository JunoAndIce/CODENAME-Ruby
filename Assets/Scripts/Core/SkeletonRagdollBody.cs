using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Ragdoll for any Humanoid model, found through its Avatar: the Ragdoll Wizard's bodies under the Hips
/// bone. Standing, the bones are kinematic and only the root's capsule collides; ragdolling, the bones
/// share the body's weight and the root rides a joint at the pelvis. Held on the chain, the capsule is
/// what the chain moves, at the body's full weight, and the live body hangs from it by the chest.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class SkeletonRagdollBody : MonoBehaviour, IRagdollBody
{
    // The root's share of the weight while it rides the pelvis: enough to simulate, too little to tug the body.
    private const float RootShare = 0.02f;
    // How high above the pelvis the ground search starts, so a pelvis resting on the floor still finds it.
    private const float GroundProbeLift = 0.2f;
    private const float GroundProbeDepth = 3f;
    private static readonly RaycastHit[] GroundHits = new RaycastHit[32];
    // How far a hung arm's shoulder may swing from the rig's pose, in degrees. The Wizard's limits are round a T-pose
    // and stopped a lowered arm well short of the side, where a hung body's arms are held at attention.
    private const float AttentionSwing = 95f;

    [Tooltip("Every bone must stay slower than this, in m/s, for Settle Time before the body counts as settled.")]
    [SerializeField, Min(0f)] private float _settleSpeed = 0.4f;
    [Tooltip("Every bone must also turn slower than this, in rad/s.")]
    [SerializeField, Min(0f)] private float _settleAngularSpeed = 0.5f;
    [SerializeField, Min(0f)] private float _settleTime = 0.75f;
    [Tooltip("Once every bone is slower than this, in m/s, the body is coming to rest and its bones take Calm Angular Damping. A limb swinging inside its joint's limits, or a head or limb rolling on the floor, loses almost nothing on its own, and kept a body from ever settling (and so from getting up). Faster than this, it tumbles freely.")]
    [SerializeField, Min(0f)] private float _calmSpeed = 1f;
    [Tooltip("The bones' angular damping while the body is calm (see Calm Speed). Their own damping, from the Ragdoll Wizard, holds while it tumbles, so a throw spins as it did.")]
    [SerializeField, Min(0f)] private float _calmAngularDamping = 2f;
    [Tooltip("The share of a hit (a bullet's push) that lands on the limb it struck, turning the body. The rest moves the whole body, so no single joint takes all of it.")]
    [SerializeField, Range(0f, 1f)] private float _hitLocalShare = 0.3f;

    // Hung on the chain: the chest hangs from the capsule on a spring, which hauls a body up off the floor rather
    // than snapping it upright.
    [Header("Hung on the chain")]
    [Tooltip("How fast the chest is hauled to the capsule's chest height, in Hz.")]
    [SerializeField, Min(0.1f)] private float _hangFrequency = 4f;
    [Tooltip("1 settles without overshoot; less lets the chest bob.")]
    [SerializeField, Min(0f)] private float _hangDamping = 1f;
    [Tooltip("How hard the chest is turned upright, per kg of hanging body.")]
    [SerializeField, Min(0f)] private float _hangAngularSpring = 40f;
    [SerializeField, Min(0f)] private float _hangAngularDamper = 4f;
    [Tooltip("The bones' share of their usual mass while hung: light limbs follow the capsule without tugging it or stretching.")]
    [SerializeField, Range(0.05f, 1f)] private float _hangBoneMass = 0.3f;
    [Tooltip("The fastest a limb may move relative to the capsule while hung, in m/s: limbs trail rather than whip round faster than the body.")]
    [SerializeField, Min(0.1f)] private float _hangLimbSpeed = 6f;
    [Tooltip("The fastest a limb may turn while hung, in rad/s.")]
    [SerializeField, Min(0.1f)] private float _hangLimbSpin = 15f;
    [Tooltip("How fast the arms are pulled to the body's sides while hung, in Hz.")]
    [SerializeField, Min(0f)] private float _armBindFrequency = 3f;
    [SerializeField, Min(0f)] private float _armBindDamping = 1f;

    private Rigidbody _root;
    private Weight _weight;
    private float _standingMass;
    private Animator _animator;
    private Rigidbody _pelvis;
    private Rigidbody[] _bones;
    private float[] _shares;
    private CollisionDetectionMode[] _boneModes;
    private float[] _boneDamping;    // each bone's own angular damping, put back whenever the body isn't calm
    private bool _calm;
    private Collider[] _boneColliders;
    private Collider[] _standing;
    private bool[] _standingEnabled;
    private float _rootAboveFeet;
    private RigidbodyInterpolation _rootInterpolation;
    private RigidbodyConstraints _rootConstraints;
    private ConfigurableJoint _carry;
    private ConfigurableJoint _hang;
    private Rigidbody _chest;
    private PhysicsMaterial[] _boneMaterials;
    private bool _held;
    private ImpactDamage[] _boneImpacts;
    private float[] _boneMaxSpin;
    // Each arm as three bones: shoulder (upper arm body), elbow (forearm body), the hand it points at.
    private readonly List<(Rigidbody upper, Rigidbody lower, Transform hand)> _arms = new();
    private readonly List<(CharacterJoint joint, SoftJointLimit swing)> _shoulders = new();
    private LimbKeeper _limbs;
    private Transform _hips;
    private Transform _head;

    private bool _ready;
    private bool _live;          // the bones own the body: ragdolling or at rest
    private bool _ragdolling;
    private bool _resting;
    private float _slowTimer;

    public bool IsSettled => _ragdolling && _slowTimer >= _settleTime;
    public bool IsRagdolling => _ragdolling;

    private float TotalMass => _weight != null ? _weight.TotalMassKg : _standingMass;

    // Start, not Awake: the Animator resolves its Avatar's bones in its own Awake.
    private void Start()
    {
        _root = GetComponent<Rigidbody>();
        TryGetComponent(out _weight);
        _standingMass = _root.mass;
        _animator = GetComponentInChildren<Animator>();

        if (!FindStanding())
        {
            Debug.LogError($"{name}: SkeletonRagdollBody belongs on the character's root, beside its capsule, not on the model. Move it there and remove the Rigidbody it added here.", this);
            return;
        }

        Transform hips = _animator != null && _animator.isHuman ? _animator.GetBoneTransform(HumanBodyBones.Hips) : null;
        if (hips == null)
        {
            Debug.LogError($"{name}: SkeletonRagdollBody can't find the model's Hips bone. It needs a model in its children imported with Rig: Humanoid and Optimize Game Objects off, so its bones exist as GameObjects.", this);
            return;
        }
        if (!hips.TryGetComponent(out _pelvis))
        {
            Debug.LogError($"{name}: the Avatar's Hips bone ({hips.name}) has no Rigidbody. Run the Ragdoll Wizard with {hips.name} as its Pelvis.", this);
            return;
        }

        if (!FindBones(hips)) return;
        if (!FindChest()) return;

        _rootInterpolation = _root.interpolation;
        _rootConstraints = _root.constraints;
        _limbs = new LimbKeeper(_root, _pelvis, _bones);
        _ready = true;

        // Parked whatever the prefab says: live bones would fight the Animator and shove the capsule.
        SetBones(false);
    }

    // The pelvis and every jointed body under it: a gun held under a hand bone is a Rigidbody, not a bone.
    private bool FindBones(Transform hips)
    {
        var bones = new List<Rigidbody>();
        foreach (Rigidbody body in hips.GetComponentsInChildren<Rigidbody>(true))
            if (body == _pelvis || body.TryGetComponent(out Joint _)) bones.Add(body);
        _bones = bones.ToArray();

        float sum = 0f;
        foreach (Rigidbody bone in _bones) sum += bone.mass;
        if (sum <= 0f)
        {
            Debug.LogError($"{name}: the ragdoll's bones have no mass. Rerun the Ragdoll Wizard.", this);
            return false;
        }

        _shares = new float[_bones.Length];
        _boneModes = new CollisionDetectionMode[_bones.Length];
        _boneDamping = new float[_bones.Length];
        var colliders = new List<Collider>();
        for (int i = 0; i < _bones.Length; i++)
        {
            _shares[i] = _bones[i].mass / sum;
            _boneModes[i] = _bones[i].collisionDetectionMode;
            _boneDamping[i] = _bones[i].angularDamping;
            foreach (Collider collider in _bones[i].GetComponents<Collider>())
                if (!collider.isTrigger) colliders.Add(collider);
        }
        _boneColliders = colliders.ToArray();
        return true;
    }

    // The bone the body hangs from: the ragdoll's body at or above the chest. The joint is made now, while the
    // body stands, because a joint's rest rotation is the one its bodies have when it's made: upright.
    private bool FindChest()
    {
        Transform chest = _animator.GetBoneTransform(HumanBodyBones.Chest);
        if (chest == null) chest = _animator.GetBoneTransform(HumanBodyBones.Spine);
        for (Transform t = chest; t != null && _chest == null; t = t.parent)
            if (t.TryGetComponent(out Rigidbody body) && System.Array.IndexOf(_bones, body) >= 0) _chest = body;
        if (_chest == null)
        {
            Debug.LogError($"{name}: SkeletonRagdollBody can't find a ragdoll body at the chest to hang the body from on the chain. Rerun the Ragdoll Wizard with a Middle Spine.", this);
            return false;
        }

        _boneMaterials = new PhysicsMaterial[_boneColliders.Length];
        _boneImpacts = new ImpactDamage[_bones.Length];
        _boneMaxSpin = new float[_bones.Length];
        _hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
        _head = _animator.GetBoneTransform(HumanBodyBones.Head);
        FindArm(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
        FindArm(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
        _hang = gameObject.AddComponent<ConfigurableJoint>();
        _hang.autoConfigureConnectedAnchor = false;
        _hang.anchor = transform.InverseTransformPoint(_chest.position);
        _hang.connectedBody = _chest;
        _hang.connectedAnchor = Vector3.zero;
        _hang.rotationDriveMode = RotationDriveMode.Slerp;
        SetHangDrives(false);
        return true;
    }

    private void FindArm(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones hand)
    {
        Rigidbody BodyOf(HumanBodyBones bone)
        {
            Transform t = _animator.GetBoneTransform(bone);
            return t != null && t.TryGetComponent(out Rigidbody body) && System.Array.IndexOf(_bones, body) >= 0 ? body : null;
        }
        Rigidbody upperBody = BodyOf(upper), lowerBody = BodyOf(lower);
        Transform handBone = _animator.GetBoneTransform(hand);
        if (upperBody == null || lowerBody == null || handBone == null || _head == null)
        {
            Debug.LogWarning($"{name}: no ragdoll bodies on the {upper} and {lower} (or no {hand} or head bone), so that arm hangs free on the chain instead of bound to the side.", this);
            return;
        }
        _arms.Add((upperBody, lowerBody, handBone));
        if (upperBody.TryGetComponent(out CharacterJoint shoulder)) _shoulders.Add((shoulder, shoulder.swing1Limit));
        else Debug.LogWarning($"{name}: {upperBody.name} has no CharacterJoint, so its swing can't be opened to hang at the side on the chain.", this);
    }

    private void SetHangDrives(bool on)
    {
        float mass = 0f;
        foreach (Rigidbody bone in _bones) mass += bone.mass;
        float omega = 2f * Mathf.PI * _hangFrequency;
        var linear = new JointDrive
        {
            positionSpring = on ? mass * omega * omega : 0f,
            positionDamper = on ? 2f * _hangDamping * mass * omega : 0f,
            maximumForce = float.MaxValue,
        };
        _hang.xDrive = linear;
        _hang.yDrive = linear;
        _hang.zDrive = linear;
        _hang.slerpDrive = new JointDrive
        {
            positionSpring = on ? mass * _hangAngularSpring : 0f,
            positionDamper = on ? mass * _hangAngularDamper : 0f,
            maximumForce = float.MaxValue,
        };
    }

    // The root's own solid colliders (its capsule), and how far its origin stands above their feet.
    private bool FindStanding()
    {
        var standing = new List<Collider>();
        float feet = transform.position.y;
        foreach (Collider collider in GetComponents<Collider>())
        {
            if (collider.isTrigger) continue;
            standing.Add(collider);
            if (collider.enabled) feet = Mathf.Min(feet, collider.bounds.min.y);
        }
        _standing = standing.ToArray();
        _standingEnabled = new bool[_standing.Length];
        for (int i = 0; i < _standing.Length; i++) _standingEnabled[i] = _standing[i].enabled;
        _rootAboveFeet = transform.position.y - feet;
        return _standing.Length > 0;
    }

    public void Ragdoll(Vector3 launchVelocity)
    {
        if (!_ready) return;
        GoLive();
        _ragdolling = true;
        _slowTimer = 0f;
        SetCalm(false);   // every fall starts on the bones' own damping, however the last one ended
        SetVelocity(launchVelocity);
    }

    // All of it on the struck limb would tear it from its joint; spread evenly, a shoulder shot wouldn't turn her.
    public void ApplyHit(Vector3 impulse, Vector3 point)
    {
        if (!_ready || !_ragdolling) return;

        // The same change on every body, root included, carries the shared part's momentum exactly.
        Vector3 shared = impulse * (1f - _hitLocalShare) / TotalMass;
        _root.linearVelocity += shared;
        foreach (Rigidbody bone in _bones) bone.linearVelocity += shared;
        NearestBone(point).AddForceAtPosition(impulse * _hitLocalShare, point, ForceMode.Impulse);
    }

    // The limb whose surface is nearest the point: the bullet stopped on her capsule or a limb, not inside a bone.
    private Rigidbody NearestBone(Vector3 point)
    {
        Rigidbody nearest = _pelvis;
        float best = float.MaxValue;
        foreach (Collider collider in _boneColliders)
        {
            float distance = (collider.ClosestPoint(point) - point).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            nearest = collider.attachedRigidbody;
        }
        return nearest;
    }

    // Hung on the chain. The chain pulls one body, so it pulls the capsule, stood where the body lies at full weight,
    // and the limp body hangs from it. A limp body pulled itself was tried and dropped: it dragged its limbs, ground
    // the spin down and stretched. Here the limbs are light and slide over the floor on the capsule's frictionless
    // material, so they don't drag; they trail no faster than Hang Limb Speed, so they don't whip; and the arms are
    // held at the sides.
    public void Hold()
    {
        if (!_ready || _held) return;
        Wake();
        _ragdolling = false;
        _slowTimer = 0f;
        _held = true;

        if (!_live)
        {
            _live = true;
            _animator.enabled = false;
            SetBones(true);
        }
        Carry(false);

        // The capsule stands where the body lies, at full weight, for the chain to move; the bones hang off it.
        Vector3 standAt = StandingPointOver(_pelvis.position);
        Vector3 forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        Quaternion upright = Quaternion.LookRotation(forward.normalized, Vector3.up);
        transform.SetPositionAndRotation(standAt, upright);
        _root.position = standAt;
        _root.rotation = upright;
        _root.linearVelocity = Vector3.zero;
        _root.angularVelocity = Vector3.zero;
        _root.mass = TotalMass;
        _root.interpolation = RigidbodyInterpolation.None;
        for (int i = 0; i < _standing.Length; i++) _standing[i].enabled = _standingEnabled[i];

        float total = TotalMass;
        for (int i = 0; i < _bones.Length; i++) _bones[i].mass = total * (1f - RootShare) * _shares[i] * _hangBoneMass;

        // The limbs slide over the floor on the capsule's own frictionless material rather than catching.
        PhysicsMaterial slide = _standing[0].sharedMaterial;
        if (slide == null) Debug.LogWarning($"{name}: their capsule has no Physics Material, so their limbs keep their own friction on the chain. Give the capsule No Friction.", this);
        for (int i = 0; i < _boneColliders.Length; i++)
        {
            _boneMaterials[i] = _boneColliders[i].sharedMaterial;
            if (slide != null) _boneColliders[i].sharedMaterial = slide;
            foreach (Collider standing in _standing) Physics.IgnoreCollision(_boneColliders[i], standing, true);
        }
        SetHangDrives(true);
        foreach ((CharacterJoint joint, SoftJointLimit swing) in _shoulders)
        {
            SoftJointLimit open = swing;
            open.limit = AttentionSwing;
            joint.swing1Limit = open;
        }

        // A limb striking something isn't the body hitting it: the capsule's hits count, as on any held body.
        for (int i = 0; i < _bones.Length; i++)
        {
            _bones[i].TryGetComponent(out _boneImpacts[i]);
            if (_boneImpacts[i] != null && _boneImpacts[i].enabled) _boneImpacts[i].enabled = false;
            else _boneImpacts[i] = null;   // off already (misconfigured, said by itself): left off on release
            _boneMaxSpin[i] = _bones[i].maxAngularVelocity;
            _bones[i].maxAngularVelocity = _hangLimbSpin;
        }
    }

    private void HoldLimbs()
    {
        Vector3 carried = _root.linearVelocity;
        foreach (Rigidbody bone in _bones) bone.linearVelocity = TrailingVelocity(bone.linearVelocity, carried, _hangLimbSpeed);

        if (_arms.Count == 0) return;
        float omega = 2f * Mathf.PI * _armBindFrequency;
        float spring = omega * omega;
        float damper = 2f * _armBindDamping * omega;
        Vector3 down = (_hips.position - _head.position).normalized;
        foreach ((Rigidbody upper, Rigidbody lower, Transform hand) in _arms)
        {
            // Upper arm down along the body; forearm straight on from it, elbow locked.
            Vector3 upperDir = (lower.position - upper.position).normalized;
            Pull(upper, upperDir, down, spring, damper);
            Pull(lower, (hand.position - lower.position).normalized, upperDir, spring, damper);
        }
    }

    /// <summary>
    /// A hung limb's velocity: its own, but no more than `limit` (m/s) off the capsule's, so it trails the body rather
    /// than whipping round at several times its speed and striking at it.
    /// </summary>
    public static Vector3 TrailingVelocity(Vector3 limb, Vector3 carried, float limit) =>
        carried + Vector3.ClampMagnitude(limb - carried, limit);

    /// <summary>The turn, as axis times angle in radians, that brings unit direction `from` round to unit direction `to`.</summary>
    public static Vector3 TurnToward(Vector3 from, Vector3 to)
    {
        Vector3 axis = Vector3.Cross(from, to);
        float sin = axis.magnitude;
        return sin > 0.0001f ? axis / sin * Mathf.Atan2(sin, Vector3.Dot(from, to)) : Vector3.zero;
    }

    private void Pull(Rigidbody bone, Vector3 from, Vector3 to, float spring, float damper)
    {
        Vector3 turn = TurnToward(from, to);
        Vector3 relativeSpin = bone.angularVelocity - _chest.angularVelocity;
        bone.AddTorque(turn * spring - relativeSpin * damper, ForceMode.Acceleration);
    }

    // Off the chain: the spring lets go, and the limbs get their own material, limits and hits back. The bones stay live.
    private void EndHold()
    {
        if (!_held) return;
        _held = false;
        SetHangDrives(false);
        foreach ((CharacterJoint joint, SoftJointLimit swing) in _shoulders) joint.swing1Limit = swing;
        for (int i = 0; i < _boneColliders.Length; i++) _boneColliders[i].sharedMaterial = _boneMaterials[i];
        for (int i = 0; i < _bones.Length; i++)
        {
            if (_boneImpacts[i] != null) _boneImpacts[i].enabled = true;
            _bones[i].maxAngularVelocity = _boneMaxSpin[i];
        }
    }

    public void Rest()
    {
        if (!_ready || !_live) return;
        _resting = true;
        _ragdolling = false;

        _root.linearVelocity = Vector3.zero;
        _root.constraints = RigidbodyConstraints.FreezeAll;
        for (int i = 0; i < _bones.Length; i++)
        {
            _bones[i].linearVelocity = Vector3.zero;
            _bones[i].angularVelocity = Vector3.zero;
            _bones[i].collisionDetectionMode = _boneModes[i];
            _bones[i].isKinematic = true;
        }
        foreach (Collider collider in _boneColliders) collider.isTrigger = true;
    }

    public void Recover() => Stand(null, null);

    public void Recover(Vector3 position, Quaternion facing) => Stand(position, facing);

    // Without a placement she stands on her pelvis, facing the way the root faces; with one, where and how it says.
    private void Stand(Vector3? position, Quaternion? facing)
    {
        if (!_ready) return;
        Wake();
        _ragdolling = false;
        _slowTimer = 0f;
        // Back on her feet she is sensed by sight, not as a moving object. A held body is stamped
        // again by the chain every step, so a smash on the chain still makes noise.
        Disturbance.Clear(transform);
        EndHold();
        if (!_live) return;
        _live = false;

        _limbs.Clear();
        Carry(false);
        SetBones(false);

        // She gets up where her body lies, on whatever is under her pelvis (or under the placement, at the pelvis's height).
        Vector3 pelvis = _pelvis.position;
        Vector3 over = position.HasValue ? new Vector3(position.Value.x, pelvis.y, position.Value.z) : pelvis;
        Vector3 standAt = StandingPointOver(over);

        Vector3 forward = facing.HasValue ? facing.Value * Vector3.forward : transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        Quaternion upright = Quaternion.LookRotation(forward.normalized, Vector3.up);

        transform.SetPositionAndRotation(standAt, upright);
        _root.position = standAt;
        _root.rotation = upright;
        _root.linearVelocity = Vector3.zero;
        _root.angularVelocity = Vector3.zero;
        _root.mass = TotalMass;
        _root.interpolation = _rootInterpolation;
        for (int i = 0; i < _standing.Length; i++) _standing[i].enabled = _standingEnabled[i];

        _animator.enabled = true;
        _animator.Update(0f);   // poses the bones now, so the mesh doesn't flash its ragdoll pose for a frame
    }

    private Vector3 StandingPointOver(Vector3 over)
    {
        int count = Physics.RaycastNonAlloc(over + Vector3.up * GroundProbeLift, Vector3.down, GroundHits,
                                            GroundProbeLift + GroundProbeDepth, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (count == GroundHits.Length)
            Debug.LogWarning($"{name}: {count} or more colliders lie under their pelvis, so they may be stood on the wrong one.", this);
        // Their own limbs are solid by now, and taken for the ground they stood a grabbed enemy a metre up on their own thighs.
        float ground = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
            if (!GroundHits[i].transform.IsChildOf(transform)) ground = Mathf.Max(ground, GroundHits[i].point.y);
        if (float.IsNegativeInfinity(ground)) ground = over.y;
        return new Vector3(over.x, ground + _rootAboveFeet, over.z);
    }

    private void FixedUpdate()
    {
        if (_held)
        {
            HoldLimbs();
            _limbs.FreeCaught();
            return;
        }
        if (!_ragdolling) return;

        SetCalm(AllSlowerThan(_calmSpeed));
        // A bouncing body passes through near-zero speed at the top of each bounce, so slowness must last.
        _slowTimer = AllSlow() ? _slowTimer + Time.fixedDeltaTime : 0f;
        _limbs.FreeCaught();
    }

    private void OnEnable() => StartCoroutine(AfterEachStep());

    private IEnumerator AfterEachStep()
    {
        var step = new WaitForFixedUpdate();
        while (true)
        {
            yield return step;
            AfterPhysics();
        }
    }

    // Internal for the tests: edit mode runs no coroutines.
    internal void AfterPhysics()
    {
        if (_ready && _live && !_resting) _limbs.Mend(rootRides: !_held);
    }

    private bool AllSlowerThan(float speed)
    {
        float limit = speed * speed;
        foreach (Rigidbody bone in _bones)
            if (bone.linearVelocity.sqrMagnitude > limit) return false;
        return true;
    }

    // Calm, the bones bleed off what's left of their spin: a limb rocking inside its joint's limits or a head rolling on
    // the floor had nothing to stop it at the Wizard's damping, and the body never settled. Moving again (a hit, a
    // shove, a new throw), they get their own damping back.
    private void SetCalm(bool calm)
    {
        if (calm == _calm) return;
        _calm = calm;
        for (int i = 0; i < _bones.Length; i++) _bones[i].angularDamping = calm ? _calmAngularDamping : _boneDamping[i];
    }

    // Every bone, not just the pelvis: a limb still swinging means the body hasn't settled.
    private bool AllSlow()
    {
        float linear = _settleSpeed * _settleSpeed;
        float angular = _settleAngularSpeed * _settleAngularSpeed;
        foreach (Rigidbody bone in _bones)
            if (bone.linearVelocity.sqrMagnitude > linear || bone.angularVelocity.sqrMagnitude > angular) return false;
        return true;
    }

    // The bones take the body over from the Animator and the root's capsule.
    private void GoLive()
    {
        Wake();
        // Let go from the chain: the body is already live, and goes through the whole hand-over to the bones.
        if (_held)
        {
            EndHold();
            _live = false;
        }
        if (_live) return;
        _live = true;

        _animator.enabled = false;
        foreach (Collider collider in _standing) collider.enabled = false;
        SetBones(true);

        float total = TotalMass;
        for (int i = 0; i < _bones.Length; i++) _bones[i].mass = total * (1f - RootShare) * _shares[i];
        _root.mass = total * RootShare;
        // An interpolated root moves the bones under it between physics steps, shaking the whole body.
        _root.interpolation = RigidbodyInterpolation.None;
        Carry(true);
    }

    // Back from rest: solid and simulated again. Every way of moving the body starts here.
    private void Wake()
    {
        if (!_resting) return;
        _resting = false;
        foreach (Collider collider in _boneColliders) collider.isTrigger = false;
        _root.constraints = _rootConstraints;
        SetBones(true);
    }

    private void SetBones(bool live)
    {
        for (int i = 0; i < _bones.Length; i++)
        {
            Rigidbody bone = _bones[i];
            if (live)
            {
                bone.isKinematic = false;
                // A knocked-down body is fast enough to tunnel through a wall on discrete detection.
                bone.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            }
            else
            {
                bone.collisionDetectionMode = _boneModes[i];
                bone.isKinematic = true;
            }
        }
        foreach (Collider collider in _boneColliders) collider.enabled = live;
    }

    private void SetVelocity(Vector3 velocity)
    {
        _root.linearVelocity = velocity;
        foreach (Rigidbody bone in _bones) bone.linearVelocity = velocity;
    }

    // A joint carries the root on the pelvis, so the camera, the AI and the grab point, which follow
    // the root, follow the body. Held on the chain, it lets go: the root leads and the body hangs from it.
    private void Carry(bool on)
    {
        if (_carry == null)
        {
            _carry = gameObject.AddComponent<ConfigurableJoint>();
            _carry.connectedBody = _pelvis;
            // Unity starts a new joint's anchor off the origin, which held the root a metre under the pelvis.
            _carry.anchor = Vector3.zero;
            _carry.autoConfigureConnectedAnchor = false;
            _carry.connectedAnchor = Vector3.zero;
            _carry.angularXMotion = ConfigurableJointMotion.Free;
            _carry.angularYMotion = ConfigurableJointMotion.Free;
            _carry.angularZMotion = ConfigurableJointMotion.Free;
        }

        // On the pelvis itself: kept at its standing offset, a body lying down would carry the root under the floor.
        if (on) _root.position = _pelvis.position;
        ConfigurableJointMotion motion = on ? ConfigurableJointMotion.Locked : ConfigurableJointMotion.Free;
        _carry.xMotion = motion;
        _carry.yMotion = motion;
        _carry.zMotion = motion;
    }
}
