# Weapons and pooling

Split out of `CLAUDE.md` to keep the per-prompt context small. Read it before changing this system, and keep it current when you do.

#### Weapons

Spec: `docs/specs/2026-10-11-enemy-weapons.md`. Officers carry pistols (`Gun`, held by a
`GunHolder`). Ruby's revolver (`GunController`, `BulletController`) is a different gun and isn't
part of this system. For now it wears the officers' pistol model: a bare mesh (`EnemyPistol`, with
no `Gun`, Rigidbody or collider, which would make it a loose prop and drop it) under her left hand
bone, `Wrist_L`, so it follows her animation standing and her forearm when she's down. Its `Muzzle`
child is the Fire Point and carries the `GunController`, which finds the `PlayerController` above
it. Shots fly flat from the muzzle toward `AimPoint`, never along the muzzle's own facing: that
swings and tilts with her animated hand, and a bullet flown along it would hit the floor. The pull
snaps her arm onto the cursor first, so the muzzle is on the line when the bullet leaves (see
**Animation**).

- **Bullets** (`Bullet`, pooled) sweep a 0.05 m sphere along each physics step, so a fast bullet
  can't skip through a thin wall. They stop at the nearest thing that stops bullets: anything
  solid, unless its `IBulletTarget` says no. Enemies stop them only while held on the chain (a
  shield), so there's no friendly fire. A bullet does the gun's fixed Damage (30, so one shot kills
  Ruby) and knocks down what it kills. Then it lands the gun's Knockback (240 kg·m/s) on whatever
  takes it (`IKnockback`, only Ruby): after the knockdown, so a killing shot hits her ragdoll, at
  the limb it struck (`IRagdollBody.ApplyHit`), and a shot she survives shoves her about 4 m/s.
  Enemies take no push, so a held shield doesn't budge. It isn't impact damage: under that formula
  a light bullet at the pistol's 40 m/s would do almost nothing.
- **Magazines and reloads** (`Gun`, not Ruby's revolver, which has neither): a gun holds Magazine
  Size rounds (6) and a reload takes Reload Time (2 s). `TryFire` refuses while reloading and takes
  a round per shot; the last round starts the reload itself. With the 0.8 s cooldown an officer
  fires six shots, drops the arm for 2 s, and resumes: that gap is Ruby's window. A gun has no
  `Update`, so the refill is settled lazily on every read of the magazine (`RoundsLeft`,
  `IsReloading`, `Reload`, `TryFire`) once the time is up.
  - **Rounds stay with the gun** through drops and pickups: one dropped half-empty and picked up
    by Rearm fires what's left, then reloads. A reload running when it drops keeps its clock and
    finishes on the floor.
  - `AggroState.Shoot` reads `GunHolder.IsReloading` and, while it's true, sets Firing and Aiming
    false and lowers the arm. The stance reads `Aiming`, so the arm drops with no new clip.
  - Nothing reloads early yet: only an empty magazine does.
- **Held vs loose:**
  - A held gun is kinematic with its colliders off (characters collide with their root capsule
    only), and its **interpolation off**. Interpolation writes the body's own physics history over
    its transform each frame, so a held gun drifted off the hand.
  - A loose gun is a prop (class Small, 20 kg, so a full throw kills an officer). Its grab point is a child listed in Dropped Only, switched on only
    while loose, so the chain takes guns off the floor but never out of a hand.
  - `GrappleNode` resolves its Host and Grabbable on every enable, not once on wake. A gun's grab
    point first wakes in an officer's hand, and resolving it there made grabbing the dropped gun
    grab the officer.
- **The holder:**
  - `GunHolder` finds its starting gun anywhere under the character. `Gun` counts itself held
    whenever a holder is above it, and the two must agree, or a held gun is never fired.
  - **A gun is held by its own Grip**, a child at its handle with Z along the barrel and Y toward the top. `Gun.Hold`
    puts the Grip on the holder's Hand, the palm, at the gun's true size. The starting gun goes through the same
    path at Start, so where the prefab's happens to be placed doesn't matter. A picked-up gun used to copy the
    starting gun's pose, which only fitted a gun of the same shape. A gun with no Grip is an error, and is held by its pivot.
  - It warns when the Hand holds a Rigidbody with no
    Gun, and when the Hand's scale isn't uniform. A gun rarely lies along the Hand's axes, and under
    a non-uniformly scaled Hand Unity shears it.
  - The officer's Hand is `Palm`, a child of their model's right hand bone, `B-hand.R`: Z along the barrel,
    Y toward the top of the gun. It must be under that bone, or the wrist can't point the gun
    (`CharacterAnimator` warns). To move how every gun sits in the fist, move `Palm`, in Play mode, and paste the
    values into the prefab: Prefab Mode shows the T-pose, where a spot that looks like the palm is up the forearm.
  - **The holder never turns the gun.** It stays fixed in the palm, and the character's wrist points it
    (see "The wrist points the barrel" in [animation.md](animation.md)).
- **Adding a gun:** give its prefab `Gun`, a Muzzle and a Grip, and a `HeldWeapon` naming a Weapon Poses asset (share
  `Pistol Poses`, or make one if it is carried differently). No code.
- **Drops:** `KnockDown` and `DeadState.Enter` drop the gun with the body's velocity, so a knockdown
  sends it off at the hit's speed. `EnterGrabbed` pops it out instead: a small hop, Grab Pop Up and
  Grab Pop Out (3 and 2 m/s, fixed constants on `EnemyController`) away from their body, to sell the grab.
  - The gun restores its true world scale (read at Awake) once it leaves the hand, so it can't keep a
    stretch the hand gave it.
  - It's dropped from about a metre in front of the officer, so `Gun.KeepOutOfWalls` casts from the
    holder's centre to the gun's far end and pulls it back toward the officer until it clears
    anything solid. Otherwise one dropped facing a wall started inside it.
  - A loose gun uses continuous collision detection, since a knockdown drop is fast enough to pass
    through a wall in one step; a held one goes back to discrete before turning kinematic.

#### Pooling

`ObjectPoolManager` is a static API backed by an instance that must exist in the scene (the "Pooler"
object) — its `Awake` creates the dictionaries, so calling `SpawnObject` before it runs throws.
Pooled objects **return themselves** (`BulletController` on lifetime expiry). Enemies are *not*
pooled: a dead one stays as a corpse, so pooling them would need `Health` to reset and a corpse to
be cleared.
