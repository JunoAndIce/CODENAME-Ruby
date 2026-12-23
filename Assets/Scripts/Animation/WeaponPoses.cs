using System;
using UnityEngine;

/// <summary>
/// How one type of weapon is held while it isn't aimed. Data, so a new gun is a new asset (or shares one) and never code:
/// the gun's prefab names its asset on a HeldWeapon, and CharacterAnimator puts the gun hand and the barrel where it says.
/// Aiming needs no pose: the arm reaches out along the aim with the barrel level.
/// </summary>
[CreateAssetMenu(menuName = "Ruby/Weapon Poses")]
public class WeaponPoses : ScriptableObject
{
    /// <summary>Where the gun hand is and where the barrel points, in the model's own space.</summary>
    [Serializable]
    public struct Carry
    {
        [Tooltip("Where the gun hand rests: right, up from the feet, forward, in metres.")]
        public Vector3 Hand;
        [Tooltip("Where the barrel points, in degrees: X down from level (90 is at the floor), Y to the right of ahead, Z rolls the gun over.")]
        public Vector3 Barrel;
        [Tooltip("How firmly the hand keeps to its place. Lower lets more of the clip's own arm swing through, so a walk doesn't look stiff; too low and the hand swings into the leg.")]
        [Range(0f, 1f)] public float ArmWeight;

        /// <summary>From one carry to another, share of the way.</summary>
        public static Carry Blend(Carry from, Carry to, float share) => new()
        {
            Hand = Vector3.Lerp(from.Hand, to.Hand, share),
            Barrel = Quaternion.Slerp(Quaternion.Euler(from.Barrel), Quaternion.Euler(to.Barrel), share).eulerAngles,
            ArmWeight = Mathf.Lerp(from.ArmWeight, to.ArmWeight, share),
        };
    }

    [Tooltip("Which of the animation set's slots a character holding this plays.")]
    [SerializeField] private WeaponHold _hold = WeaponHold.Pistol;
    [Tooltip("Calm: on patrol, at their post.")]
    [SerializeField] private Carry _atEase = new() { Hand = new Vector3(0.3f, 0.8f, 0.08f), Barrel = new Vector3(75f, 0f, 0f), ArmWeight = 0.7f };
    [Tooltip("Expecting trouble with the gun down: searching, running in, reloading.")]
    [SerializeField] private Carry _ready = new() { Hand = new Vector3(0.2f, 1f, 0.35f), Barrel = new Vector3(35f, 0f, 0f), ArmWeight = 1f };

    public WeaponHold Hold => _hold;
    public Carry AtEase => _atEase;
    public Carry Ready => _ready;
}
