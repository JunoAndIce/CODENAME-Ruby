using System;
using UnityEngine;

/// <summary>One way of moving: standing still, and each of the eight directions.</summary>
[Serializable]
public class DirectionalClips
{
    public AnimationClip Idle;
    public AnimationClip Forward;
    public AnimationClip ForwardRight;
    public AnimationClip Right;
    public AnimationClip BackwardRight;
    public AnimationClip Backward;
    public AnimationClip BackwardLeft;
    public AnimationClip Left;
    public AnimationClip ForwardLeft;

    public bool IsEmpty => Idle == null && Forward == null && ForwardRight == null && Right == null && BackwardRight == null
                           && Backward == null && BackwardLeft == null && Left == null && ForwardLeft == null;
}

/// <summary>
/// Where a get-up clip starts: the humanoid body's rotation and position at its first frame, in the character's own
/// space (the clip's RootQ and RootT; the position is normalised, so it is scaled by the Animator's humanScale). One
/// per get-up state, mirrors included, in the order CharacterAnimator numbers them. Baked by Build Controller, since
/// a clip's curves can only be read in the editor, and compared at runtime with how a fallen body lies.
/// </summary>
[Serializable]
public struct GetUpStart
{
    public AnimationClip Clip;
    public bool Mirrored;
    public Quaternion BodyRotation;
    public Vector3 BodyPosition;
}

/// <summary>
/// A character's animations, one slot per moment. Real animations replace the stand-ins here, and
/// Build Controller turns the set into the character's Animator Controller, so swapping a clip
/// never touches code. An empty slot is simply left out of the controller.
/// </summary>
[CreateAssetMenu(menuName = "Ruby/Character Animation Set")]
public class CharacterAnimationSet : ScriptableObject
{
    // Each directional slot's field label is its state's name in the controller.
    [Header("Moving")]
    [SerializeField] private DirectionalClips _restUnarmed = new();
    [SerializeField] private DirectionalClips _restPistol = new();
    [SerializeField] private DirectionalClips _runUnarmed = new();
    [SerializeField] private DirectionalClips _runPistol = new();
    [SerializeField] private DirectionalClips _aimPistol = new();

    [Header("In place")]
    [Tooltip("Turning on the spot while aiming, once the upper body's twist runs out. Feet only: a clip that turns the body itself (a turn baked into the pose) adds its own turn on top of the model's, and snaps it away when the feet settle, so the legs jump. Leave empty rather than use one.")]
    [SerializeField] private AnimationClip _turnLeft;
    [SerializeField] private AnimationClip _turnRight;
    [Tooltip("Held on the chain. An enemy on the chain hangs limp with their Animator off, so this plays only for a character held standing.")]
    [SerializeField] private AnimationClip _restrained;
    [Tooltip("Getting up off the floor after a fall, from lying or sitting to standing. Each get-up plays one of these at random, so a room of officers knocked flat doesn't rise in one motion. Scrubbed across the character's tuned Get Up Time, so clips of different lengths all end as they move off. Empty: they stand in their stance for it.")]
    [SerializeField] private AnimationClip[] _getUps = Array.Empty<AnimationClip>();
    [Tooltip("Adds a mirrored copy of each get-up, so a body lying turned to the left or the right has a rise that starts that way, and two officers who land alike can rise opposite ways. Off for a clip pack whose get-ups don't mirror well (a hand that must land on one side).")]
    [SerializeField] private bool _mirrorGetUps = true;
    [Tooltip("Seconds the bones take to ease out of the fallen body's pose into the get-up clip. Without it the body snaps from how it lay to the clip's first frame.")]
    [SerializeField, Min(0f)] private float _getUpBlend = 0.3f;
    // Written by Build Controller, read to match a fallen body to a get-up: not for hand editing.
    [SerializeField, HideInInspector] private GetUpStart[] _getUpStarts = Array.Empty<GetUpStart>();

    [Header("Beats")]
    [Tooltip("Drawing on first sight of the target. Upper body only, under Upper Body Mask, so the legs coast to a stop beneath it. Scrubbed across the character's tuned Draw Time. Empty: they hold their stance while they turn.")]
    [SerializeField] private AnimationClip _draw;
    [Tooltip("Stopping to take in something before going to check it. Scrubbed across the tuned Notice Time (or Distraction Time mid-search). Empty: they hold their stance while they turn.")]
    [SerializeField] private AnimationClip _notice;
    [Tooltip("Holding the gun on where the target was last seen, before searching. Scrubbed across the tuned Lose Time. Empty: they hold their stance while they turn.")]
    [SerializeField] private AnimationClip _lose;
    [Tooltip("The gesture at the end of a search that found nothing. Scrubbed across the tuned Stand Down Time. Empty: they hold their stance.")]
    [SerializeField] private AnimationClip _standDown;
    [Tooltip("Standing puzzled on arriving where something happened and finding nothing there, before searching or standing down. Scrubbed across the tuned Confused Time. Empty: they hold their stance.")]
    [SerializeField] private AnimationClip _confused;
    [Tooltip("Limits the Draw to the upper body (spine up), so the legs keep moving under it. Without it a Draw clip is left out of the controller, with a warning.")]
    [SerializeField] private AvatarMask _upperBodyMask;

    [Header("Holding a weapon")]
    [Tooltip("A hand pose closed around the weapon, laid over the gun hand while the character holds one.")]
    [SerializeField] private AnimationClip _grip;
    [Tooltip("Limits the grip to the gun hand: the right hand's mask for officers, the left's for Ruby.")]
    [SerializeField] private AvatarMask _gripMask;

    public DirectionalClips RestUnarmed => _restUnarmed;
    public DirectionalClips RestPistol => _restPistol;
    public DirectionalClips RunUnarmed => _runUnarmed;
    public DirectionalClips RunPistol => _runPistol;
    public DirectionalClips AimPistol => _aimPistol;
    public AnimationClip TurnLeft => _turnLeft;
    public AnimationClip TurnRight => _turnRight;
    public AnimationClip Restrained => _restrained;
    public AnimationClip[] GetUps => _getUps;
    public bool MirrorGetUps => _mirrorGetUps;
    public float GetUpBlend => _getUpBlend;
    public GetUpStart[] GetUpStarts => _getUpStarts;

    /// <summary>
    /// The baked starts still describe the Get Ups list: each filled humanoid clip in order, followed by its mirror while Mirror
    /// Get Ups is on. False once the list or the toggle changes without a rebuild, and then the controller's states no
    /// longer line up with them either.
    /// </summary>
    public bool GetUpStartsCurrent
    {
        get
        {
            GetUpStart[] starts = _getUpStarts ?? Array.Empty<GetUpStart>();
            int next = 0;
            foreach (AnimationClip clip in _getUps ?? Array.Empty<AnimationClip>())
            {
                // Build Controller leaves out a gap and a clip with no humanoid body curves to read, with a warning.
                if (clip == null || !clip.humanMotion) continue;
                if (!Matches(starts, next++, clip, false)) return false;
                if (_mirrorGetUps && !Matches(starts, next++, clip, true)) return false;
            }
            return next == starts.Length;
        }
    }

    private static bool Matches(GetUpStart[] starts, int index, AnimationClip clip, bool mirrored) =>
        index < starts.Length && starts[index].Clip == clip && starts[index].Mirrored == mirrored;

    /// <summary>Build Controller's: the starts it read from the clips, one per get-up state it made.</summary>
    public void SetGetUpStarts(GetUpStart[] starts) => _getUpStarts = starts ?? Array.Empty<GetUpStart>();
    public AnimationClip Grip => _grip;
    public AvatarMask GripMask => _gripMask;
    public AnimationClip Draw => _draw;
    public AnimationClip Notice => _notice;
    public AnimationClip Lose => _lose;
    public AnimationClip StandDown => _standDown;
    public AnimationClip Confused => _confused;
    public AvatarMask UpperBodyMask => _upperBodyMask;

    /// <summary>The slot for a beat, null when it is empty or the beat is None.</summary>
    public AnimationClip BeatClip(AnimBeat beat) => beat switch
    {
        AnimBeat.Draw => _draw,
        AnimBeat.Notice => _notice,
        AnimBeat.Lose => _lose,
        AnimBeat.StandDown => _standDown,
        AnimBeat.Confused => _confused,
        _ => null,
    };
}
