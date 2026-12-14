# Rebuild Layer 1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** In a fresh project on the `rebuild` branch, rebuild the camera, Ruby's aim and movement (on a stand-in capsule) and the path grid with its props, so they play like the old game.

**Architecture:** Four assemblies, created as they first get code: `Ruby.CameraRig` (camera, no references), `Ruby.Core` (weight and walking helpers, no references), `Ruby.Pathing` (grid and props, no references) and `Ruby.Game` (the player, referencing all three and the Input System). Pure maths is kept in `internal static` methods or small plain classes so EditMode tests can pin it; MonoBehaviours stay thin. Input is polled from `PlayerInput`'s actions by name, the one way the whole game reads input (the old project had two).

**Tech Stack:** Unity 6000.5.10f1, URP 17.5, Input System 1.20, NUnit EditMode tests, C# 9 / .NET Standard 2.1.

**Spec:** `docs/specs/2026-12-01-clean-rebuild.md` (layer 1). Behaviour spec per task: `docs/architecture/camera.md`, `movement-and-weight.md`, `pathing.md`. The old code, readable in `E:\Unity\Projects\CODENAME-Ruby` on `main`/`enemy-states-0.3`, is the reference for edge cases; never copy a file across.

## Global Constraints

- Unity 6000.5.10f1; compile with `python tools/compile_check.py` (exit 0), run from the rebuild folder.
- No namespaces. Private serialized fields as `[SerializeField] private float _name`, exposed through expression-bodied properties.
- Serialized defaults are the old game's **tuned** values (the scene's or prefab's, quoted in each task), not the old script defaults.
- Systems never reference `Ruby.Game`; they reach the game through interfaces declared in their own assembly. Serialized interface references are `MonoBehaviour` fields checked in `OnValidate`.
- No silent fallbacks: anything that can't be done as designed logs a warning or error saying why. A case the design writes a rule for is logged or noted in a tooltip, so nobody mistakes it for a fallback.
- Move and turn an interpolated Rigidbody through the Rigidbody (`MoveRotation`, velocity), never its Transform. Never write a character's velocity to push it.
- Comments explain why and name the failure they avoid. No values or history in comments.
- Nothing is written before something uses it: no knockback, rope limit, gun input, flood, A\* or jam code in this layer.
- Scene and prefab work is the user's: each task ends with an exact Inspector list, never hand-edited YAML.
- Check `isPlaying` is false in the rebuild editor before any CLI test run or recompile: the user play-tests there.
- Commit messages: imperative subject, prose body with reasoning; end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Switching control scheme mid-play** (mouse, then pad, then mouse): the pad reticle starts on the ring in the direction she was already aiming, not wherever it was left last time. Pinned in Task 3 (`StickAim.Reset`).
2. **Floors not at y = 0:** the mouse aim ray hits the plane at Ruby's own height. The old code used y = 0 and set the height afterwards, so the aim slid off on any raised floor. Pinned in Task 3 (`TryMouseAim`); listed as a difference from the old game.
3. **A cursor ray that misses the floor plane** (pointer off-window, camera edge cases): the aim keeps its last point and nothing jumps to the origin. Pinned in Task 3.
4. **Camera targets that teleport, or a cursor exactly on Ruby while peeking:** the view snaps instead of gliding across the level, and a centred cursor leaves the peeking view on her instead of swinging it to a side. Pinned in Task 2.
5. **Props that overlap, or leave while marked:** two overlapping crates, one removed, still leave the shared cells blocked; a prop disabled while marked unmarks; a prop off every grid warns once. Pinned in Task 7.

---

### Task 1: The rebuild branch and an empty project

**Files:**
- Delete on `rebuild`: `Assets/Scripts/`, `Assets/Prefabs/`, `Assets/Scenes/`, `Assets/Tests/`, `Assets/Animations/`, `Assets/ArmoryMap.asset`, `Assets/BehaviourMap.asset`, `Assets/FiringRangeMap.asset`, `Assets/ImpactRules.asset`, `Assets/StimulusRules.asset`, `Assets/WeightTable.asset`, `Assets/Readme.asset`, `Assets/TutorialInfo/`, each with its `.meta`.
- Keep: `Assets/Models/`, `Assets/Kevin Iglesias/`, `Assets/Materials/`, `Assets/Settings/`, `Assets/InputSystem_Actions.inputactions`, `ProjectSettings/`, `Packages/`, `docs/`, `tools/`.
- Modify: `CLAUDE.md` (a banner at the top only).

- [ ] **Step 1:** Commit this plan on `enemy-states-0.3` (only this file; the Pistol prefab and scene changes stay uncommitted). Then run `git worktree add ../CODENAME-Ruby-Rebuild -b rebuild` from `E:\Unity\Projects\CODENAME-Ruby`. Expected: the folder exists and `git -C ../CODENAME-Ruby-Rebuild branch --show-current` prints `rebuild`. Run `git lfs pull` there and check one `.fbx` under `Assets/Models/` is binary, not an LFS pointer.
- [ ] **Step 2:** In the rebuild folder, `git rm -r` everything in the Delete list. Expected: `git status` shows only deletions.
- [ ] **Step 3:** Put a banner at the top of `CLAUDE.md`: this branch is the clean rebuild (link the spec); most of what follows describes the old game and is the reference, not the current code; the layer in progress is named; the file is rewritten at the end of each layer. Change nothing else yet.
- [ ] **Step 4:** Commit ("Start the clean rebuild from an empty project").
- [ ] **Step 5: Check-in.** Ask the user to open `E:\Unity\Projects\CODENAME-Ruby-Rebuild` in Unity 6000.5.10f1 once (it builds `Library/`, which the compile check reads) and report any import errors. The scene list in Build Profiles still names the deleted `SampleScene`; the user removes it. Expected: the project opens with an empty Assets tree of art and settings, and the console shows no errors.

### Task 2: The camera rig

**Files:**
- Create: `Assets/Scripts/CameraRig/Ruby.CameraRig.asmdef` (no references, auto-referenced), `Assets/Scripts/CameraRig/AssemblyInfo.cs` (`InternalsVisibleTo("Ruby.Tests.EditMode")`), `Assets/Scripts/CameraRig/ICameraTarget.cs`, `Assets/Scripts/CameraRig/CameraFocus.cs`
- Create: `Assets/Tests/EditMode/Ruby.Tests.EditMode.asmdef` (Editor only, `UNITY_INCLUDE_TESTS`, nunit, references `UnityEngine.TestRunner`, `UnityEditor.TestRunner`, `Ruby.CameraRig`; later tasks add their assemblies), `Assets/Tests/EditMode/CameraFocusTests.cs`
- Rewrite: `docs/architecture/camera.md`

**Interfaces:**
- Produces: `public interface ICameraTarget { Vector3 Position { get; } Vector3 AimPoint { get; } bool WantsPeek { get; } }`
- Produces: `CameraFocus` (MonoBehaviour), with `internal void Follow(float deltaTime)` (all of `LateUpdate`'s work, called by it with `Time.deltaTime`), `internal void Bind(ICameraTarget target, Camera camera)` (what `Awake` does, callable from tests), and these pure helpers:
  - `internal static Vector2 LeadLimits(float halfHeight, float aspect, float playerMargin)`: `(halfHeight × aspect × (1 − margin), halfHeight × (1 − margin))`
  - `internal static Vector3 ClampToFrame(Vector3 lead, Vector3 right, Vector3 up, Vector2 limits)`
  - `internal static float OrthoSizeAt(float baseSize, float height, float camHeight)`

Behaviour is `camera.md`, with one change the user asked for (2026-12-01): the rig places itself and the camera in one `LateUpdate`; it leans by Lead Fraction of the aim's distance, clamped to the frame rectangle (never a radius); height scales the orthographic Size authored on the camera at Awake; a move over 5 m in a frame snaps; the lead's reach is derived each frame, never serialized. Target: its serialized field, else the first `ICameraTarget` in the scene; neither found, or no camera, logs an error and disables the rig.

**Peek is controlled by distance, not direction.** The old peek (Hotline Miami's) threw the view to the frame's edge in the cursor's direction whatever its distance, so a cursor left near Ruby still swung the view out to a side. The new peek is the normal lean with a larger fraction: `ClampToFrame(toAim × Peek Fraction)` at Peek Damping, zooming to Peek Height. A cursor near her barely moves the view; one at the screen's edge reaches the frame's edge. There is no remembered peek direction and no `PeekLead`. This goes first in the differences list.

Defaults (the scene's tuned values): Lead Fraction 0.15, Peek Fraction 0.5 (new, the user tunes it), Damping 0.15, Peek Damping 0.08, Cam Height 15, Peek Height 19, Height Damping 0.1, Player Margin 0.151. The camera's orthographic Size in the old scene is 8.5 (camera.md says 6.25 and is stale; fix the doc). `OnValidate` warns when Peek Fraction is below Lead Fraction (peeking would pull the view in).

- [ ] **Step 1: Write the failing tests** in `CameraFocusTests.cs`:
  - `LeadLimitsAreHalfTheFrameLessTheMargin`: `LeadLimits(10, 2, 0.25)` == `(15, 7.5)`.
  - `ClampToFrameClampsEachAxisSeparately`: right `(1,0,0)`, up `(0,0,1)`, limits `(15, 7.5)`; lead `(20,0,20)` → `(15,0,7.5)`; lead `(3,0,2)` unchanged.
  - `OrthoSizeScalesWithHeight`: `OrthoSizeAt(8.5, 19, 15)` == 10.7667 (± 0.001); `OrthoSizeAt(8.5, 15, 15)` == 8.5.
  - `TeleportSnapsTheView`: a `FakeTarget : ICameraTarget` (a plain class in the test file) and a camera GameObject made in the test; `Bind`, `Follow(0.016f)`, move the target 6 m, `Follow(0.016f)`; the rig's position equals the target's position plus its lead (± 0.001). Moving it 1 m instead leaves the rig short of the target.
  - `PeekWithTheAimNearTheTargetBarelyMoves`: peeking with the aim 0.5 m along +x, `Follow` until settled → the rig is 0.25 m from the target (Peek Fraction 0.5, ± 0.01). With the aim exactly on the target → the rig settles on the target.
  - `PeekLeansFurtherThanTheNormalLead`: aim 6 m along +x; settled not peeking the rig is 0.9 m out (0.15 × 6); settled peeking it is 3 m out (0.5 × 6), both ± 0.01, inside the frame limits.
  - `LeadNeverLeavesTheFrame`: aim 100 m away in eight directions, peeking and not; after settling, the target's offset from the rig is within `LeadLimits` on each screen axis.
  Tests create and `DestroyImmediate` every GameObject they make (a `try/finally` or `[TearDown]`).
- [ ] **Step 2:** Run the EditMode tests (`unity command test run --caller plugin --skill unity-cli --mode editor --filter Ruby.Tests.EditMode --filter-type assembly`, against the rebuild editor). Expected: compile failure or FAIL.
- [ ] **Step 3:** Implement `ICameraTarget` and `CameraFocus` as specified, with an `OnValidate` that clears a Target that isn't an `ICameraTarget` and warns, and `OnDrawGizmosSelected` drawing the lead rectangle and the rig point.
- [ ] **Step 4:** Run the tests. Expected: all PASS. Run `python tools/compile_check.py`. Expected: exit 0.
- [ ] **Step 5:** Rewrite `camera.md` for the new code (Size 8.5, peek by distance, the `Follow` seam, what's tested). Create `docs/architecture/rebuild-layer-1-differences.md` with its first entry: peek follows the cursor's distance instead of throwing the view to the frame edge (the user, 2026-12-01).
- [ ] **Step 6:** Commit ("Rebuild the camera rig").

The camera can't be tried until something implements `ICameraTarget` (Task 3), so its play check-in is shared with Task 3.

### Task 3: Ruby's aim and peek

**Files:**
- Create: `Assets/Scripts/Ruby.Game.asmdef` (references `Ruby.CameraRig`, `Unity.InputSystem`), `Assets/Scripts/AssemblyInfo.cs` (`InternalsVisibleTo("Ruby.Tests.EditMode")`), `Assets/Scripts/PlayerController.cs`, `Assets/Scripts/StickAim.cs`, `Assets/Scripts/PlayerReticle.cs`
- Create: `Assets/Tests/EditMode/AimTests.cs`; add `Ruby.Game` to the test asmdef.

**Interfaces:**
- Consumes: `ICameraTarget` (Task 2).
- Produces: `PlayerController : MonoBehaviour, ICameraTarget` with `public Vector3 AimPoint`, `ICameraTarget.Position => transform.position`, `ICameraTarget.WantsPeek` (the Aim action held).
- Produces: `internal static bool TryMouseAim(Ray ray, float floorY, out Vector3 point)`: false when the ray misses the plane at `floorY`.
- Produces: `class StickAim` (plain C#) with `StickAim(float deadzone, float snapBackDelay)`, `void Reset(Vector3 heading, float ring)`, `Vector3 Update(Vector2 stick, bool freeAim, float ring, float freeSpeed, float freeReach, float deltaTime)`: returns the reticle's offset from Ruby, `Vector3 Heading` (its flat direction).
- Produces: `class PlayerReticle` (plain C#, built in code, no collider): `PlayerReticle(float radius, Camera camera)`, `void Show(Vector3 aimPoint)`, `void Hide()`.

Input: `PlayerController` reads `PlayerInput.actions` and caches the `Move`, `Look` and `Aim` actions in `Awake` with `FindAction(name, throwIfNotFound: true)`, names in `const string` fields. A renamed action fails loudly on entering Play, not silently. `Fire`, `Grab` and `Pull` wait for layer 2. The control scheme comes from `PlayerInput.currentControlScheme` against the const `"Gamepad"`. When it changes, the stick aim is `Reset` to her current heading, so the pad reticle starts where she was aiming.

Mouse aim: ray from the camera through `Mouse.current.position` onto the plane at **her own height**. A miss keeps the last aim point. No mouse device keeps it too. Gamepad aim follows the old `AimWithStick` rules (deadzone √0.1, Snap Back Delay 0.1 s, ring, free aim while Aim is held, snap back to the ring on letting go). The ring radius is a serialized Aim Ring Radius, default 9, the old grapple's Max Chain Length. Its tooltip says layer 2 replaces it with the grapple's own value. Free Aim Reach under Aim Ring Radius warns at Awake.

Facing: worked out each frame from the aim and kept when the aim is under 0.5 m away. It's applied by `Rigidbody.MoveRotation` in `FixedUpdate`, never the Transform. The reticle shows at the aim point each `LateUpdate`, drawn 3 m above it, and the system cursor is hidden while she's enabled and shown again in `OnDisable`.

Defaults (Ruby's prefab): Gamepad Free Aim Speed 30, Gamepad Free Aim Reach 16, Reticle Radius 0.2, Aim Ring Radius 9.

- [ ] **Step 1: Write the failing tests** in `AimTests.cs`:
  - `MouseAimHitsThePlaneAtHerHeight`: a ray from `(0,20,0)` toward `(1,−1,0)`, floorY 2 → true, point `(18,2,0)` (± 0.001).
  - `MouseAimMissesAPlaneBehindTheRay`: a ray from `(0,20,0)` pointing up → false.
  - `StickTurnsTheReticleRoundTheRing`: `Reset((0,0,1), 9)`; `Update((1,0), false, 9, 30, 16, 0.016f)` → `(9,0,0)`.
  - `RestingStickLeavesTheReticleWhereItWas`: after the above, `Update((0,0), false, …)` → still `(9,0,0)`.
  - `FreeAimPushesOutAndSnapsBackAfterTheDelay`: free aim, stick `(1,0)` for 1 s in 0.016 s frames → magnitude 16 (clamped to reach). Stick rests 0.05 s → still 16. Rests 0.1 s more → `(9,0,0)`.
  - `ResetAfterASchemeSwitchStartsOnTheRingInHerHeading`: after free-aiming out, `Reset((0,0,−1), 9)` → the next resting `Update` returns `(0,0,−9)`.
- [ ] **Step 2:** Run the tests. Expected: FAIL (types missing).
- [ ] **Step 3:** Implement `TryMouseAim`, `StickAim`, `PlayerReticle` and `PlayerController` (aim, peek, facing, reticle, input caching, Rigidbody `linearDamping` set to 0 in `Awake` because the move is written fresh each step). Missing `PlayerInput`, `Rigidbody` or camera logs an error and disables her.
- [ ] **Step 4:** Run the tests and `python tools/compile_check.py`. Expected: all PASS, exit 0.
- [ ] **Step 5:** Commit ("Rebuild Ruby's aim and peek").
- [ ] **Step 6: Inspector list for the user,** in a scene `Assets/Scenes/TestFloor.unity` the user makes and adds to Build Profiles:
  - A floor (ProBuilder or a scaled cube, top at y = 0), a few walls and a raised platform at y = 1 to check Review Focus 2.
  - Main Camera: Orthographic, Size 8.5, rotation (90, 0, 0).
  - "CameraFocus" empty GameObject with `CameraFocus`, Camera set to Main Camera, Target left empty.
  - "Ruby" capsule: CapsuleCollider radius 0.35, height 2, material `No Friction`; Rigidbody mass 60, Interpolate, freeze rotation X, Y, Z; `PlayerInput` with Actions `InputSystem_Actions`, Default Map `Player`, Behavior `Invoke C Sharp Events` (nothing to wire); `PlayerController`. A child cube at the front shows her facing.
- [ ] **Step 7: Check-in (camera and aim).** The user plays against the old game: lean toward the cursor, Shift peek following the cursor's distance with zoom out (tune Peek Fraction here), the reticle under the cursor (including on the platform), the pad ring at 9 m, free aim on L2 and the snap back, and switching mouse ↔ pad. Following a moving target waits for Task 5. Record what feels different in the layer's "Differences from the old game" list (kept in `docs/architecture/rebuild-layer-1-differences.md`, created in Task 2 with the peek change, then Review Focus 2 here).

### Task 4: Weight and walking into things

**Files:**
- Create: `Assets/Scripts/Core/Ruby.Core.asmdef` (no references), `Assets/Scripts/Core/AssemblyInfo.cs` (`InternalsVisibleTo("Ruby.Tests.EditMode")`), `Assets/Scripts/Core/VelocityUtil.cs`, `Assets/Scripts/Core/PushLimit.cs`, `Assets/Scripts/Core/Weight.cs` (with `WeightClass` and `WeightTable` in the same file: they change together)
- Create: `Assets/Tests/EditMode/WeightAndPushTests.cs`; add `Ruby.Core` to the test asmdef.

**Interfaces:**
- Produces: `public static class VelocityUtil` with `Vector3 Flatten(Vector3 v)` (laid flat, magnitude kept) and `void SetFlatVelocity(Rigidbody body, Vector3 flat)` (keeps y).
- Produces: `public static class PushLimit` with `Vector3 Limit(CapsuleCollider capsule, Vector3 move)`, the move with the part heading into each movable body scaled by `clamp01(1 − other.mass / self.mass)`. Cast ahead one fixed step plus skin 0.02; skip static, kinematic and self hits, and pairs set to ignore each other. No `treatAsFixed` parameter yet (enemies, layer 3).
- Produces: `public enum WeightClass { Tiny = 0, Small = 1, Huge = 2, Player = 3, Custom = 4, Enemy = 5, Medium = 6, Large = 7, Immovable = 8 }` (the old numbers; Unity saves the number), `WeightTable : ScriptableObject` (`[CreateAssetMenu]`, `float KgFor(WeightClass)`, defaults Tiny 10, Small 20, Medium 30, Large 40, Huge 50, Immovable 60, Player 60, Enemy 50; Custom throws), `Weight : MonoBehaviour` (Table, Class, Custom Kg; writes `Rigidbody.mass` in `Awake` and `OnValidate`; Immovable sets `isKinematic`; a non-Custom class with no table warns and leaves the mass). `MassOf` and `TotalMassKg` wait for ragdolls (layer 2).

- [ ] **Step 1: Write the failing tests** in `WeightAndPushTests.cs` (bodies built far from the origin, as the old `TestFloor` did, and destroyed after):
  - `FlattenKeepsSpeed`: `Flatten((3,4,0))` has y 0 and magnitude 5.
  - `WeightWritesTheTableMass`: a body with `Weight` Large and a table → mass 40. Immovable → mass 60 and kinematic.
  - `WeightWithoutATableWarns`: `LogAssert.Expect(LogType.Warning, new Regex("no Weight Table"))`; the mass is unchanged.
  - `LightBodyTakesMostOfTheMove`: a 60 kg walker capsule 0.1 m from a 10 kg cube; `Physics.SyncTransforms()`; `Limit` of 10 m/s straight into it → the into-component is 10 × (1 − 10/60) = 8.333 (± 0.01).
  - `EqualWeightBlocks`: the same with a 60 kg cube → the into-component is 0 (± 0.001); a sideways component of the move is untouched.
  - `KinematicAndIgnoredPairsAreSkipped`: a kinematic cube → move unchanged. A dynamic cube with `Physics.IgnoreCollision` against the walker → move unchanged.
- [ ] **Step 2:** Run the tests. Expected: FAIL.
- [ ] **Step 3:** Implement as specified.
- [ ] **Step 4:** Run the tests and `python tools/compile_check.py`. Expected: all PASS, exit 0.
- [ ] **Step 5:** Commit ("Rebuild weight and the push limit").

### Task 5: Ruby's movement

**Files:**
- Modify: `Assets/Scripts/PlayerController.cs`; add `Ruby.Core` to `Ruby.Game.asmdef`
- Modify: `Assets/Tests/EditMode/AimTests.cs` → rename to `PlayerTests.cs`
- Rewrite: `docs/architecture/movement-and-weight.md` (the parts this layer builds; knockback, the rope limit, held friction and enemy shoving stay described as "comes in layer 2/3", linked to the old doc's text)

**Interfaces:**
- Consumes: `VelocityUtil`, `PushLimit`, `Weight` (Task 4); `PlayerController` (Task 3).
- Produces: `internal static Vector3 Ramp(Vector3 current, Vector3 target, float moveSpeed, float speedUpTime, float slowDownTime, float deltaTime)`: moves toward `target` at `moveSpeed / time` per second, using Slow Down Time when the target is slower than the current, and is instant when that time is 0.

Behaviour per `movement-and-weight.md`: `Update` ramps the intended velocity from the Move input. `FixedUpdate` writes `PushLimit.Limit(capsule, intended)` through `SetFlatVelocity`, then `MoveRotation(facing)`. The ramp shapes intent only, never the clipped move.

Defaults (Ruby in the old scene): Move Speed 15, Speed Up Time 0.15, Slow Down Time 0.095. These come from the scene's override and the prefab, not the old script defaults. `Move Speed` becomes a private serialized field with a property, like every other field.

- [ ] **Step 1: Write the failing tests:**
  - `RampReachesFullSpeedInSpeedUpTime`: from zero toward `(15,0,0)`, speed 15, up 0.15, 0.01 s steps: after 14 steps under 15, after 15 steps exactly `(15,0,0)`.
  - `RampStopsInSlowDownTime`: from `(15,0,0)` toward zero, down 0.095: after 10 steps zero (± 0.001), after 9 not.
  - `ZeroTimeIsInstant`: up 0 → reaches `(15,0,0)` in one step.
  - `TurningRoundUsesSpeedUpTime`: from `(15,0,0)` toward `(−15,0,0)` (same speed, so not slowing) moves 15/0.15 × dt per step.
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement `Ramp` and the move in `Update` and `FixedUpdate`.
- [ ] **Step 4:** Run the tests and `python tools/compile_check.py`. Expected: all PASS, exit 0.
- [ ] **Step 5:** Rewrite `movement-and-weight.md`; commit ("Rebuild Ruby's movement").
- [ ] **Step 6: Inspector list:** a `WeightTable` asset (`Assets/Data/WeightTable.asset`, Create > Ruby > Weight Table, defaults already right); Ruby gets `Weight` = Player with that table; crates on the test floor from the carried-over models or cubes, each with Rigidbody, `No Friction` not needed, and `Weight`: one Tiny (10), one Medium (30), one Immovable (60).
- [ ] **Step 7: Check-in (movement).** The user plays it against the old game: speed, the short ramp up and down, strafing while facing the cursor, the camera following and leaning while moving, shoving the Tiny crate almost at full speed, the Medium one slowly, being stopped by the Immovable one, no jitter against the camera. Differences go in the list.

### Task 6: The path grid's static bake

**Files:**
- Create: `Assets/Scripts/Pathing/Ruby.Pathing.asmdef` (no references), `Assets/Scripts/Pathing/AssemblyInfo.cs` (`InternalsVisibleTo("Ruby.Tests.EditMode")`), `Assets/Scripts/Pathing/PathGrid.cs`, `Assets/Scripts/Pathing/PropLayer.cs` (with `PropRule`), `Assets/Scripts/Pathing/GridOverlay.cs` (editor-only body inside `#if UNITY_EDITOR`)
- Create: `Assets/Tests/EditMode/TestFloor.cs` (as the old one: a grid and static walls far from the origin, destroyed on `Dispose`), `Assets/Tests/EditMode/PathGridTests.cs`; add `Ruby.Pathing` to the test asmdef.

**Interfaces:**
- Produces on `PathGrid` (MonoBehaviour): `static readonly List<PathGrid> All`, `static PathGrid At(Vector3 point)` (the grid whose area and height band hold the point, null if none), `bool Covers(Vector3 point)`, `internal void Bake()` (called by `Start`), `bool IsBaked`, `float CellSize`, `int MarginCells`, `bool IsOpenSpot(Vector3 position)`, `bool WorldToCell(Vector3 world, out Vector2Int cell)`, `Vector3 CellToWorld(Vector2Int cell)`, `bool InBounds(Vector2Int cell)`, `int Index(Vector2Int cell)`, `Vector2Int CellOf(int index)`, and per rule: `bool IsWalkable(Vector2Int cell, PropRule rule)`, `bool IsTight(Vector2Int cell, PropRule rule)`, `Vector3 StandPoint(Vector2Int cell, PropRule rule)`, `int Clearance(Vector2Int cell, PropRule rule)`, `int Best(Vector2Int cell, PropRule rule)`, `int WallPenalty(Vector2Int cell, PropRule rule)`, `int VersionFor(PropRule rule)`. Every query names its rule: there are no overloads that default to Careful.
- Produces: `public enum PropRule { Careful, Forceful }`; `internal class PropLayer` holding one rule's per-cell state (`Blocks`, `Samples`, `Fit`, `Skin`, `Shove`, `Clearance`, `Best`, `Version`) with `BakeClearance(int cap, int[] queue)` and `RefreshClearance(int minX, int minZ, int maxX, int maxZ, int cap)`. Constants `SampleSide = 5`, `SampleCount`, `CentreSample`, `AllSamples`, `NoFit = 255`.

Behaviour per `pathing.md`'s PathGrid, Tight cells and Corner Margin sections: bake at `Start` after `Physics.SyncTransforms()`; a cell is blocked when an agent capsule there overlaps anything static (Rigidbodies that aren't kinematic don't count); tight cells and fit points via the 5 × 5 sample lattice with the box and capsule shortcuts; solid cells with a 0.01 m probe; clearance capped at `MarginCells + 1`; `Best` as a separable max; `WallPenalty = (Best − clearance) × Wall Cost`. Corner Margin changed in Play warns that it waits for the next bake. Step caches, connected areas, lines, snapping, floods and A\* are layer 3.

Gizmo: `GridOverlay` draws the chosen rule's cells as one texture on one quad plus a mesh of teal tight-cell markers, rebuilt only when the version or draw settings change, at most five times a second; disposed in `OnDisable`. Colours: red static, yellow margin, teal tight; Task 7 adds orange, pale orange and blue.

Defaults (the old scene's grid): Size (100, 100), Height 3, Cell Size 0.25, Agent Radius 0.35, Agent Height 2, Floor Clearance 0.1, Corner Margin 0.5, Wall Cost 20, Always Show Grid on, Show Open Cells on, Gizmo Rule Careful. Max Flow Distance waits for floods.

- [ ] **Step 1: Write the failing tests** in `PathGridTests.cs` (each with `using var floor = new TestFloor(...)`, cell 0.25, radius 0.35 unless stated):
  - `OpenFloorIsWalkable`: no walls → the centre cell is walkable under both rules.
  - `WallBlocksTheCellsUnderIt`: a 2 × 2 wall at the centre → the centre isn't walkable; a cell 3 m away is.
  - `WallKeepsAgentRadiusClear`: a cell whose centre is 0.3 m from a wall face isn't walkable unless it's tight; one 0.5 m away is walkable.
  - `GapOfPointEightMetresOpensAsTight`: two walls 0.8 m apart → some cell in the gap is walkable and `IsTight`, and its `StandPoint` is within 0.06 m of the gap's middle line.
  - `GapUnderPointSevenStaysShut`: walls 0.65 m apart → no cell in the gap is walkable.
  - `CorridorMiddleCostsNothing`: a 2 m wide, 10 m long corridor → `WallPenalty` of a middle-line cell is 0, and a cell beside the wall is > 0.
  - `OpenRoomKeepsTheMargin`: a cell 0.25 m out from a wall's walkable edge in an open room has `WallPenalty` > 0. A cell 2 m out has 0.
  - `PointOutsideTheHeightBandIsNotCovered`: `Covers` is true at floor + 1 m and false at floor + 4 m (Height 3).
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement `PropRule`, `PropLayer` (static parts) and `PathGrid` as specified. Prop arrays are allocated but nothing marks them yet.
- [ ] **Step 4:** Run the tests and `python tools/compile_check.py`. Expected: all PASS, exit 0. Note that the bake's log line sits inside `#if RUBY_DEBUG_LOGS`, which the compile check doesn't build.
- [ ] **Step 5:** Commit ("Rebuild the path grid's bake").

### Task 7: Props on the grid

**Files:**
- Create: `Assets/Scripts/Pathing/GridObstacle.cs`
- Modify: `Assets/Scripts/Pathing/PathGrid.cs`, `Assets/Scripts/Pathing/PropLayer.cs` (add `PropMarks`)
- Modify: `Assets/Tests/EditMode/TestFloor.cs` (a `Prop(x, z, sizeX, sizeZ, massKg)` helper: a box with a Rigidbody and `GridObstacle`), `Assets/Tests/EditMode/PathGridTests.cs`
- Rewrite: `docs/architecture/pathing.md` (what layer 1 built; the rest marked as layer 3, keeping the old text as the reference)

**Interfaces:**
- Consumes: `PathGrid`, `PropLayer` (Task 6).
- Produces on `PathGrid`: `void CollectFootprint(Collider collider, float extraRadius, List<int> cells)`, `void CollectSamples(Collider collider, Dictionary<int, uint> masks)`, `void AddProp(PropMarks marks)`, `void RemoveProp(PropMarks marks)`, `float ShoveLimitKg`, `float PropSkin`. Each mark refreshes the fits, clearance and `Best` around the cells it touched, and bumps the changed rule's version.
- Produces: `public class PropMarks` (core, skin, solid and sample lists, `Heavy`, `Moving`, `Clear()`), handed back unchanged to unmark.
- Produces: `GridObstacle : MonoBehaviour` (needs a Rigidbody), `bool IsMarked`, `bool BlocksRoutes(PropRule rule)`, `internal void MarkNow()` (the `FixedUpdate` work, callable from tests). It marks while resting (speed under Rest Speed 0.2 m/s for Settle Time 0.01 s). A light prop on the move marks Forceful shove cost only, re-marking every half cell. A heavy one on the move marks nothing. It unmarks in `OnDisable`. A prop on no grid warns once, and again only after it has been back on a grid and left it. A prop lying flat still blocks, however thin. Light or heavy is the Rigidbody mass against Shove Limit, weighed at each mark.

Rules per `pathing.md`'s Prop rules: Careful, every resting prop's core blocks and its skin costs Prop Skin Cost. Forceful, a heavy prop is the same; a light one's core costs Shove Cost and blocks nothing. Counts, never flags. Jam (`NotePressed`, Jam Window, Jam Distance, Jam Time) waits for enemies in layer 3.

Defaults (the old grid and prop): Shove Limit 20 kg, Prop Skin 0.15 m, Prop Skin Cost 60, Shove Cost 30; Rest Speed 0.2, Settle Time 0.01. Gizmo colours: orange blocking prop, pale orange skin, blue shove.

- [ ] **Step 1: Write the failing tests:**
  - `RestingPropBlocksUnderCareful`: a 1 × 1 prop of 30 kg, `MarkNow()` → its centre cell isn't walkable under Careful or Forceful.
  - `LightPropIsShoveCostUnderForceful`: a 10 kg prop → the centre isn't walkable under Careful, is walkable under Forceful, and the Forceful layer's `Shove` count at that cell is > 0 (read through `internal` access; step costs that charge it come in layer 3).
  - `SkinIsACostNotAWall`: two heavy props with a gap that only their skin covers → the gap's middle cell stays walkable under Careful, and its skin count > 0.
  - `OverlappingPropsKeepSharedCellsBlocked`: two overlapping props, the first disabled → the shared cells stay blocked; both disabled → walkable again.
  - `DisabledPropUnmarks`: a marked prop, `SetActive(false)` → `IsMarked` false and its cells walkable.
  - `PropOffEveryGridWarnsOnce`: a prop outside the grid; `MarkNow()` twice → `LogAssert.Expect` one warning, then `LogAssert.NoUnexpectedReceived()`.
  - `FlatPropStillBlocks`: a prop 1 × 1 m and 0.06 m tall lying on the floor → its centre cell is blocked under Careful.
  - `MarkingBumpsOnlyTheChangedRulesVersion`: a light prop moving (its Rigidbody given a velocity over Rest Speed) re-marks → `VersionFor(Forceful)` rises and `VersionFor(Careful)` doesn't.
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement as specified; add the prop colours to the overlay.
- [ ] **Step 4:** Run the tests and `python tools/compile_check.py`. Expected: all PASS, exit 0.
- [ ] **Step 5:** Rewrite `pathing.md`; commit ("Rebuild props on the path grid").
- [ ] **Step 6: Inspector list:** a `PathGrid` GameObject at the floor's centre, at floor height (defaults already right); a `GridObstacle` on each crate. The Immovable crate is kinematic, so it bakes as static and needs no `GridObstacle`.
- [ ] **Step 7: Check-in (path grid).** The user compares the grid gizmo with the old game's on a similar layout: wall clearance, tight lanes along walls, the yellow margin, crates marking orange with a pale skin, Gizmo Rule Forceful showing the Tiny crate blue. Push a crate with Ruby and watch the marks move with it and settle. Differences go in the list.

### Task 8: Close the layer

**Files:**
- Rewrite: `CLAUDE.md` (the new code's truth for layer 1: assemblies built so far, the single input approach, test and compile commands with the rebuild folder's paths, the rules that carry over; the old-game sections it still leans on, marked as reference)
- Modify: `docs/architecture/project-history.md` (a rebuild entry), `docs/specs/2026-12-01-clean-rebuild.md` (status: layer 1 done)

- [ ] **Step 1:** Rewrite `CLAUDE.md` and update the history and the spec's status.
- [ ] **Step 2:** Run every EditMode test and `python tools/compile_check.py`. Expected: all PASS, exit 0.
- [ ] **Step 3:** Commit ("Close rebuild layer 1").
- [ ] **Step 4:** Run the end-of-layer review in the background (a fresh reviewer over the whole `rebuild` branch against the spec and this plan, asked specifically about duplication, dead code and any one-function classes). Bring its findings to the user before acting on them.
- [ ] **Step 5: Sign-off.** The user signs off layer 1, including the differences list, before the layer 2 plan is written.
