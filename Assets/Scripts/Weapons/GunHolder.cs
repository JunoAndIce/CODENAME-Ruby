using System;
using UnityEngine;

/// <summary>
/// A hand that can hold one gun. A Gun anywhere under the character is the starting gun. It doesn't
/// decide when to shoot, where to go or how the gun is pointed: its owner does the first two, and asks
/// it to fire within the gun's range, drop, or find a loose gun; the hand's animation does the last, and
/// the gun, fixed in the palm, goes with it.
/// </summary>
public class GunHolder : MonoBehaviour
{
    [Tooltip("The palm, a child of the hand's bone, where a held gun's Grip sits: Z along the barrel, Y toward the top of the gun. Keep it outside the character's capsule, so a dropped gun doesn't start inside it.")]
    [SerializeField] private Transform _hand;

    public Gun HeldGun { get; private set; }
    public bool IsArmed => HeldGun != null;

    /// <summary>Where a held gun sits.</summary>
    public Transform Palm => _hand;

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

        // Turned off a stretched hand's axes, a gun under it is sheared out of shape.
        Vector3 scale = _hand.lossyScale;
        float largest = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        float smallest = Mathf.Min(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        if (largest - smallest > 0.01f * largest)
            Debug.LogWarning($"{name}: the Hand's scale {scale} isn't uniform, so a gun held in it is sheared out of shape. Give the Hand a uniform scale (move its mesh to a child).", this);

        // Only a Gun makes its body kinematic in a hand. A body without one falls out at start, silently.
        if (HeldGun == null && _hand.GetComponentInChildren<Rigidbody>() != null)
            Debug.LogWarning($"{name}: the Hand holds a Rigidbody with no Gun component, so it falls out at start. Add Gun to that object's prefab.", this);
    }

    // The starting gun is seated the way a picked-up one is, so there is one way to hold a gun and where the prefab's
    // happens to be placed doesn't matter. Start, not Awake: the gun reads its true size in its own Awake.
    private void Start()
    {
        if (IsArmed && _hand != null) HeldGun.Hold(_hand);
    }

    public bool PickUp(Gun gun)
    {
        if (IsArmed || gun == null || gun.IsHeld || _hand == null) return false;
        HeldGun = gun;
        gun.Hold(_hand);
        return true;
    }

    public void Drop(Vector3 velocity)
    {
        if (!IsArmed) return;
        Gun dropped = HeldGun;
        HeldGun = null;
        dropped.Drop(velocity, transform.position);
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
    /// point whichever way the gun faces: pointing it is the hand's animation's job.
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
