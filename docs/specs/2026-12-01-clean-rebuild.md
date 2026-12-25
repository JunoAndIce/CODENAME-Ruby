# Clean Rebuild

**Status:** design approved by the user, 2026-12-01. Layer 1 next.

## Why

The game works, but its code has grown by accretion over 463 commits: about 25,400 lines in 118 scripts, nearly 60% of
it enemy code (`Enemies/` 11,800 lines, `States/` 2,400). The user wants it rewritten from a clean slate so the code is
easy to follow, carries no dead or one-function code, and above all has **one clear chain of command**: when an enemy
is in a state, they always do what that state says, and nothing else is fighting over them. Part of the reason is
trust: the user can no longer tell whether some of the old code is working properly (the Flanker fix, for one, worked,
but only play-testing showed it). The rebuilt code should be small and plain enough that reading it tells you what it
does, and its behaviour should be visible when playing (gizmos, logs behind the debug define), so "is this working?"
has an answer.

Today that chain is broken on the enemy side. The transition table in `EnemyController.BuildTransitions()` is meant to
decide an enemy's state, but about six other places move them directly: `EnemySenses` (six `Investigate` calls),
`JobBoard` (`FollowJob`), `Intel` and `EnemyReactions` (`Alert`, `BeginSearch`), and the grapple, bullets, the
clothesline and impact damage (grab, knock down). Movement is split too: the current state mostly steers, but
`EnemyCover` and `EnemyBeat` also move the body. When an enemy does something odd, there is no single place to look.

## Goals

- **The game plays mostly the same.** Every behaviour in the architecture docs and specs is rebuilt, with its tuning
  values. Some feel will drift and some controls may be finicky at first; the user irons those out over time, not as a
  gate on each layer.
- **One chain of command for enemies.** Outside systems (senses, the squad, Ruby's chain, bullets, impacts) only
  *report* what happened. The enemy's controller hands the report to one decider (the transition table, consulting the
  current state), and that one place picks the state. Only the current state moves the body. Overrides (grabbed,
  ragdoll, dead) are rules written in that one place and logged when they fire, not decisions buried in the caller.
- **Clean code.** No dead code, no class that exists to hold one function, no near-copies of an existing concept. Small
  pieces that belong together are one class. Nothing is written before something uses it.
- **Built in layers, in the user's order, each playable before the next starts:** base systems, then Ruby, then enemies.

## Non-goals

- **Ruby gets no state machine.** The state rules above apply only to things that have states (enemies). Ruby's side is
  cleanup and clearer structure only: moving and shooting still run every frame, and the chain's phases stay the only
  exclusive thing she does (the two-axis rule).
- No new features, mechanics, enemies or levels during the rebuild. Ideas that come up go in a list for after.
- The level is not carried over. The user rebuilds it by hand later. Until then each layer is tried on a bare test floor.

## Anti-goals

- **Porting the old files across with light edits.** That rebuilds the same mess. Old code is a reference for what a
  rule does; the new code is written fresh from the docs.
- Silent fallbacks: when something can't be done as designed, it warns or errors (the user's standing rule).
- A rebuild that is "clean" but drops behaviour without saying so. Anything deliberately cut is listed in the layer's
  doc with the reason.

## Approaches

1. **Rewrite each layer in place, keeping the game playable.** Least rewiring, easiest to compare, but it starts from
   the old project's arrangement.
2. **Clean slate in a new project** (chosen by the user). Start empty and rebuild every script, prefab and test in
   order. Cleanest result; the game is not whole until the enemy layer lands, and every prefab and animation hookup is
   redone.
3. **Cleanup pass, no rewrite.** Cheapest and safest, but leaves the structure, which is where most of the mess is.

## Setup

- **Same GitHub repo, new branch `rebuild`**, branched from the last commit of `enemy-states-0.3` (the Flanker fix was
  confirmed by play-test on 2026-12-01). The uncommitted Pistol prefab and scene changes on that branch are left as they
  are, not committed and not carried over: no prefab or scene survives the rebuild anyway. On `rebuild`, scripts,
  prefabs, scenes, tests and script-backed data assets are deleted, leaving an empty project.
- **Checked out in a second folder**, `E:\Unity\Projects\CODENAME-Ruby-Rebuild` (a git worktree), so the old and new
  games can be open side by side in two editors for comparison.
- **Carried over intact, with their `.meta` files:** models, textures and materials (`Models/`, `Kevin Iglesias/`,
  `Materials/`), animation clips and avatar masks, the input actions asset (`InputSystem_Actions.inputactions`), URP
  render settings (`Settings/`), `ProjectSettings/` (tags, layers, the physics collision matrix, time step) and
  `Packages/manifest.json`, plus `tools/compile_check.py`.
- **Carried over as the spec:** `docs/architecture/`, `docs/specs/`, `docs/design/`. Each layer rewrites its
  architecture doc to match the new code as it lands. `CLAUDE.md` is rewritten at the end of each layer.
- **Not carried over, rebuilt:** every `.cs` file, prefab, scene and test; the animator controllers (regenerated by the
  rebuilt Build Controller); and the ScriptableObject data assets (`WeightTable`, `ImpactRules`, `StimulusRules`,
  `BehaviourMap`, `ArmoryMap`, `FiringRangeMap`, the two character animation sets). Those reference the old script
  classes, so they can't survive the rewrite; their values are re-entered from the old project.
- Removing `Readme.asset`, `TutorialInfo/` and the unused Linux SDK packages is the builder's call.
- **The old project stays readable as the reference.** The `main` checkout in the old folder keeps every old script,
  prefab, scene and asset. The builder reads the old `.cs` files for edge cases the docs don't cover, and reads old
  `.asset`, `.prefab` and `.unity` YAML for tuning values. Reading is fine. Copying a file across with light edits is
  the anti-goal.
- **Tuning values come back as code defaults** (Claude's call). Each rebuilt serialized field's default is the value
  the old project's prefab, scene or asset actually used, not the old script's default, so a freshly added component
  or a freshly created data asset already plays like the old game. Where a value differs per instance (two enemy
  prefabs, several crates), the builder lists the values in that step's hand-off for the user to enter.
- **Cutover** (Claude's call): `rebuild` replaces `main` once layer 3 is signed off. Until then `main` is the old game,
  and the new `CLAUDE.md` is written on `rebuild` as each layer lands.

## The layers

Each layer ends with the user playing it next to the old game and signing off before the next starts. Code shared
between layers (the generic state machine, `Health`, pooling, logging) is built in the first layer that uses it, not up
front. The same goes for interfaces and assemblies: an interface appears when it has a user and a first implementer
(`IGrabbable` arrives in layer 2 with crates and gains enemies in layer 3), and an assembly is created in the layer
that first puts code in it. The assembly table in the old `CLAUDE.md` is the target. The builder may merge two
assemblies when one would be a file or two on its own, as long as dependencies still point one way and no system
references the game.

**When old behaviour turns out to be an accident of the old structure** (Claude's call, following the user's "a little
different is fine"): the builder takes the clean outcome and writes the difference into that layer's doc under
"Differences from the old game", so the user knows what to look for when playing. The builder stops and asks only when
the clean outcome would change how a verb feels (speed, timing, control) or how a fight reads.

Editor tools the old project had (Build Controller for the animation sets, the room and area handles) are rebuilt in
the layer that needs them. Where the old project set something up by hand on a prefab (ragdoll joints and bone
colliders on the models), the user redoes it, following the builder's step-by-step list, unless a short editor tool
would be cleaner; that's the builder's call.

### Layer 1: base systems

Camera, movement and controls on a bare capsule standing in for Ruby, then the path grid. Built in this order (the
user's, 2026-12-01):

1. **Camera:** follow, lead, peek, zoom by height (`camera.md`, `2026-09-05-camera-aim-and-peek.md`), with the input
   and aim point it needs: the actions asset and `PlayerInput` recording intent only, the aim point for mouse and
   gamepad including the stick reticle ring, and the reticle that replaces the pointer.
2. **Player movement:** planar movement with the ramp and drag (`movement-and-weight.md`,
   `2026-11-20-movement-ramp-and-drag.md`), `Weight` and the weight table, knockback, props that block.
3. **Path grid:** the grid, its bake, clearance and corner margin (`pathing.md`). Flow fields, A\*, `GridNavigator` and
   steering come with the enemy body in layer 3, when something walks on the grid; the grid itself is shown by its
   gizmos on the test floor.

**Done when:** the capsule moves, aims and peeks on a test floor the way Ruby does in the old game, with either
control scheme, and the test floor's baked grid shows walls, clearance and props the way the old one did.

### Layer 2: Ruby

The player controller and everything Ruby does with her own hands.

- `PlayerController` on the real model, with her animation (stances, legs, aim and the gun arm, `animation.md`).
- The whip grapple: launch, tether, grip and reel, the parked spin, grab, charged throw, the rope's walk limit, pull,
  the clothesline (`grapple.md`, `2026-11-22-chain-feel.md`, `docs/design/`).
- Ruby's revolver and bullets, held and loose guns, pooling (`weapons.md`).
- Impact damage and ragdolls on props, Ruby's knockdown, her death and the restart (`impact-and-ragdolls.md`).

Enemies don't exist yet, so the grapple and impacts are tried on crates and world anchors. Grabbing and throwing an
enemy is finished in layer 3.

**Done when:** Ruby plays as she does in the old game against props: moving, shooting, whipping, reeling, throwing,
getting knocked down.

### Layer 3: enemies

The enemy controller, their states, and the squad. This is over half the old code, so it is built in steps, each
playable:

1. The body: the rest of pathing on layer 1's grid (`pathing.md`), `EnemyController`, movement and animation, ragdolls and corpses, being grabbed
   and thrown by Ruby, enemy guns.
2. A lone enemy's states: Idle, Patrol, Aggro, Rearm, and the overrides, on the new chain of command.
3. Senses and searching: sight, hearing, stimuli, memory, the search state (`enemy-ai.md`).
4. The squad: shared knowledge, group jobs, the hunt, fights, firing spots, cover and flanking
   (`enemy-searching-and-jobs.md`, the 0.2 and 0.3 specs).

**Done when:** enemies patrol, notice, search and fight as they do in the old game, and every state change can be
traced to one decision in one place.

## Rules that carry over unchanged

The cross-cutting rules in `CLAUDE.md` still hold: the assembly split with dependencies pointing one way, systems
reaching the game only through interfaces; never writing a character's velocity directly to push it; moving an
interpolated body through its Rigidbody; the tether never moving Ruby; real-kilogram masses; root-capsule-only
collision; `CameraFocus` owning the camera; dead enemies as corpses; animation clips as data; they/them for enemies; no
namespaces; logging off by default behind its defines.

## Who does what

- The builder writes code, tests and docs, and checks compiles with `tools/compile_check.py`.
- Scene and prefab wiring is the user's, as in the old project: the builder lists exactly what to add and assign in the
  Inspector at each step instead of hand-editing YAML. The user builds the test floors.
- The user plays each layer and signs off. Passing tests don't count as sign-off.

## Left to the builder

- How each layer's classes are cut, as long as the goals above hold. The old file list is not a template.
- The exact form of the enemy decider (how reports reach it, how the current state is consulted), within the rule that
  there is one decider and only the current state moves the body. Being alerted (damaged, or told by word of mouth),
  told to investigate, handed a job and starting a search all become reports the decider reads, not outside calls that
  set the state. Only grabbed, ragdoll and dead are overrides (Claude's call). The table's priority order may change
  where the single decider needs it; each change goes under "Differences from the old game".
- Which EditMode tests each layer needs; pure logic a later change could break gets one.
- The step order inside a layer.
