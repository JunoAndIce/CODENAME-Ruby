# Impact damage and ragdolls

Split out of `CLAUDE.md` to keep the per-prompt context small. Read it before changing this system, and keep it current when you do.

#### Impact damage

One formula for every hit (spec: `docs/specs/2026-10-08-impact-damage.md`). **`ImpactDamage`**
(`Core/`, on anything that can be hurt) finds its `Health` and `IKnockdown` on its own object or a
parent, so each bone of Ruby's ragdoll carries one and hurts Ruby. It measures each contact's closing speed
(`collision.relativeVelocity` along the contact normal, taken before the solver absorbs it). Below
the shared **`ImpactRules`** asset's Knockdown Speed nothing happens, for any weight. At or above
it, the body takes `Damage Scale × speed × √(hitter mass / Reference Mass)`, the hitter being the
other body, or its own mass against anything fixed, and is knocked down through **`IKnockdown`**,
whose owner decides what that means. Each body in a hit carries its own `ImpactDamage`, so both
sides are hurt; walls and props have none, so they only deal. Once per contact
(`OnCollisionEnter`): pinned against a wall isn't a hit every step, but each bounce is. A hit
from a body sharing the same `Health` doesn't count: a falling ragdoll's arm striking its own chest
isn't a hit. **Nothing on Ruby's chain hurts her:** while the tether holds a host, hits between
anything under Ruby and anything under the host count for nothing, either way
(`ImpactDamage.SetHarmless`, set by the `Tether` and cleared in `End`). They still bump. Without it,
a host reeled in while she walked toward it, or one slipping out of her spin into her, closed fast
enough to knock her down. Off the chain it's an ordinary body again, after a throw's pass-through.

**A hit has to happen to count.** A host is switched to continuous collision detection the moment
the tether attaches, and left that way: a thrown 20 kg crate leaves at about 90 m/s, almost a metre
per physics step even at 100 Hz, and discrete detection lets it skip clean through a 0.7 m enemy.

**Any fast hit counts, walking included**, so Knockdown Speed must stay above walking plus chasing
speed (Ruby 15 + an enemy's chase, about 25), and a swing only hurts once Spin Speed passes it.
Damage is big from the threshold on purpose: fast enough to knock a character down usually kills.

`EnemyController.KnockDown` ragdolls the enemy at the velocity the hit left it with; held on the
chain or already down, the hit only hurts, so a swung enemy keeps swinging. **`KnockDown(launchVelocity)`**
does the same at a given velocity instead, under the same guards: the chain's clothesline (see `grapple.md`)
floors an enemy along its sweep, and nothing outside a character writes its velocity, so the owner launches it.
`KnockDown()` is that with the body's own velocity; Ruby implements both, though nothing calls the second on her. **Getting up:** once a
survivor's body settles, `RagdollState` stands it up and holds it still for Get Up Time (1 s) before the
table sends it hunting, while the officer set's get-up clip that best fits how the body lies is scrubbed across
that time. The model's `CharacterAnimator.TryPlaceGetUp` picks it and says where to stand the officer and which
way to face them so the clip starts on the body, through `IRagdollBody.Recover(position, facing)`; plain
`Recover()` stands it on the pelvis facing the root's way (Ruby, a grab mid-tumble, no match). See `animation.md`. Getting up, it's standing
again: a hit at Knockdown Speed floors it once more (`RagdollState.Relaunch`, since `SetState` can't
re-enter Ragdoll and would drop the knockdown silently). `RagdollState.Standing`
covers the get-up and the moment after it before the table moves on: done in a physics step, it's
sent hunting in the next `Update`, and a hit in between still meets a standing enemy.

**Dead enemies are corpses, never destroyed.** `DeadState` darkens the enemy (`EnemyBodyState.Darken`,
Corpse Brightness through MaterialPropertyBlocks, so shared materials are untouched) and keeps its
body, which the chain can still grab, swing and throw . The state
tracks the body: **held** while the rope has it (a death mid-swing stays on the chain, read from
`EnemyController.IsHeld`), **loose** while it tumbles, and **at rest** once settled, frozen with
trigger colliders (`IRagdollBody.Rest`), so Ruby and enemies walk over it and nothing collides with
it. Grabbing hangs it limp on the chain like a living enemy (`Hold`, below); a throw or drop lets it
tumble on (`DeadState.LetGo`), and it hits like any body. A corpse takes
no more damage. The tether reports `Grabbed` when it takes the host.

`PlayerController.KnockDown` ragdolls Ruby (her `SkeletonRagdollBody`) and takes her control away,
the one deliberate exception to "never take movement away": `_downed` stops movement, aim and the
gun (`CanShoot`), and `IGrappleUser.CanAct` makes the grapple stand down (`StandDown`: lets go of
whatever it holds, calls back a whip in flight, clears the trail and any charge). The grapple checks
it in `FixedUpdate` too, because a knockdown lands in a collision callback that can fall between a
physics step and the next `Update`. Alive, she gets up once the ragdoll settles. **Dead, she
restarts the level:** she lies where she fell for Restart Delay (2 s), then
`PlayerController.RestartLevel` loads her scene again by its Build Settings index, so everything is as it began:
officers, bodies, props, guns, what the AI knows, and Ruby where she was placed with her health and bullets (the
user's ruling, 2026-11-26). Reloading rather than putting each thing back, which would miss whatever a later system
adds. It replaced an early revive at a Revive Point that left the level as it was, so officers who had killed her lost
sight of her and searched. A scene missing from Build Settings can't be reloaded: an error, and she stays down. The
pool's holder survives a load (`DontDestroyOnLoad`), so the new `ObjectPoolManager` switches the old one off and
destroys it, bullets in flight and all, before making its own. A death without a knockdown still knocks her down, so
the restart always comes. A body that never quite settles (a limb jittering
at rest) keeps a living Ruby down; it's rare, and there's no time limit on getting up yet.

#### Ragdoll seam

`IRagdollBody` keeps how a body ragdolls out of the characters that use it. It reports
`IsSettled` once the body has stayed slow for a while, and `Rest` lays a body to rest (frozen, its
solid colliders made triggers). Every other call (`Ragdoll`, `Hold`, `Recover`) wakes it first, so
a body can't be left frozen by accident. `Hold` hangs a body on the chain (see **Hung on the chain**). `ApplyHit` lands an impulse at a point on a ragdolling body (a bullet's
knockback) and does nothing otherwise. The capsule backend, `CapsuleRagdollBody`, is gone: officers
ragdoll on their skeletons too.

**`SkeletonRagdollBody`** (Ruby, and officers on `HumanM_Model`) ragdolls a humanoid rig. It goes on the **root**, beside the
capsule, not on the model, and it's model-agnostic with nothing to wire. It finds the pelvis
through the Humanoid Avatar (`Animator.GetBoneTransform(HumanBodyBones.Hips)`), and takes as bones
the pelvis and every *jointed* Rigidbody under it, so a gun held under a hand bone isn't one. A new
model needs a Humanoid import with **Optimize Game Objects off** (on, its bones don't exist as
GameObjects and the Hips lookup fails), the Ragdoll Wizard on its prefab, and `ImpactDamage` on each
bone. The wizard's masses only set proportions.

- **The Ragdoll Wizard deletes every collider, Rigidbody and joint under the bones it sets up.** A
  gun held under a hand bone loses its collider (its Rigidbody survives, since `Gun` and `Weight`
  require one), and the gun then falls straight through the floor when it's dropped or popped.
  After running the wizard, revert the removed collider override on the gun.
- **The officer's bones:** `B-hips` (Pelvis), `B-thigh` (Hips), `B-shin` (Knee), `B-foot` (Foot),
  `B-upperArm` (Arm), `B-forearm` (Elbow), each `.L` and `.R`, then `B-spine` (Middle Spine) and
  `B-head`. Leave out `B-spineProxy`, `B-root`, the `B-handProp` bones and anything ending `_Skel`.

- **Standing:** the Animator runs, the bones are kinematic with their colliders off, and the root
  capsule collides and carries her whole weight. The bones are forced to this in `Start`, whatever
  the prefab says.
- **Ragdolling:** the Animator and capsule go off, and the bones go live (continuous detection)
  sharing 98% of `Weight.TotalMassKg` in the wizard's proportions. The root keeps 2% and rides the
  pelvis on a `ConfigurableJoint`, so the camera, the AI and the chain still follow her root.
  - It's a joint rather than moving the root after the pelvis, so the root moves with the body as
    a physical body. Held on the chain it lets go, and the root leads instead.
- **Hung on the chain** (`Hold`), alive or dead: the body goes live, or stays live if it was down, but
  the chain still moves one solid body, the root. Its capsule comes back on, stood where the body lies
  at the body's full weight, and the bones hang from it.
  - **Why not pull the limp body itself:** that was tried four ways on 2026-10-24 (`b60450b`). Limbs
    dragged on the floor and ground the spin down, the legs hung to the floor however the body was
    lifted, and driving the chest round fast enough to clear the floor stretched the model.
  - **Hauled, not snapped:** a `ConfigurableJoint` (made in `Start`, while the body stands, so its rest
    rotation is upright) pulls the chest to the capsule's chest height on a spring (Hang Frequency,
    Hang Damping) and turns it upright (Hang Angular Spring and Damper). A body grabbed off the floor
    is hauled up over a moment, not stood in one frame.
  - **Stood on the ground, not on themselves:** the capsule stands on the highest thing under the pelvis
    that isn't part of the body. By the grab the limbs are solid, and taken for the ground they stood a
    grabbed enemy a metre up on their own thighs.
  - **Over a counter:** pulled at something the chain lies over (the front desk), they are lifted over its
    top and come down on the far side (`Tether.HaulOver`, under The tether in [grapple.md](grapple.md)).
    Something that stops the chain, a crate or a cabinet, stops them too.
  - **Light, sliding limbs:** the bones weigh Hang Bone Mass of their share, so they follow the
    capsule without tugging it, and take the capsule's frictionless material, so the legs slide over
    the floor instead of catching. They don't collide with the capsule.
  - **No whip:** a limb moves no faster than Hang Limb Speed off the capsule's velocity, and turns
    no faster than Hang Limb Spin (`TrailingVelocity`). Uncapped, the light limbs snapped round at two
    or three times the body's speed: a forearm hit the floor at 54 m/s on the grab, and a shin knocked
    an enemy down at 76 m/s.
  - **No self-harm:** the bones' `ImpactDamage` is off while hung, so a limb striking something isn't
    a hit on the body. The capsule's hits count, as for any held body.
  - **Arms at attention:** each upper arm is pulled down along the body (hips from head) and each
    forearm straight on from it (`TurnToward`, at Arm Bind Frequency). The Wizard's shoulder limits
    are round the rig's T-pose and stopped a lowered arm about 36° short of the side, so while hung
    the shoulders may swing 95°, and get their own limit back on release.
  - **Off the chain:** `Ragdoll` (a throw or drop) and `Recover` end the hang; the body is already
    limp and tumbles on at the chain's velocity. The Animator stays off throughout, so the Restrained
    clip shows nothing on an enemy.
  - The rope never wraps on a character's limbs (`ChainStops` lets through anything under an `IGrabbable`).
  - Both anchors are set to zero: Unity starts a new joint at (0, 1, 0), which held the root a
    metre under the pelvis, under the floor once she lay down.
  - Jointed neighbours don't collide with each other, which is Unity's joint default, but other
    limbs do (a forearm against the chest), so the body reads as solid.
  - Whatever meets her body meets one bone at its own mass. Impact damage reads that mass, and one
    body touching several limbs is several contacts, so a crate across two limbs hurts her twice
    (the per-contact rule, applied per limb). `PushLimit` reads it too, so an officer walking into
    her shoves her limbs aside rather than being blocked by her 60 kg.
- **Kept in one piece** (`LimbKeeper`, a plain class each `SkeletonRagdollBody` owns), loose or hung on the chain.
  Limbs used to stretch across a room or stay on the far side of a wall, for two reasons with a cure each:
  - **Mended after each step.** Continuous detection stops the one bone that hits and lets the others fly on for the
    rest of the step (up to 0.7 m at a full throw's 72 m/s), and the solver took several steps to pull them together.
    `Mend` runs after the physics step and before the body is drawn (`WaitForFixedUpdate`): it moves bones toward each
    other until no joint is more than about 5 cm open, never into anything solid. It moves positions only, so the
    fall and its hits stay the solver's.
  - **Freed from walls.** Standing, the limbs have no colliders, so an arm or leg can be inside a wall when the body
    goes limp, and past the wall's middle it was pushed out of the far side. `FreeCaught` follows each limb from the
    pelvis out; one that runs through a wall's side passes through that one wall and is drawn back at 3 m/s until it's
    clear, then the wall is solid to it again. Each one is logged (`DebugLog.Info`). Only things that can't be pushed
    count, and never floors or tops.
  - **Don't use speculative detection on the bones.** It cures the stretching too, but it counted near misses as
    hits: of 16 bodies thrown past someone, 15 hit instead of 9, some from half a metre away. More solver iterations
    or joint projection alone didn't cure it.
- **Calm:** once every bone is slower than Calm Speed (1 m/s), the bones take Calm Angular Damping
  (2) in place of the wizard's own (0.05); any bone faster again, a hit or a shove, gives them their
  own back, and every `Ragdoll` starts on it. The wizard's damping let a limb rock inside its joint's
  limits, or a head roll on the floor, almost forever, so bodies never settled and never got up
  (measured: 12 of 30 thrown officers still unsettled at 9 s, 3 of 30 with calm damping, and those
  settled later). Only linear speed decides calm, so a throw tumbles and spins as before. What's
  left of a slow settle (most bodies by 3 s, the odd one at 8–9 s) is limbs rocking slowly on their
  hinges, reversing every few tenths of a second; it isn't elbows or knees chattering on their 0°
  limit. Joint limit Contact Distance 5 instead of the automatic 0 didn't help (15 bodies each way).
- **Settled:** every bone stays below Settle Speed and Settle Angular Speed for Settle Time. Only
  the pelvis being still isn't enough, because a limb still swinging means she hasn't landed.
- **`Recover`** stands the root up on the ground under the pelvis, facing as before (or, given a
  position and facing, on the ground under that point, turned that way: a matched get-up), restores the
  weight and the capsule, then evaluates the Animator at once, so the mesh doesn't flash its ragdoll
  pose for a frame.
- **`ApplyHit`** lands Hit Local Share (0.3) of the impulse on the limb nearest the point, so a
  shoulder shot twists her. The rest is the same velocity change on every body, so no single joint
  takes the whole push and tears.
- Her model sits at local Y −1 under the root, so its feet meet the capsule's bottom.
- Ruby is `Assets/Prefabs/Red.prefab`. Its model is an unpacked copy of the School Girl rig, not a
  nested `Player.prefab`, so her bones, ragdoll and gun are edited on `Red` itself; changes to
  `Player.prefab` don't reach her. The School Girl FBX exports its skeleton root, `UnrealRoot`,
  2.42 m off the model's origin; on `Red` it's zeroed, so Prefab Mode shows her inside her capsule.
  In Play the Humanoid Animator places her hips relative to the model either way, so never move the
  capsule to match her default pose.

`GrabbedState` keeps the body **dynamic**: the tether moves its host by writing velocity, and a
kinematic body would silently ignore it and hang frozen instead of being dragged.
