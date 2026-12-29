# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

CODENAME-Ruby is a top-down twin-stick action prototype in **Unity 6000.5.10f1** (URP, new Input
System), aiming for a Hotline Miami feel: an orthographic camera looks straight down, the player
strafes on the XZ plane while facing the cursor, and levels are floors of rooms and corridors full of
enemies. The signature mechanic is a **whip grapple**: launch it at a node (world anchor, prop or
enemy), pull and reel along the rope, and throw what you hold at the cursor. A thrown enemy
ragdolls. **Impact damage** (anything that hits fast enough hurting and knocking down what it
hits) is the payoff (see [impact-and-ragdolls.md](docs/architecture/impact-and-ragdolls.md)).

**The fights lean toward bullet hell, further than Hotline Miami does.** Enemy fire is meant to be read and
dodged, not reacted to after the fact: bullets travel slowly enough to see and step out of, an enemy gives a beat
before their first shot, and a hit should come from a mistake the player could have avoided. Hotline Miami's
instant, one-hit gunfire is not the model. Weigh every change to bullet speed, fire rate, spread, enemy speed or
Ruby's speed against this, and keep the chase fast through enemy movement and pressure rather than through
bullets nobody can dodge.

**The game aims for snappy, smooth movement and controls.** Verbs answer the press at once and
never take the player's movement away. Grab and release are quick right clicks that leave the
player where they are: no recoil dash, no lunge. Treat anything that slows a verb down, or moves the
player when they didn't ask for it, as a regression.

**Animation and movement are smooth and clean, and enemies feel real.** Nothing robotic or janky: no stopping
dead, no turning on the spot while a timer runs out, no walking back over ground already covered, no snaps, no
group acting on one frame. Something that works as designed but looks mechanical is still a bug. Before adding a
pause or a timer, ask what a person would do there, and carry motion across state changes rather than stopping
and restarting.

Some state classes are still deliberate stubs with `// TODO:` bodies that spell out the intended
implementation — treat those comments as the spec, not as rot.

## Commands

The editor for this project version is at `E:\Unity\6000.5.10f1\Editor\Unity.exe`.

```powershell
# Compile check through the editor (close the editor first — the project lock is exclusive)
& "E:\Unity\6000.5.10f1\Editor\Unity.exe" -quit -batchmode -nographics -projectPath "E:\Unity\Projects\CODENAME-Ruby" -logFile - | Select-String "error CS"

# Play tests (see caveat below)
& "E:\Unity\6000.5.10f1\Editor\Unity.exe" -runTests -batchmode -projectPath "E:\Unity\Projects\CODENAME-Ruby" -testPlatform PlayMode -testResults "$env:TEMP\results.xml"

# Internal playable for testers, to Builds/Internal (editor closed; with it open, Tools > Ruby > Build Internal Playable)
& "E:\Unity\6000.5.10f1\Editor\Unity.exe" -quit -batchmode -projectPath "E:\Unity\Projects\CODENAME-Ruby" -executeMethod InternalBuild.Build -logFile -
```

`InternalBuild` makes a Windows player that opens in PrecinctFloor1 (moved to the front of the build list if it isn't
there) and leaves the play-test log defines out of that build only. Any other build warns if they're still in.

With the editor open (or closed), use the offline check instead. Use `python`, not `python3`, here:
on this machine `python3` is the Windows Store stub.

```bash
python tools/compile_check.py
```

It compiles each assembly (see **Assemblies** below) on its own, in dependency order, with only the
references its `.asmdef` declares, using the editor's bundled Roslyn at C# 9 against .NET Standard
2.1, as Unity does. It runs two passes:

- **editor**: every assembly, with `UnityEditor` and `UNITY_EDITOR`.
- **player**: runtime assemblies without either, as a build compiles them.

So a script that crosses an assembly boundary, or editor code left unguarded in a runtime assembly,
fails here the way it would in Unity. It finds the editor through `ProjectVersion.txt` and Unity
Hub, or `UNITY_EDITOR=/path/to/Editor/Data`. It reads package assemblies from
`Library/ScriptAssemblies`, so the project must have been opened in Unity once. Exit 0 means
everything compiles.

**EditMode tests** live in `Assets/Tests/EditMode/` (assembly `Ruby.Tests.EditMode`, editor-only, outside
`Assets/Scripts`, so the offline check skips it and Unity compiles it). They cover the grid, its floods, the navigator
and patrol routes on small built floors (`TestFloor` places static walls and props far from the origin and bakes
through `PathGrid.Bake`, internal for the tests), the camera, the grapple's tether (`TetherRig`), the state machine,
and the shared spot rules (`PickCadence`, `HeldSpot`). With the editor open and not in Play mode:

```bash
unity command test run --caller plugin --skill unity-cli --mode editor --filter Ruby.Tests.EditMode --filter-type assembly --project-path "E:/Unity/Projects/CODENAME-Ruby"
```

The runner swaps in an untitled scene of its own and restores the open one after; a test must not create scenes.
Passing tests cover only what they test: behaviour is still verified by compiling and playing the scene, so
don't call a change "tested" on the tests alone. Pure logic that a refactor could break belongs here.

Scene and prefab wiring lives in YAML that is impractical to hand-edit. When a change needs
Inspector work (assigning a reference, adding a component, retuning a serialized value), say so and
leave it to the user rather than patching `.unity`/`.prefab` files.

## Architecture

### Assemblies

The scripts are split into assembly definitions so the systems can be lifted into another game.
**Dependencies point one way: the reusable systems know nothing about this game.**

| Assembly | Folder (under `Assets/Scripts/`) | References | Holds |
| --- | --- | --- | --- |
| `Ruby.Core` | `Core/` | none | state machine, `Health`, impact damage, `VelocityUtil`, weight classes, ragdolls (seam and skeleton), `IKnockback`, pooling, `DebugLog`, the stimulus bus (`Stimuli`, `StimulusRules`) and `Disturbance` |
| `Ruby.Pathing` | `Pathing/` | Core | grid, props on it (`GridObstacle`, prop rules), flow fields (the chase field, walks' own fields, scratch floods), `GridNavigator`, `Steering`, areas and patrol routes |
| `Ruby.CameraRig` | `CameraRig/` | none | `CameraFocus` |
| `Ruby.Grapple` | `Grapple/` | Core, Input System | grapple, tether, whip, nodes |
| `Ruby.Weapons` | `Weapons/` | Core | guns, bullets, gun hands |
| `Ruby.Animation` | `Animation/` | none | `IAnimatedCharacter`, `CharacterAnimator`, `CharacterAnimationSet`, `WeaponPoses` and `HeldWeapon` (how a gun is carried), the stance, weapon and beat enums |
| `Ruby.Animation.Editor` | `Animation/Editor/` | Animation | `CharacterControllerBuilder`, the set's Build Controller button, `BeatSlots` |
| `Ruby.Game` | the root, `States/` and `Enemies/` | all of the above, Input System | player, enemy, Ruby's revolver and bullets, every state, and in `Enemies/` the squad's brain (`Intel` and the plain classes it owns) and each enemy's parts: the full list is under *Enemy AI* in [enemy-ai.md](docs/architecture/enemy-ai.md); `LevelRoot`, which marks what the level editor built |
| `Ruby.Rendering` | `Rendering/` | URP, Core RP | `ToonOutlineFeature`, the ink-line renderer feature |
| `Ruby.Rendering.Editor` | `Rendering/Editor/` | none | `ToonConversion` and the Convert Materials To Toon menu |
| `Ruby.Game.Editor` | `Editor/` | Game, Core, Pathing, Weapons, Animation, Animation.Editor, Rendering.Editor, Core RP, URP | `EnemyControllerEditor`, `RoomEditor`, `AreaHandles` (the outline and edge dragging both share), the level builder, the level editor (`Editor/Level/`), the internal build |

The systems reach the game only through interfaces declared in their own assembly, which the
game implements:

| Interface | Declared in | Implemented by | What the system needs from it |
| --- | --- | --- | --- |
| `IGrappleUser` | Grapple | `PlayerController` | her aim point; it takes the rope's `WalkLimit` on her walk each step |
| `IGrabbable` | Grapple | `EnemyController` | told when the chain takes them (`Grabbed`) and lets them go (`Released(thrown)`) |
| `IPathAgent` | Pathing | `EnemyController` | a body for `GridNavigator` to steer |
| `ICameraTarget` | CameraRig | `PlayerController` | a position, an aim point, peek |
| `IBulletTarget` | Weapons | `EnemyController` | whether a body stops bullets (only while held on the chain) |
| `IAnimatedCharacter` | Animation | `PlayerController`, `EnemyController` | what the body is doing: velocity, the speed it's trying to move at, stance, weapon, target, the beat it's rolling through, how its gun is carried and the palm it sits in |

**Never make a system reference `Ruby.Game`.** Unity refuses the cycle anyway. When a system needs
something from the game, add it to the system's interface and implement it in the game. A new script
goes in the folder of the assembly it belongs to; anything that needs game types belongs in
`Ruby.Game`. Serialized references to the interfaces are typed as `MonoBehaviour` and checked in
`OnValidate` (see `CameraFocus._target`), because Unity can't serialize an interface field.

### The two-axis rule

The single most important design decision, and the one most likely to be undone by accident:

**Movement and shooting are not states.** The player can move and fire in *every* state, so both run
unconditionally every frame — `PlayerController.MovePlayer()` in `Update`, `GunController` polling on
its own. The only exclusive thing the player does is the **chain axis**, and that is
`GrappleController`'s phases (Ready → Flying → Attached → Trailing), not a player state machine:
the player has none. Enemies follow the same rule: attacking is something `AggroState` does while
hunting, not a separate Attack state.

If you find yourself adding a state for something an actor does simultaneously with something
else, it belongs outside the machine.

### The state machine

[StateMachine.cs](Assets/Scripts/Core/StateMachine/StateMachine.cs) is generic; the enemy runs on it. The
full write-up is under *The state machine* in [enemy-ai.md](docs/architecture/enemy-ai.md). The rules:

- **One instance per state class**, keyed by `Type`, built once in `Awake` and reused.
- **The whole graph is `EnemyController.BuildTransitions()`**, as `At(from, to, when, why)` /
  `Any(to, when, why)` rows. **States never name other states;** they expose a bool the table reads.
- **The table's order is its priority:** any-state rows first, then the current state's in the order
  added; the first that holds wins. Move a row and you change who wins.
- **Things done *to* an actor bypass the table** through `SetState` (`Alert`, `BeginSearch`,
  the chain's `Grabbed` and `Released(thrown)`, `KnockDown`), which guard on current state themselves. The
  decisions live in `EnemyReactions`.
- **Every change carries a reason** that is logged: give every new row and `SetState` call a `why`.
  `StateMachine.Changed` is for state kept across several states; calling `SetState` from it or an Exit throws.
- **"Can they act?" reads `EnemyController.IsOverridden`** (Grabbed/Ragdoll/Dead), never a repeated type test.

### Input flows one way

`PlayerInput` is set to **Invoke Unity Events**, wired in the scene to `PlayerController.OnMove`,
`OnLook`, `OnFire`, `OnAim`. Renaming or re-signing those methods breaks input silently —
the scene holds the binding by name, and nothing fails to compile. The grapple instead polls its
`Grab`, `Pull` and `Fire` actions straight from `PlayerInput`, by the names in `GrappleController`'s
constants: renaming an action in the asset means renaming the constant too, or the lookup throws
on first use in play mode.

Input callbacks **record intent only**; consumers own the behaviour. `OnFire` just sets
`_triggerPressed`; `GunController` reads it and detects the rising edge itself, which is what makes
the revolver semi-auto (holding does nothing until you release and pull again). Don't push events at
the gun. **The gun fires in every mode, tethered or not**, because the chain has its own buttons:
right click launches the whip and, once attached, charges a throw; space / Q pulls. The one
exception is a charging throw: while right click is held on a host, left click throws instead of
firing. `GrappleController.BlocksGun` (read through `PlayerController.CanShoot`) covers the charge
and the frame of the throwing click; the grapple runs before the gun each frame, so that click
never also fires a bullet.

### `AimPoint` is the shared aim truth

`PlayerController` computes `_aimPoint` in **both** control-scheme branches — mouse via a
ground-plane raycast, gamepad as a reticle on a ring at the grapple's max chain length that the
right stick turns round (`AimWithStick`; holding Aim/L2 frees it to be pushed like a cursor, and
letting go of the stick snaps it back to the ring, as in Hotline Miami) — so consumers never branch
on control scheme. `CameraFocus` and
`GrappleController` both read it, through `ICameraTarget` and `IGrappleUser`. `PlayerReticle` draws
it (a ring built in code, no collider) and replaces the hidden system pointer: the reticle **is**
the aim point, so anything that aims, picks a node or starts a spin (its direction) reads
`AimPoint`, never the mouse.

### Topic docs: read the one you're touching first

Each system's full write-up (how it works, why, and the failures each rule avoids) lives in
`docs/architecture/`. They aren't loaded with every prompt, so **read the topic doc before changing a
system, and update it (not this file) when the system changes.** Only rules that cut across systems
belong here.

| Doc | Covers |
| --- | --- |
| [camera.md](docs/architecture/camera.md) | `CameraFocus`: follow, lead, peek, zoom (orthographic, by Size), the test seam |
| [grapple.md](docs/architecture/grapple.md) | marking, the whip, the tether and its walk limit, corners, pull, the parked spin, the charged throw and letting go, grabbing enemies, standing down; the clothesline kept as the spec for later |
| [movement-and-weight.md](docs/architecture/movement-and-weight.md) | `VelocityUtil`, knockback, `Weight` and `WeightTable`, `PushLimit`, props that block enemies |
| [enemy-ai.md](docs/architecture/enemy-ai.md) | who owns what, update order, sight and detection, Aggro, fights and firing spots, Rearm, Patrol, rooms, Idle, firing range, knowledge and the pool, speech, stimuli and origins, the behaviour map, senses, debug overlays |
| [enemy-searching.md](docs/architecture/enemy-searching.md) | `SearchingState`: who searches, short looks and room searches, the walk in and the Confused beat, search areas, sharing by place, clearing and the per-searcher end, mid-search rules, after a lost fight, the hold's hand-over, own knowledge, distraction and the provoked enemy |
| [pathing.md](docs/architecture/pathing.md) | `PathGrid`'s bake and its order, tight cells, clearance and Corner Margin, props and prop rules, flow fields and scratch floods, areas and patrol routes, `GridNavigator` (chase, approach, walks, ground searches), `Steering` |
| [impact-and-ragdolls.md](docs/architecture/impact-and-ragdolls.md) | `ImpactDamage`, knockdowns and getting up, corpses, Ruby's knockdown and the restart on her death, the ragdoll seam and `SkeletonRagdollBody` |
| [weapons.md](docs/architecture/weapons.md) | guns, bullets, held vs loose, `GunHolder`, drops, Ruby's revolver, pooling |
| [animation.md](docs/architecture/animation.md) | `CharacterAnimator`, stances, the animation set and Build Controller, legs, aim and the gun arm |
| [level-editor.md](docs/architecture/level-editor.md) | the level editor: the plan and its units, rebuilding by group, what it owns in a scene, the problems list, the AI overlays, pieces and stamping, room states and their dressing, the brush, broken walls, the catalog and its stand-ins, Play from here, new levels |
| [rendering.md](docs/architecture/rendering.md) | `Ruby/Toon` and its bands, room looks and their lighting prefabs, the outline feature, the material converter |
| [project-history.md](docs/architecture/project-history.md) | which specs and plans built what, and what is next |

### Rules that edits break silently

- **Never write a character's Rigidbody velocity directly to push it.** Characters author their own
  velocity (`VelocityUtil.SetFlatVelocity`); the one push is knockback, explicit, carried on top of the
  move and faded on its own. Anything that steers by `transform.forward` flattens its target first.
- **Move or turn an interpolated Rigidbody through the Rigidbody, never its Transform** (Ruby turns by
  `MoveRotation` in `FixedUpdate`). A Transform write is pushed back into the body at the next physics
  step with the interpolated position, which trails the real one, and the body jitters against the
  camera (measured at about 3 px of frame-to-frame wobble at full speed). A deliberate teleport sets
  both.
- **The tether never moves Ruby.** Where the host can't follow, the rope limits her walk instead.
- **Masses are real kilograms** from `Weight` and the shared `WeightTable`; a character's whole weight
  is `Weight.MassOf`, never `Rigidbody.mass` (a ragdolled root carries 2%).
- **Characters collide with their root capsule only** (ragdolled: their bones, never both), and that
  capsule carries the `No Friction` material, or rubbing a heavy crate drags it along.
- **`CameraFocus` owns the camera.** Don't bring Cinemachine back; the lead's reach stays derived.
- **No serialized field moves** out of `EnemyController` or `Intel` into the plain classes:
  `FormerlySerializedAs` can't carry a value to another component.
- **One scratch flood at a time:** floods are read through `FloorReach`, and callers collect first and
  act afterwards. **A room-search record never moves anyone;** each searcher's state does. `EnemyReactions.BecomeWary` is
  the only writer of `Wary`.
- **Dead enemies are corpses, never destroyed,** and enemies aren't pooled.
- **A held gun never turns in the hand:** it sits fixed in the palm by its Grip, and `CharacterAnimator` turns the
  wrist to point it. How a gun is carried is its Weapon Poses asset, never code.
- **Animation clips are data:** a new clip is an edit to the `CharacterAnimationSet` and a rebuild,
  never code. Root motion is discarded.
- **Enemies are "they/them"** in comments, logs, tooltips and docs (Ruby is "she"). AI types are named
  after enemies, never officers.

## Conventions

- **No namespaces**, anywhere. Folders follow the assemblies (see **Assemblies**); state classes live
  in `Assets/Scripts/States/`, and the generic machine they run on is in `Core/StateMachine/`.
- Private serialized fields as `[SerializeField] private float _name`; expose read-only via
  expression-bodied properties (`public float ChaseSpeed => _chaseSpeed;`). A few older public fields
  (`PlayerController._moveSpeed`, `GunController._bulletSpeed`) predate this and haven't been migrated.
- Tuning values live on the controller, not the state — states read `Enemy.PatrolSpeed`, they don't
  own a speed field.
- Visual children (models, the gun, eyes) carry no colliders: a protruding one snags corners and makes
  the body far wider than it looks. The model can be big for readability; the capsule stays slim.
- `OnValidate` enforces invariants between serialized values (give-up radius outside view range and the close circle, etc.).
- `OnDrawGizmosSelected` visualises radii, routes, paths and camera lead. Add gizmos for anything
  spatial you introduce.
- Comments explain **why**, not what, and often name the failure mode being avoided. Match that.
- **Playtest logging is off by default.** Chatter (hits, lost sight, what an officer heard and why
  they search) goes through `DebugLog.Info`, `[Conditional("RUBY_DEBUG_LOGS")]`. The tether's
  lines go through it too. The stimulus bus and each enemy's answer to it (`STIMULUS`, hears,
  ignores) go through `DebugLog.Stimulus` on its own define, `RUBY_STIMULUS_LOGS`, because one
  gunshot writes a line per enemy and buries the fight's decisions. Turn either on by adding its symbol under Project Settings > Player >
  Scripting Define Symbols. Without it the calls compile away, message and all. The internal build leaves both out
  whatever the settings say. Real problems (a skipped patrol point, a missing
  component) stay `Debug.LogWarning` / `LogError`, always on. Code inside `#if RUBY_DEBUG_LOGS`
  isn't compiled by `tools/compile_check.py`, so say so when a change touches any. Unity 6 writes
  the live editor log to the project's `Logs/Editor.log`, not `%LOCALAPPDATA%`, so read that for a
  play session's lines. Recompiling during Play wipes every non-serialized object (the plain
  classes, the state machine, the pool), so the exceptions that follow don't mean a bug: stop and
  re-enter Play, or set Preferences > General > Script Changes While Playing to Recompile After
  Finished Playing.
- Commit messages: imperative subject, body in prose paragraphs explaining reasoning and trade-offs.
  See `git log` — this repo's messages are unusually substantial and worth matching.

## Specs

`docs/specs/` holds dated design documents written before implementation; `docs/design/` holds
system UX notes (the grapple); `docs/plans/` holds the implementation plans. **Read the relevant spec
before extending a system**; status headers can lag the code. What each built, and what comes next, is in
[project-history.md](docs/architecture/project-history.md). The design manual (`docs/manual/`, with the PDF
`docs/CODENAME-Ruby-Design-Manual.pdf` printed from it by headless Chrome) covers Enemy States 0.2 since it closed
on 2026-11-20; keep it in step when officer behaviour or tuning changes.

## Unity/git

- **Every asset needs its `.meta` file committed alongside it.** Deleting or regenerating one breaks
  every reference to that asset.
- Models and textures are in **Git LFS**; `.meta` files stay as plain text so GUIDs survive a clone.
  `.gitattributes` has the full pattern list.
- Unity YAML uses `merge=unityyamlmerge`. **Check its output** before committing a scene merge: when
  two branches each added a component under the same scene file ID, it fused them into one component
  carrying the other's settings. When that happens, keep one side's scene and redo the other side's
  additions in the editor.
- `Assets/_Recovery/` (Unity's crash-recovery scenes) is gitignored; never commit it.
- `.csproj`/`.slnx` are generated and gitignored — never edit them.
