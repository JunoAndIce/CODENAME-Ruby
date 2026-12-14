# Matched Get-Ups Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Officers rise with the get-up clip that fits how their body landed, placed and turned so the clip starts
where the body lies, easing out of the ragdoll pose instead of snapping.

**Architecture:** Build Controller bakes each Get Ups clip's frame-0 humanoid body rotation and position (and a
mirrored copy) into the `CharacterAnimationSet`. At recovery, `CharacterAnimator` reads the ragdoll's body
orientation, picks the closest start, returns a placement that `RagdollState` hands to a new
`IRagdollBody.Recover(position, facing)`, and blends the bones from the captured ragdoll pose. Ruby.Core and
Ruby.Animation stay unaware of each other; Ruby.Game joins them.

**Tech Stack:** Unity 6000.5.10f1, C# 9, Humanoid Mecanim (`HumanPoseHandler`, `AnimationUtility` editor curves
`RootQ.*`/`RootT.*`), the project's assemblies.

**Spec:** `docs/specs/2026-11-25-matched-get-ups.md`

## Global Constraints

- No namespaces. Private serialized fields `[SerializeField] private T _name` exposed by expression-bodied properties.
- Ruby.Animation and Ruby.Core never reference each other or Ruby.Game.
- Animation clips are data: the officer set gains `SleepGround01 - Up` by an edit to the set and a rebuild, never code.
- No silent fallbacks: a get-up that can't be matched says why (`Debug.LogWarning`, once per character) and is picked at random as today.
- Match Slack 15°; Get Up Blend 0.3 s (on the set); mirrors on by default (set toggle Mirror Get Ups).
- Enemies are they/them in comments, logs and tooltips. Comments explain why.
- Playtest chatter through `DebugLog.Info` under `RUBY_DEBUG_LOGS` (say so: compile_check doesn't compile it).
- No tests exist: verification is `python tools/compile_check.py` (exit 0, "compile-check: OK"), Editor evals, and Play. Check `EditorApplication.isPlaying` in its own call before any recompile or Play toggle.
- Don't patch `.unity`/`.prefab` YAML; assigning a field on a prefab is the user's Inspector work.
- Commit only on the user's okay; commit each asset's `.meta` with it.

## Review Focus

1. Knocked down again mid-blend (stance back to Frozen): the blend must stop at once, never writing bones over a live ragdoll.
2. The set's Get Ups edited without a rebuild (bake count or clips don't match the controller's variants): warned once, random pick, no index out of range.
3. An officer whose `CharacterAnimator` has no Animation Set assigned, or a model without a `CharacterAnimator`: warned once, rises as before.
4. Dead, or grabbed mid-tumble (`RagdollState.Exit`): plain `Recover()` as today, no match, no blend.
5. A body settled against a wall: the placement shift (≤ 0.15 m) must not leave the capsule inside the wall (physics depenetration is acceptable; a stuck officer is not).

---

### Task 1: Bake each get-up's start, with mirrors, and add the second back clip

**Files:**
- Modify: `Assets/Scripts/Animation/CharacterAnimationSet.cs`
- Modify: `Assets/Scripts/Animation/CharacterAnimator.cs` (state-name helper only)
- Modify: `Assets/Scripts/Animation/Editor/CharacterControllerBuilder.cs`
- Modify: `Assets/Scripts/Animation/Editor/CharacterAnimationSetEditor.cs`
- Data: `Assets/Animations/Enemy Animation Set.asset` and its controller (via the Editor, then Build Controller)

**Interfaces:**
- Produces, in `CharacterAnimationSet.cs`:
  - `[Serializable] public struct GetUpStart { public AnimationClip Clip; public bool Mirrored; public Quaternion BodyRotation; public Vector3 BodyPosition; }` — one per get-up *state*, in variant order; rotation and position in the character's own space, position normalised (the clip's `RootT`, multiply by `Animator.humanScale`).
  - `[SerializeField] private bool _mirrorGetUps = true;` → `public bool MirrorGetUps`
  - `[SerializeField, Min(0f)] private float _getUpBlend = 0.3f;` → `public float GetUpBlend`
  - `[SerializeField, HideInInspector] private GetUpStart[] _getUpStarts` → `public GetUpStart[] GetUpStarts`
  - `public void SetGetUpStarts(GetUpStart[] starts)` (Build Controller's only; marks the asset dirty is the builder's job)
  - `public bool GetUpStartsCurrent` — true when `_getUpStarts` holds exactly the non-null `_getUps` in order, each followed by its mirror when `_mirrorGetUps`.
- Produces, in `CharacterAnimator.cs`: `public static string GetUpStateName(int clip, bool mirrored)` → `"Get Up 1"`, `"Get Up 1 Mirrored"` (replaces `GetUpStateName(int)`). Variant index = position in `GetUpStarts`; `GetUpVariants`'s default = its length.

- [ ] **Step 1:** Add the struct, fields, tooltips (why, not what) and members above to `CharacterAnimationSet`.
- [ ] **Step 2:** In `CharacterControllerBuilder`, build the starts list from `GetUpClips(set)`: for each clip read `RootQ.x/y/z/w` and `RootT.x/y/z` at t = 0 with `AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), name))`. A clip missing those curves (not Humanoid) is left out with a `LogWarning` naming it. The mirror of a start: rotation `(x, -y, -z, w)`, position `(-x, y, z)`. Write it with `set.SetGetUpStarts`, `EditorUtility.SetDirty(set)`.
- [ ] **Step 3:** `AddGetUps` makes one state per start, named `GetUpStateName(clip, mirrored)`, `state.mirror = start.Mirrored`, scrubbed by `GetUpTime` as now, entered on GettingUp with `GetUpVariant Equals <index>`. Get-up entry transitions have duration 0 (the bone blend eases in, Task 2). `GetUpVariants`'s default = the starts' count.
- [ ] **Step 4:** In `CharacterAnimationSetEditor`, when `!GetUpStartsCurrent` show a warning HelpBox: the Get Ups changed since the last Build Controller, so officers get up from a random clip until it's rebuilt.
- [ ] **Step 5:** Run `python tools/compile_check.py`. Expected: `compile-check: OK`.
- [ ] **Step 6:** Not playing (own call), recompile the Editor, append `HumanM@SleepGround01 - Up` to the officer set's `_getUps` through `SerializedObject`, run `CharacterControllerBuilder.Build(set)`. Eval: print each `GetUpStarts` entry (clip, mirrored, `BodyRotation * Vector3.up`, `* Vector3.forward`) and the controller's Base Layer get-up states. Expected: 8 entries, 4 clips × (plain, mirrored); `Knockdown01 - StandUp` up ≈ (0.05, 0, -1), fwd ≈ (0.12, 0.99, 0.01); its mirror up ≈ (-0.05, 0, -1); states `Get Up 1` … `Get Up 4 Mirrored` with `mirror` set on the four mirrored; `GetUpVariants` default 8; `GetUpStartsCurrent` true.
- [ ] **Step 7:** Commit on the user's okay: `Bake each get-up's starting pose, with mirrors` (set, controller, scripts, `.meta`s untouched unless new).

### Task 2: Match the landed pose, place the officer, blend out of the ragdoll

**Files:**
- Modify: `Assets/Scripts/Core/IRagdollBody.cs`, `Assets/Scripts/Core/SkeletonRagdollBody.cs`
- Modify: `Assets/Scripts/Animation/CharacterAnimator.cs`
- Modify: `Assets/Scripts/States/RagdollState.cs`, `Assets/Scripts/EnemyController.cs`
- Modify: `docs/architecture/animation.md`, `docs/architecture/impact-and-ragdolls.md`

**Interfaces:**
- Consumes: Task 1's `GetUpStart`, `GetUpStarts`, `GetUpStartsCurrent`, `GetUpBlend`, `GetUpStateName(int, bool)`.
- Produces:
  - `IRagdollBody.Recover(Vector3 position, Quaternion facing)` — stands up at `position`'s x and z on the ground the existing probe finds under it, turned to `facing`'s yaw. `Recover()` keeps today's placement (pelvis, root's yaw). Implement both through one private method in `SkeletonRagdollBody`.
  - `CharacterAnimator`: `[SerializeField] private CharacterAnimationSet _animationSet;` (tooltip: the set its controller was built from; get-ups are matched from its baked starts) and `public bool TryPlaceGetUp(out Vector3 position, out Quaternion facing)`.
  - `EnemyController.Pose` (`CharacterAnimator`, found in children in `Awake`; a missing one warns once there).

- [ ] **Step 1: The ragdoll's placement.** Add the overload to `IRagdollBody` and `SkeletonRagdollBody` as above. `PlayerController`'s two `Recover()` calls are untouched.
- [ ] **Step 2: `TryPlaceGetUp`.** Returns false, with a `LogWarning` once per character naming why, when the Animator isn't Humanoid, `_animationSet` is null, `!GetUpStartsCurrent`, or the starts' count ≠ the controller's `GetUpVariants`. Otherwise:
  - Landed body: `HumanPoseHandler(avatar, transform).GetHumanPose` → `landed = transform.rotation * pose.bodyRotation`; the landed centre is the Hips bone's world position.
  - For each start: `yaw` = the twist about world up of `landed * Quaternion.Inverse(start.BodyRotation)` (swing-twist: normalise `(0, y, 0, w)`; when that is degenerate take the yaw of `(landed * Inverse(start)) * Vector3.forward` flattened). Cost = `Quaternion.Angle(yaw * start.BodyRotation, landed)`.
  - Pick at random among the starts within `MatchSlack = 15f` of the best. Store it as the pending variant.
  - `facing = yaw`; `position = hips − yaw * (flat start.BodyPosition × _animator.humanScale)`.
  - Capture every non-null `HumanBodyBones` bone's world rotation, and the Hips' world position, sorted by hierarchy depth (parents first: `UpperChest` comes late in the enum but is a parent); note the capture time.
  - Set the model's local rotation to identity, since the model's facing is this component's business and the root is about to turn to `facing`.
  - With `RUBY_DEBUG_LOGS`, `DebugLog.Info` the pick (state name, cost) and the runner-up.
- [ ] **Step 3: The pending variant.** In `UpdateGetUp`, on the GettingUp edge use the pending variant if one is set (then clear it), else `Random.Range` as today.
- [ ] **Step 4: The blend.** Add `LateUpdate` (runs after the Animator; the component is already `DefaultExecutionOrder(100)`): while the stance is GettingUp and less than `GetUpBlend` has passed since the capture, `w` = smoothstep of elapsed / blend; set each captured bone's world rotation `Slerp(captured, animated, w)` in the sorted order, and the Hips' position `Lerp`. Any other stance ends the blend at once and drops the capture (Review Focus 1).
- [ ] **Step 5: Gizmo.** `OnDrawGizmosSelected` draws the last landed spine (Hips to Head) and the placement's facing, as long as the last get-up is under 2 s old.
- [ ] **Step 6: The game.** `EnemyController.Pose` as above. In `RagdollState.FixedTick`, where it recovers: `if (Enemy.Pose != null && Enemy.Pose.TryPlaceGetUp(out Vector3 at, out Quaternion facing)) Enemy.RagdollBody.Recover(at, facing); else Enemy.RagdollBody.Recover();`. `Relaunch` and `Exit` keep `Recover()`.
- [ ] **Step 7: Docs.** In `animation.md`, rewrite the "Get-ups are varied and random" bullet: baked starts and mirrors, the match and Match Slack, the placement, the blend, the stale-bake and unassigned-set warnings, the officer clips (four, from back ×2, front, sitting; no from-side clip in the pack). In `impact-and-ragdolls.md`, the get-up sentence: the matched clip, the placement through `Recover(position, facing)`.
- [ ] **Step 8:** Run `python tools/compile_check.py` (note: `RUBY_DEBUG_LOGS` code isn't compiled by it). Expected: `compile-check: OK`.
- [ ] **Step 9: Inspector (the user's).** Assign `Enemy Animation Set` to `CharacterAnimator → Animation Set` on the officer prefab's model. Tell the user; don't patch the prefab.
- [ ] **Step 10: Play.** Not playing (own call), recompile, enter Play with `RUBY_DEBUG_LOGS` on if it already is. Knock the range officers down several times (impulse launches in different directions, as in the earlier get-up probe) and read each: the picked state, its cost, the root's yaw vs the landed spine, and `GetUpProgress` reaching 1. Expected: face-down landings pick `Get Up 2`/`Get Up 2 Mirrored` (`Prone01-End`), face-up ones a back clip, costs mostly under ~40°, no warnings, no officer stuck. Knock one down again during the first 0.3 s of a rise (Review Focus 1): no errors, the ragdoll tumbles freely. Capture the game view at a rise's start for the user.
- [ ] **Step 11:** Commit on the user's okay: `Get officers up from the pose they landed in`.
