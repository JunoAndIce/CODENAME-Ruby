using System;
using UnityEngine;

/// <summary>
/// A hand that can hold one gun. A Gun placed under the Hand is the starting gun. It doesn't
/// decide when to shoot or where to go: its owner does, and asks it to aim, fire within the gun's
/// range, drop, or find a loose gun.
/// </summary>
public class GunHolder : MonoBehaviour
{
    [Tooltip("Where a held gun sits. Keep it outside the character's capsule, so a dropped gun doesn't start inside it.")]
    [SerializeField] private Transform _hand;

    // The starting gun's pose in the hand, as placed in the prefab. A gun picked up later takes the
    // same pose, and Lower returns to it, so a re-armed officer holds its gun exactly as it started.
    private Vector3 _gripPosition;
    private Quaternion _gripRotation = Quaternion.identity;
    private Vector3 _gripScale = Vector3.one;
    private Vector3 _aimPoint;
    private bool _aiming;

    public Gun HeldGun { get; private set; }
    public bool IsArmed => HeldGun != null;

    private void Awake()
    {
        // Any Gun under the character is the starting gun. Gun counts itself held when a GunHolder is
        // anywhere above it, and the two must agree: a gun that's held but unknown to its holder
        // hangs there, never fired.
        HeldGun = GetComponentInChildren<Gun>();

        if (_hand == null)
        {
            Debug.LogError($"{name}: GunHolder has no Hand, so it can't hold a gun.", this);
            return;
        }
        if (HeldGun != null && !HeldGun.transform.IsChildOf(_hand))
            Debug.LogWarning($"{name}: the starting gun isn't under the Hand. It still fires, but a gun picked up later sits at the Hand, so put the starting gun there too.", this);
        if (HeldGun != null) RecordGrip(HeldGun.transform);

        // Turned off the hand's axes to aim, a gun under a non-uniformly scaled hand is sheared out of shape.
        Vector3 scale = _hand.lossyScale;
        float largest = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        float smallest = Mathf.Min(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        if (largest - smallest > 0.01f * largest)
            Debug.LogWarning($"{name}: the Hand's scale {scale} isn't uniform, so a gun aimed sideways is sheared out of shape. Give the Hand a uniform scale (move its mesh to a child) and rescale the gun under it.", this);

        // Only a Gun makes its body kinematic in a hand. A body without one falls out at start, silently.
        if (HeldGun == null && _hand.GetComponentInChildren<Rigidbody>() != null)
            Debug.LogWarning($"{name}: the Hand holds a Rigidbody with no Gun component, so it falls out at start. Add Gun to that object's prefab.", this);
    }

    public bool PickUp(Gun gun)
    {
        if (IsArmed || gun == null || gun.IsHeld || _hand == null) return false;
        HeldGun = gun;
        gun.Hold(_hand, _gripPosition, _gripRotation, _gripScale);
        return true;
    }

    // A gun directly under the hand keeps its local pose, exact at any angle. One placed elsewhere
    // under the character is measured against the hand, whose per-axis scale ratio is exact only
    // while the gun lines up with the hand's axes.
    private void RecordGrip(Transform gun)
    {
        if (gun.parent == _hand)
        {
            _gripPosition = gun.localPosition;
            _gripRotation = gun.localRotation;
            _gripScale = gun.localScale;
            return;
        }

        _gripPosition = _hand.InverseTransformPoint(gun.position);
        _gripRotation = Quaternion.Inverse(_hand.rotation) * gun.rotation;
        Vector3 hand = _hand.lossyScale, held = gun.lossyScale;
        _gripScale = new Vector3(Ratio(held.x, hand.x), Ratio(held.y, hand.y), Ratio(held.z, hand.z));
    }

    // A Hand scaled to zero on an axis would make the grip scale infinite; keep that axis as is.
    private static float Ratio(float held, float hand) => Mathf.Abs(hand) > 0.0001f ? held / hand : 1f;

    public void Drop(Vector3 velocity)
    {
        if (!IsArmed) return;
        // Lowered first: aimed off the hand's axes, a gun under a non-uniformly scaled hand is
        // sheared, and leaving the hand would set the shear as a stretched scale.
        Lower();
        Gun dropped = HeldGun;
        HeldGun = null;
        dropped.Drop(velocity, transform.position);
    }

    /// <summary>Points the held gun flat at a point. The body can face elsewhere, so a running officer still aims.</summary>
    public void AimAt(Vector3 point)
    {
        _aimPoint = point;
        _aiming = IsArmed;
    }

    // After animation: the hand the gun sits in is animated, and a turn made in FixedUpdate was
    // overwritten as the hand moved, so the gun pointed wherever the hand did.
    private void LateUpdate()
    {
        if (!_aiming || !IsArmed) return;
        Vector3 direction = _aimPoint - HeldGun.transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.0001f) HeldGun.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
    }

    /// <summary>Back to the grip's resting pose, following the hand again.</summary>
    public void Lower()
    {
        _aiming = false;
        if (IsArmed) HeldGun.transform.localRotation = _gripRotation;
    }

    public bool InRange(Vector3 point) => IsArmed && VelocityUtil.FlatDistance(transform.position, point) <= HeldGun.Range;

    /// <summary>Whether the held gun is mid-reload. Unarmed is never reloading: there's nothing to wait for.</summary>
    public bool IsReloading => IsArmed && HeldGun.IsReloading;

    /// <summary>Whether the held gun would shoot now (Gun.Ready). Unarmed is never ready.</summary>
    public bool Ready => IsArmed && HeldGun.Ready;

    /// <summary>Starts a reload on the held gun, if there is one.</summary>
    public void Reload()
    {
        if (IsArmed) HeldGun.Reload();
    }

    /// <summary>
    /// In range, fires at the point if its cooldown allows. The shot runs from the muzzle to the
    /// point whichever way the gun faces, so turning it is AimAt's job, kept apart because the
    /// owner aims out of range too.
    /// </summary>
    public bool TryFireAt(Vector3 point) => InRange(point) && HeldGun.TryFire(point, transform);

    /// <summary>The nearest loose, resting gun within radius that the caller also counts as free, or null.</summary>
    public Gun FindLooseGun(float radius, Predicate<Gun> isFree)
    {
        Gun best = null;
        float bestDistance = radius;
        foreach (Gun gun in Gun.Loose)
        {
            if (!gun.IsResting || !isFree(gun)) continue;
            float distance = VelocityUtil.FlatDistance(transform.position, gun.transform.position);
            if (distance > bestDistance) continue;
            bestDistance = distance;
            best = gun;
        }
        return best;
    }
}
