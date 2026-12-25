# Animation

Split out of `CLAUDE.md` to keep the per-prompt context small. Read it before changing this system, and keep it current when you do.

#### Animation

Spec: `docs/specs/2026-10-20-enemy-animations.md`. `Ruby.Animation` animates any character without
the game naming a clip, state or parameter. The game implements **`IAnimatedCharacter`** (its body,
the speed it's trying to move at, a stance, a weapon and how it's carried, and a target), and **`CharacterAnimator`**, on
the model beside its Animator, polls it every frame, the way the tether polls `IGrappleUser`. Its
`Update` runs after the game's scripts (`DefaultExecutionOrder(100)`): `PlayerController` turns
Ruby in its own `Update`, and placing the model first let that turn carry it off for a frame.

- **Stances** (`AnimStance`, numbered, saved): Rest (weapon at rest: patrolling, searching, idle),
  Aim (firing at Ruby, moving or not; Ruby whenever she's on her feet, since she always faces the
  cursor), Run (closing in out of range or out of sight, re-arming), Restrained (held on the
  chain, alive or dead), Frozen (thrown, knocked down, dead: the Animator pauses at speed 0, never disabled,
  because Ruby's ragdoll switches hers off and on itself) and GettingUp. `EnemyController.Stance`
  maps its state; `PlayerController` reports Aim or Frozen.
- **Slots, not clips:** a **`CharacterAnimationSet`** asset per character holds a clip per moment:
  nine-direction sets for Rest, Run and Aim (unarmed and pistol), turn-in-place left and right,
  Restrained, a list of Get Ups, and a grip pose with its hand mask. **Build Controller**
  (`CharacterControllerBuilder`) generates the Animator Controller from it: the parameters (named in
  `CharacterAnimator`'s constants, so they can't drift), a free-form directional blend tree per
  filled slot, the Aim idle cell as a turn blend, Any State transitions on stance and weapon, the IK
  pass, and a Grip layer masked to the gun hand. Rebuilding refills the same asset (same GUID) and
  destroys its old sub-assets. Most slots hold stand-ins from Kevin Iglesias's pack until real
  animations exist; swapping one is an edit to the set and a rebuild, never code. The officers' set
  takes the pack's pistol and military clips where a slot exists: Aim idle `Gun_Aim01`, armed Rest idle
  `MilitaryIdle01`, Draw `UnsheatheHips01_R`, Notice `Idle01-MilitaryIdle01`, Lose `Gun_AimPrecise01`,
  Stand Down `MilitaryIdle01-Idle01`, and Get Ups `Knockdown01 - StandUp` and `SleepGround01 - Up` (from the
  back), `Prone01-End` (from the front) and `SitGround01 - Stop` (from sitting). Ruby's pistol is in her left hand and the pack's gun clips are right-handed, so her
  set keeps its plain idle.
- **Beats** (`AnimBeat`; the game side is `EnemyBeat`, see `enemy-ai.md`). Four slots, Draw, Notice, Lose and
  Stand Down, and an Upper Body Mask. Build Controller puts Notice, Lose and Stand Down on a full-body
  **Beat** layer (they plant the feet) and the Draw on a **Beat Upper** layer under the mask, so the legs
  coast to a stop beneath it; a Draw with no mask is left out with a warning, as the grip is without its
  mask. Both sit under the Grip layer, so the hand still closes round the gun. Each state is **scrubbed**
  by the `BeatTime` parameter, the beat's progress from `IAnimatedCharacter.BeatProgress`, not played, so a
  clip of any length fills the tuned time. `CharacterAnimator` opens a layer while the running beat has a
  state on it, and writes `BeatTime` only while a beat runs, so a fading layer holds the end pose. The Beat layer
  has an IK pass (the aimed arm and look are reapplied on it, eased once a frame) so a Lose clip can't drop
  the arm; Beat Upper has none, so the draw clip owns the arm. `IAnimatedCharacter.Beat` and `BeatProgress` have default bodies (none), so Ruby implements
  nothing. **An empty slot is a rule, not a fault:** the stance holds while the officer turns; the set's
  Inspector lists its empty slots and the officer's lists the beats their built controller lacks
  (`BeatSlots`), and with `RUBY_DEBUG_LOGS` a beat with no clip says so once.
- **Get-ups fit how the body lies** (spec `docs/specs/2026-11-25-matched-get-ups.md`). Build Controller reads
  each Get Ups clip's first frame (the humanoid body's `RootQ` and `RootT` curves) and bakes it into the set as a
  `GetUpStart`, plus a mirrored copy of each while **Mirror Get Ups** is on. It makes a state per start (`Get Up 1`,
  `Get Up 1 Mirrored`, ...), each entered instantly on the GettingUp stance with its own `GetUpVariant`, and stores
  the count as the default of `GetUpVariants`. When an officer's body settles, `RagdollState` asks the model's
  `CharacterAnimator.TryPlaceGetUp` before standing it up. It reads the ragdoll's body rotation (`HumanPoseHandler`,
  the same measure as `RootQ`). For each start it finds the turn about world up that best lines the start up with
  the body (the twist of the rotation between them), and how far off what's left is. The best fit wins, and any
  within **Match Slack** (15°) of it are picked between at random, so officers who land alike don't rise in one
  motion. The officer is stood up through `IRagdollBody.Recover(position, facing)`: turned to that yaw, and placed
  so the clip's start offset puts its body on the fallen one. It captures every bone's world pose there, and after
  the Animator runs, the bones ease from it into the clip over the set's **Get Up Blend** (0.3 s), parents first,
  so the body doesn't snap from how it lay. Any other stance ends the blend at once: knocked down again mid-rise,
  the bones are the ragdoll's. Like a beat, the state is **scrubbed** by `GetUpTime`, the game's
  `IAnimatedCharacter.GetUpProgress` (the officer's `RagdollState`, from the clock rather than its physics-step
  countdown, which stepped the clip), so clips of different lengths all end as Get Up Time does. **No match is
  said, not hidden:** no Animation Set on the `CharacterAnimator`, a set whose Get Ups changed since its controller
  was built (its Inspector says so too), or a model that isn't Humanoid warns once. Those rises are a random clip,
  stood up where the body lies. An empty entry in the list, or a clip with no humanoid body curves, is left out
  with a warning. With `RUBY_DEBUG_LOGS`, each rise logs its pick, how far off it was and the runner-up; a selected
  officer draws the landed spine (yellow) and the placement (cyan) for 2 s. The officers' clips start from the back
  (`Knockdown01 - StandUp`, `SleepGround01 - Up`), the front (`Prone01-End`) and sitting (`SitGround01 - Stop`). The
  pack has no get-up from a side, so a body on its side takes the nearer of back or front, and the blend covers the
  rest.
- **The legs follow the body.** The body turns at once, as the game wants; the model keeps its own
  facing while upright. Standing, the head and chest twist toward the aim (Humanoid look-at, chest
  weight 0.8, eased over 0.1 s) up to Twist Limit. Past it the chest drags the legs along rather
  than stopping to wait for them, so the upper body and the gun arm always reach the aim, and the
  feet step round the rest of the way at Turn Speed. Moving, the legs swing to the aim (or the
  body's facing) at Turn Speed. A turn-around past 150 degrees goes the gun hand's way, so the arm
  never crosses the chest. Held, tumbling or getting up, the model is left alone: a ragdolled
  character's live bones hang under it.
- **Turn clips must be feet only, so the turn slots are empty.** Kevin Iglesias's `Turn01` clips
  bake their turn into the pose. Blended in at whatever phase the aim state was in, they turned the
  hips on top of the model's own turn and snapped it away when the feet settled, and the legs
  jumped (in a frame, at Ruby's blend damping of 0). A turn on the spot needs a foot shuffle that
  doesn't turn the body.
- **Root motion is discarded** (an empty `OnAnimatorMove`), whatever the Animator's Apply Root
  Motion says: where the model stands is its body's business, and how it faces is
  `CharacterAnimator`'s.
- **The aim is a level heading, never a point,** from the body to the target, held within 1.5 m and
  eased over 0.08 s. The cursor's spot at Ruby's root height pitched her head and spine down into
  her body; close to her a slight mouse move is a big turn, and the camera's lean keeps the point
  under the cursor drifting. Only the pose uses it: her body, shots and whip still turn instantly.
- **The gun arm** (Humanoid hand IK, a stand-in for pistol-holding animations): aiming, the gun
  hand reaches out from its shoulder along the aim; armed but not aiming, it carries the gun as the
  weapon's poses say (below), because the pack's unarmed walk swings it into the leg. Both points are rebuilt each frame from where the body is, and only the blend, the weight and
  the arm's direction (as an angle round the shoulder) are eased: easing a world position left the
  hand trailing a running Ruby and cut through her chest on a turn. The Grip layer closes the gun
  hand while armed, driven from code because an empty "open" state would write the hand's default pose.
- **Weapon poses are data.** A **`WeaponPoses`** asset (Create > Ruby > Weapon Poses) says how one type of
  weapon is carried: **At Ease** (patrolling, at their post: down at the side) and **Ready** (searching, running
  in, reloading: low in front), each a hand position, a barrel direction and how firmly the arm keeps to it,
  in the model's space. A gun's prefab names its asset on a **`HeldWeapon`**, and `EnemyController` reports the
  poses of whatever is in the hand, so a new gun needs no code. Officers' pistols use `Pistol Poses`. The
  asset's Hold picks the set's clip slots; a new `WeaponHold` still needs slots built for it.
- **The wrist points the barrel, and the gun never turns in the hand.** After the Animator, `PointBarrel` turns
  the hand's bone until the palm (`IAnimatedCharacter.Palm`) points the barrel along the aim, or as the pose says.
  The gun used to be turned toward its target by itself while the aim-walk's unarmed clip swung the wrist, so it
  spun in the fist (64 degrees a second on average, 111 at worst), most visibly in a hold, where they walk slowly
  with the gun up. This runs through every beat, the Draw included: that clip draws a sword, and left to its own
  wrist it swept a gun already in the hand 77 degrees out to the side. It runs only on their feet.
- **Not there yet:** a gun on the hip and a draw out of a holster (the draw clip is in the set; the free pack has
  nothing for putting one away), and a second hand on a long gun.
- **A shot snaps the arm onto the target.** `GunController` calls `CharacterAnimator.SnapToTarget`
  in `Update`, which puts the heading, the head and chest and the gun arm exactly on the cursor in
  that frame's pose, and spawns the bullet in `LateUpdate`, after the Animator has posed her. Every
  shot leaves the barrel and flies along it to the cursor, on the click. Between shots the arm keeps
  its easing: a shot from wherever the trailing muzzle had got to left from her side or behind her,
  and the player couldn't tell where a bullet would come from or go. A wait for the arm, and a fast
  spin when the cursor crossed her, were tried first and dropped: clicks felt late. The arm points
  along the aim from its shoulder, so close in a bullet runs a few degrees inward of the barrel.
- **Settings:** officers Twist Limit 70, Turn Speed 360, right hand; Ruby 60, 720, left hand (her
  pistol is in her left hand).
