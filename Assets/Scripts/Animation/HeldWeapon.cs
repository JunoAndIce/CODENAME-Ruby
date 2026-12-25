using UnityEngine;

/// <summary>
/// On a gun's prefab: how characters hold it. Apart from Gun, so Weapons and Animation know nothing of each other; the
/// game reads it off the gun in a character's hand and reports it through IAnimatedCharacter.
/// </summary>
public class HeldWeapon : MonoBehaviour
{
    [Tooltip("How this type of weapon is carried. Guns held the same way share one.")]
    [SerializeField] private WeaponPoses _poses;

    public WeaponPoses Poses => _poses;

    private void Awake()
    {
        if (_poses == null)
            Debug.LogError($"{name}: HeldWeapon has no Poses, so whoever holds it is animated as if unarmed. Assign a Weapon Poses asset.", this);
    }
}
