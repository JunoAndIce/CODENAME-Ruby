using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Builds a character's Animator Controller from its CharacterAnimationSet, so its parameters
/// always match what CharacterAnimator writes and no one wires blend trees by hand. Rebuilding
/// refills the same asset, keeping its GUID, so the prefabs that use it stay wired.
/// </summary>
public static class CharacterControllerBuilder
{
    private const float TransitionTime = 0.15f;

    private static (string name, DirectionalClips clips, AnimStance stance, WeaponHold weapon)[] Directional(CharacterAnimationSet set) => new[]
    {
        ("Rest Unarmed", set.RestUnarmed, AnimStance.Rest, WeaponHold.None),
        ("Rest Pistol", set.RestPistol, AnimStance.Rest, WeaponHold.Pistol),
        ("Run Unarmed", set.RunUnarmed, AnimStance.Run, WeaponHold.None),
        ("Run Pistol", set.RunPistol, AnimStance.Run, WeaponHold.Pistol),
        ("Aim Pistol", set.AimPistol, AnimStance.Aim, WeaponHold.Pistol),
    };

    [MenuItem("Assets/Ruby/Build Character Controller")]
    private static void BuildSelected()
    {
        foreach (CharacterAnimationSet set in Selection.GetFiltered<CharacterAnimationSet>(SelectionMode.Assets)) Build(set);
    }

    [MenuItem("Assets/Ruby/Build Character Controller", true)]
    private static bool CanBuildSelected() => Selection.GetFiltered<CharacterAnimationSet>(SelectionMode.Assets).Length > 0;

    public static AnimatorController Build(CharacterAnimationSet set)
    {
        string setPath = AssetDatabase.GetAssetPath(set);
        string path = Path.Combine(Path.GetDirectoryName(setPath) ?? "Assets", set.name + " Controller.controller").Replace('\\', '/');

        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(path);
        else Clear(controller, path);

        controller.AddParameter(CharacterAnimator.MoveXParameter, AnimatorControllerParameterType.Float);
        controller.AddParameter(CharacterAnimator.MoveZParameter, AnimatorControllerParameterType.Float);
        controller.AddParameter(CharacterAnimator.TurnParameter, AnimatorControllerParameterType.Float);
        controller.AddParameter(CharacterAnimator.StanceParameter, AnimatorControllerParameterType.Int);
        controller.AddParameter(CharacterAnimator.WeaponParameter, AnimatorControllerParameterType.Int);
        controller.AddParameter(CharacterAnimator.BeatParameter, AnimatorControllerParameterType.Int);
        controller.AddParameter(CharacterAnimator.BeatTimeParameter, AnimatorControllerParameterType.Float);
        GetUpStart[] getUps = BakeGetUpStarts(set);
        controller.AddParameter(CharacterAnimator.GetUpVariantParameter, AnimatorControllerParameterType.Int);
        controller.AddParameter(CharacterAnimator.GetUpTimeParameter, AnimatorControllerParameterType.Float);
        // Read by CharacterAnimator for how many to pick from: a count, not a value anything writes.
        controller.AddParameter(new AnimatorControllerParameter
        {
            name = CharacterAnimator.GetUpVariantsParameter,
            type = AnimatorControllerParameterType.Int,
            defaultInt = getUps.Length,
        });

        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        AnimatorState first = null;
        AnimatorState restUnarmed = null;

        foreach ((string name, DirectionalClips clips, AnimStance stance, WeaponHold weapon) in Directional(set))
        {
            if (clips == null || clips.IsEmpty) continue;

            AnimatorState state = controller.CreateBlendTreeInController(name, out BlendTree tree, 0);
            tree.name = name;
            tree.blendType = BlendTreeType.FreeformDirectional2D;
            tree.blendParameter = CharacterAnimator.MoveXParameter;
            tree.blendParameterY = CharacterAnimator.MoveZParameter;
            // Aiming, the idle cell turns on the spot when the legs catch up with the twist.
            bool turnsInPlace = stance == AnimStance.Aim && set.TurnLeft != null && set.TurnRight != null;
            AddDirections(tree, clips, turnsInPlace ? set : null);

            AddEntry(machine, state, stance, weapon);
            first ??= state;
            if (stance == AnimStance.Rest && weapon == WeaponHold.None) restUnarmed = state;
        }

        AnimatorState restrained = AddSingle(machine, "Restrained", set.Restrained, AnimStance.Restrained);
        AnimatorState getUp = AddGetUps(machine, getUps);
        first ??= restrained ?? getUp;

        AnimatorState start = restUnarmed ?? first;
        if (start != null) machine.defaultState = start;
        else Debug.LogWarning($"{set.name} has no clips in any slot, so its controller has no states. Fill the slots and build again.", set);

        // The IK pass runs CharacterAnimator.OnAnimatorIK: the spine's twist and the gun arm.
        AnimatorControllerLayer[] layers = controller.layers;
        layers[0].iKPass = true;
        controller.layers = layers;

        // Before the grip, so the hand still closes round the gun over a beat.
        AddBeats(controller, set);
        AddGrip(controller, set);

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        EditorGUIUtility.PingObject(controller);
        return controller;
    }

    // Positions match Ruby's hand-built tree: diagonals at 0.7, not normalised. Given turns, the
    // idle cell is a blend on Turn instead: left at -1, standing at 0, right at 1.
    private static void AddDirections(BlendTree tree, DirectionalClips clips, CharacterAnimationSet turns)
    {
        void Add(AnimationClip clip, float x, float z)
        {
            if (clip != null) tree.AddChild(clip, new Vector2(x, z));
        }

        if (turns != null)
        {
            BlendTree turn = tree.CreateBlendTreeChild(Vector2.zero);
            turn.name = tree.name + " Turn";
            turn.blendType = BlendTreeType.Simple1D;
            turn.blendParameter = CharacterAnimator.TurnParameter;
            turn.useAutomaticThresholds = false;
            turn.AddChild(turns.TurnLeft, -1f);
            if (clips.Idle != null) turn.AddChild(clips.Idle, 0f);
            turn.AddChild(turns.TurnRight, 1f);
        }
        else
        {
            Add(clips.Idle, 0f, 0f);
        }
        Add(clips.Forward, 0f, 1f);
        Add(clips.ForwardRight, 0.7f, 0.7f);
        Add(clips.Right, 1f, 0f);
        Add(clips.BackwardRight, 0.7f, -0.7f);
        Add(clips.Backward, 0f, -1f);
        Add(clips.BackwardLeft, -0.7f, -0.7f);
        Add(clips.Left, -1f, 0f);
        Add(clips.ForwardLeft, -0.7f, 0.7f);
    }

    // A layer over the base, masked to the gun hand, holding the grip pose. Its weight starts at 0:
    // CharacterAnimator closes it while the character holds a weapon and opens it when unarmed. An
    // empty "open" state can't stand in for that, since an empty state writes the hand's default pose.
    private static void AddGrip(AnimatorController controller, CharacterAnimationSet set)
    {
        if (set.Grip == null) return;
        if (set.GripMask == null)
        {
            Debug.LogWarning($"{set.name} has a Grip clip but no Grip Mask, so the grip would cover the whole body. Add the gun hand's mask and build again.", set);
            return;
        }

        controller.AddLayer(CharacterAnimator.GripLayer);
        AnimatorControllerLayer[] layers = controller.layers;
        AnimatorControllerLayer grip = layers[layers.Length - 1];
        grip.avatarMask = set.GripMask;
        grip.blendingMode = AnimatorLayerBlendingMode.Override;
        grip.defaultWeight = 0f;
        controller.layers = layers;

        AnimatorState state = grip.stateMachine.AddState(CharacterAnimator.GripLayer);
        state.motion = set.Grip;
        grip.stateMachine.defaultState = state;
    }

    // Two layers over the base, each opened by CharacterAnimator while a beat with a state on it runs: Beat, full
    // body, for the beats that plant the feet, and Beat Upper, under the set's upper-body mask, for the Draw, which
    // plays over legs still coasting. Each state is scrubbed by BeatTime (the beat's progress), not played, so any
    // clip fills the beat's tuned length. An empty slot is left out, like every other slot.
    private static void AddBeats(AnimatorController controller, CharacterAnimationSet set)
    {
        AnimBeat[] full = { AnimBeat.Notice, AnimBeat.Lose, AnimBeat.StandDown, AnimBeat.Confused };
        // An IK pass, so the aimed arm and the look survive the override (CharacterAnimator.OnAnimatorIK).
        AddBeatLayer(controller, set, CharacterAnimator.BeatLayer, null, full, true);

        if (set.Draw == null) return;
        if (set.UpperBodyMask == null)
        {
            Debug.LogWarning($"{set.name} has a Draw clip but no Upper Body Mask, so the draw would cover the legs and freeze them mid-stride. The Draw is left out: add the mask and build again.", set);
            return;
        }
        // No IK pass: the draw clip owns the arm, which the carry pose would otherwise hold in place.
        AddBeatLayer(controller, set, CharacterAnimator.BeatUpperLayer, set.UpperBodyMask, new[] { AnimBeat.Draw }, false);
    }

    private static void AddBeatLayer(AnimatorController controller, CharacterAnimationSet set, string layerName, AvatarMask mask, AnimBeat[] beats, bool ikPass)
    {
        bool any = false;
        foreach (AnimBeat beat in beats) any |= set.BeatClip(beat) != null;
        if (!any) return;

        controller.AddLayer(layerName);
        AnimatorControllerLayer[] layers = controller.layers;
        AnimatorControllerLayer layer = layers[layers.Length - 1];
        layer.avatarMask = mask;
        layer.blendingMode = AnimatorLayerBlendingMode.Override;
        layer.defaultWeight = 0f;
        layer.iKPass = ikPass;
        controller.layers = layers;

        AnimatorStateMachine machine = layer.stateMachine;
        foreach (AnimBeat beat in beats)
        {
            AnimationClip clip = set.BeatClip(beat);
            if (clip == null) continue;
            AnimatorState state = machine.AddState(CharacterAnimator.BeatStateName(beat));
            state.motion = clip;
            state.timeParameterActive = true;
            state.timeParameter = CharacterAnimator.BeatTimeParameter;
            machine.defaultState ??= state;

            AnimatorStateTransition transition = machine.AddAnyStateTransition(state);
            transition.AddCondition(AnimatorConditionMode.Equals, (int)beat, CharacterAnimator.BeatParameter);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            // The layer's weight fades it in; a cross-fade on top would scrub two clips at once.
            transition.duration = 0f;
            transition.canTransitionToSelf = false;
        }
    }

    // Where each of the set's get-up clips starts (its humanoid body at frame 0), and each one's mirror while Mirror Get
    // Ups is on, written into the set for CharacterAnimator to match a fallen body against. A gap in the list, and a
    // clip with no humanoid body curves to read, are said and left out, so the numbering has no hole that would leave
    // a rise with no state.
    private static GetUpStart[] BakeGetUpStarts(CharacterAnimationSet set)
    {
        var starts = new List<GetUpStart>();
        AnimationClip[] listed = set.GetUps ?? System.Array.Empty<AnimationClip>();
        for (int i = 0; i < listed.Length; i++)
        {
            AnimationClip clip = listed[i];
            if (clip == null)
            {
                Debug.LogWarning($"{set.name}'s Get Ups list has an empty entry at element {i}: it is left out of the controller. Fill or remove it and build again.", set);
                continue;
            }
            if (!clip.humanMotion || !TryReadBody(clip, out Quaternion rotation, out Vector3 position))
            {
                Debug.LogWarning($"{set.name}'s get-up {clip.name} has no humanoid body curves (RootQ, RootT) to read where it starts, so it can't be matched to a fallen body: it is left out of the controller. Import it with Rig: Humanoid and build again.", set);
                continue;
            }

            starts.Add(new GetUpStart { Clip = clip, Mirrored = false, BodyRotation = rotation, BodyPosition = position });
            // Mirrored across the body's left-right plane: x flips in a position, and a rotation about y or z turns the other way.
            if (set.MirrorGetUps)
                starts.Add(new GetUpStart
                {
                    Clip = clip,
                    Mirrored = true,
                    BodyRotation = new Quaternion(rotation.x, -rotation.y, -rotation.z, rotation.w),
                    BodyPosition = new Vector3(-position.x, position.y, position.z),
                });
        }

        GetUpStart[] baked = starts.ToArray();
        set.SetGetUpStarts(baked);
        EditorUtility.SetDirty(set);
        return baked;
    }

    private static bool TryReadBody(AnimationClip clip, out Quaternion rotation, out Vector3 position)
    {
        bool ok = true;
        float Read(string property)
        {
            AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), property));
            if (curve == null)
            {
                ok = false;
                return 0f;
            }
            return curve.Evaluate(0f);
        }

        rotation = new Quaternion(Read("RootQ.x"), Read("RootQ.y"), Read("RootQ.z"), Read("RootQ.w"));
        position = new Vector3(Read("RootT.x"), Read("RootT.y"), Read("RootT.z"));
        if (ok) rotation = Quaternion.Normalize(rotation);
        return ok;
    }

    // One state per baked start, each entered on the GettingUp stance with its own variant number (CharacterAnimator
    // picks the one that best fits how the body lies) and scrubbed by GetUpTime, the rise's progress, like a beat. The
    // entry is instant: CharacterAnimator eases the bones out of the fallen pose itself, and a cross-fade from the
    // frozen state underneath would blend in a pose the body never had.
    private static AnimatorState AddGetUps(AnimatorStateMachine machine, GetUpStart[] starts)
    {
        AnimatorState first = null;
        int clip = -1;
        for (int i = 0; i < starts.Length; i++)
        {
            if (!starts[i].Mirrored) clip++;
            AnimatorState state = machine.AddState(CharacterAnimator.GetUpStateName(clip, starts[i].Mirrored));
            state.motion = starts[i].Clip;
            state.mirror = starts[i].Mirrored;
            state.timeParameterActive = true;
            state.timeParameter = CharacterAnimator.GetUpTimeParameter;
            AnimatorStateTransition transition = AddEntry(machine, state, AnimStance.GettingUp, null);
            transition.AddCondition(AnimatorConditionMode.Equals, i, CharacterAnimator.GetUpVariantParameter);
            transition.duration = 0f;
            first ??= state;
        }
        return first;
    }

    private static AnimatorState AddSingle(AnimatorStateMachine machine, string name, AnimationClip clip, AnimStance stance)
    {
        if (clip == null) return null;
        AnimatorState state = machine.AddState(name);
        state.motion = clip;
        AddEntry(machine, state, stance, null);
        return state;
    }

    // From Any State, so the game's stance and weapon pick the state wherever it is now.
    private static AnimatorStateTransition AddEntry(AnimatorStateMachine machine, AnimatorState state, AnimStance stance, WeaponHold? weapon)
    {
        AnimatorStateTransition transition = machine.AddAnyStateTransition(state);
        transition.AddCondition(AnimatorConditionMode.Equals, (int)stance, CharacterAnimator.StanceParameter);
        if (weapon.HasValue) transition.AddCondition(AnimatorConditionMode.Equals, (int)weapon.Value, CharacterAnimator.WeaponParameter);
        transition.hasExitTime = false;
        transition.hasFixedDuration = true;
        transition.duration = TransitionTime;
        transition.canTransitionToSelf = false;
        return transition;
    }

    // Empties the controller for a rebuild. Removing a state or a layer can leave its blend trees,
    // states and transitions behind as sub-assets of the controller file, so once the base layer is
    // empty, everything in the file but the controller and that layer's machine is destroyed too,
    // or every rebuild adds more.
    private static void Clear(AnimatorController controller, string path)
    {
        while (controller.parameters.Length > 0) controller.RemoveParameter(0);
        for (int i = controller.layers.Length - 1; i > 0; i--) controller.RemoveLayer(i);

        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        foreach (AnimatorStateTransition transition in machine.anyStateTransitions) machine.RemoveAnyStateTransition(transition);
        foreach (ChildAnimatorState child in machine.states) machine.RemoveState(child.state);
        foreach (ChildAnimatorStateMachine child in machine.stateMachines) machine.RemoveStateMachine(child.stateMachine);

        var orphans = new List<Object>();
        foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            if (asset != null && asset != controller && asset != machine) orphans.Add(asset);
        foreach (Object orphan in orphans) Object.DestroyImmediate(orphan, true);
    }
}
