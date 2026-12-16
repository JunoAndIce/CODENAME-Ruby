# The Crate Fight Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Officers who see Ruby duck behind cover hold the place she went down, take cover of their own, keep her
pinned with fire and reloads, watch with per-model discipline, and work her out with tactics by headcount.

**Architecture:** All inside Aggro, run by the fight (spec, Approaches A). The `Fight` gains a held
`HidingPocket`, cover claims and roles; `FightBoard.Advance` decides, refreshes and deals them before any enemy
ticks (Intel runs at -20). Each officer acts out their part through a new plain class, `EnemyCover`, owned by
`EnemyController` and called from a new branch at the top of `AggroState.FixedTick`. Ammo lives in `Ruby.Weapons`
(`Gun`), knowing nothing of the game.

**Tech Stack:** Unity 6000.5.10f1, C# 9, the project's assemblies. No tests exist: verification is
`python tools/compile_check.py` (exit 0) and the user's play-test at each gate.

**Spec:** `docs/specs/2026-11-25-crate-fight.md`, approved 2026-11-25. Rulings in the user's words are in
`docs/specs/2026-11-24-enemy-states-0.3.md`, **Decided**. Read both before any task.

## Global Constraints

- **The two-axis rule:** no new states and no new table rows. Firing runs every frame beside whatever the role does.
- **States never name states;** the table reads bools. `LostPlayer` must read nothing a Tick or FixedTick wrote
  (`AggroState.cs:57-59`): every pocket result it reads is written by `FightBoard.Advance`.
- **No serialized field moves** into plain classes. Officer tuning on `EnemyController`, gun tuning on `Gun`,
  fight-wide tuning on `Intel`, each `[SerializeField] private` with an expression-bodied property and a tooltip.
- **`Ruby.Weapons` never references `Ruby.Game`.**
- **One scratch flood at a time** through a `FloorReach`; collect, `End`, then work it out (as `HuntPlan.TryBuild`).
- **No silent fallbacks:** every case without an answer warns; every ruled case logs (`DebugLog.Info`, once per
  officer per pocket where it would repeat) and shows in the overlay.
- **Never write a character's Rigidbody velocity;** move through `EnemyMovement` (`WalkTo`, `Stop`, `FaceToward`).
- **Cover is judged by live raycasts,** never tags or baked lists.
- **Enemies are they/them** in code, comments, logs, tooltips and docs; Ruby is she.
- **No namespaces.** Comments say why, naming the failure avoided. Gizmos for everything spatial.
- **Before any CLI step that touches the Editor, check it isn't in Play** (the user play-tests in it). The offline
  compile check is always safe.
- **Branch:** work on a new branch `enemy-states-0.3` from `main` once `ruby-character` (PR #15) is merged; commit
  only with the user's okay at each gate, with this repo's commit style (imperative subject, prose body).
- Code inside `#if RUBY_DEBUG_LOGS` isn't compiled by `compile_check.py`: say so in the gate when a task adds any.

## Review Focus

Failure modes no gate below exercises by default, most likely first. Each is added to its owning task's gate.

1. **A crate pushed or thrown mid-hold** (the chain can move crates): cover that no longer shields must be dropped at
   the next pick, not held. → Task 3 gate, step 7.
2. **Ruby killed or knocked down while hidden** (a thrown body hits her): `PlayerIsUp` false; officers must not
   suppress a downed Ruby forever or charge a body. → Task 5 gate, step 6.
3. **The whole fight grabbed or killed but one** mid-pinch: the recount must hand the last one the Watcher role
   within a second, with no stale cover claim. → Task 6 gate, step 6.
4. **Ruby hides next to a wall on no walkable ground** (her cell blocked on the grid): the pocket flood starts from
   the nearest reachable cell and logs it, as `AggroState.Exit` does. → Task 2 gate, step 8.
5. **Two officers' pockets on different floors** (stairs): one fight per floor already; a pocket must be built on
   the fight's floor and warn if V is off it. → Task 2 gate, step 8.

---

### Task 1: Ammo and reloads

**Files:**
- Modify: `Assets/Scripts/Weapons/Gun.cs` (fields after `_fireCooldown`, `TryFire` at 178)
- Modify: `Assets/Scripts/Weapons/GunHolder.cs` (beside `InRange`, 118)
- Modify: `Assets/Scripts/States/AggroState.cs` (`Shoot`, 500-530)
- Modify: `docs/architecture/weapons.md`

**Interfaces:**
- Produces: `Gun.MagazineSize : int`, `Gun.ReloadTime : float`, `Gun.RoundsLeft : int`, `Gun.IsReloading : bool`,
  `Gun.Reload() : void`; `GunHolder.IsReloading : bool` (false unarmed), `GunHolder.Reload() : void`.

- [ ] **Step 1:** Add `[SerializeField, Min(1)] private int _magazineSize = 6;` and
  `[SerializeField, Min(0f)] private float _reloadTime = 2f;` to `Gun` under Shot, with tooltips ("Rounds before a
  reload: the reload is Ruby's window."). A gun starts full. `Reload()` starts a reload unless one is running or the
  magazine is full; `IsReloading` is true until `ReloadTime` has passed, and the magazine refills when it ends
  (lazily on read is fine: there is no `Update` to hang it on). `TryFire` refuses while reloading or empty, takes a
  round per shot, and starts a reload itself on the last round. **Rounds stay with the gun** through drops and
  pickups.
- [ ] **Step 2:** `GunHolder.IsReloading => IsArmed && HeldGun.IsReloading`; `GunHolder.Reload()` forwards when armed.
- [ ] **Step 3:** In `AggroState.Shoot`, while `Enemy.Arms.IsReloading`: `Firing = false`, `Aiming = false`,
  `Enemy.Arms.Lower()`, return. The stance reads `Aiming`, so the arm drops for the reload with no new clip.
- [ ] **Step 4:** `docs/architecture/weapons.md`, Weapons: a bullet on magazines and reloads (values, rounds stay
  with the gun, the arm lowers, Ruby's revolver has none).
- [ ] **Step 5:** Run `python tools/compile_check.py`. Expected: exit 0.
- [ ] **Step 6: Play-test gate (the user).** An open fight: an officer fires six shots at 0.8 s apart, lowers the
  arm for 2 s, resumes. A dropped half-empty gun picked up by Rearm fires its remaining rounds, then reloads.
- [ ] **Step 7:** Commit on the user's okay: "Give officers' guns magazines and a reload".

### Task 2: The held pocket

**Files:**
- Create: `Assets/Scripts/Enemies/HidingPocket.cs`
- Create: `Assets/Scripts/Enemies/EnemyCover.cs`
- Modify: `Assets/Scripts/Enemies/Fight.cs`, `Assets/Scripts/Enemies/FightBoard.cs` (`Advance` 94, `PlanHunt` 119)
- Modify: `Assets/Scripts/Enemies/Intel.cs` (field and property; the per-fight gizmo at 598)
- Modify: `Assets/Scripts/States/AggroState.cs` (`LostPlayer` 60, `Tick` 213, `FixedTick` 235, `Enter`/`Exit`)
- Modify: `Assets/Scripts/EnemyController.cs` (`Cover` built in `Awake` beside `Beat`, 287)
- Modify: `docs/architecture/enemy-ai.md` (a new **The crate fight** section after **Fights**)

**Interfaces:**
- Produces:
  - `Intel.PocketReach : float` (`[SerializeField, Min(0.5f)] private float _pocketReach = 3f;`).
  - `HidingPocket`:
    - `static bool TryBuild(RubyFact vanish, Fight fight, float reach, Intel intel, out HidingPocket pocket)`
    - `RubyFact Fact`, `Vector3 Origin`, `Vector3 Centre`, `IReadOnlyList<Vector3> Cells`,
      `IReadOnlyList<PocketExit> Exits`
    - `bool IsFrom(RubyFact fact)` (same time, within 0.01 m, as `HuntPlan.IsFrom`)
    - `bool KnownBy(EnemyController who)` (their newest Red fact `IsFrom` this pocket's fact, or a newer one within
      `reach` of it: see step 6)
    - `bool Near(Vector3 point, float reach)` (flat distance to the nearest cell ≤ reach)
    - `void Refresh(IReadOnlyList<EnemyController> members)`, which re-tests sight to every cell and exit
    - `bool SeenWhole` (after `Refresh`: every cell seen by a watching member)
  - `struct PocketExit { Vector3 Cell; bool PastReach; EnemyController Watcher; bool Watched => Watcher != null; }`
  - `Fight`: `HidingPocket Pocket`, `void SetPocket(HidingPocket pocket)` (keeps cover claims and roles),
    `void ClearPocket()` (drops them too), `bool PocketFoundEmpty`, `void MarkPocketEmpty()`.
  - `EnemyCover` (built `new EnemyCover(this)`, exposed `internal EnemyCover Cover { get; private set; }`):
    `bool Holding` (`Fight?.Pocket != null && Fight.Pocket.KnownBy(enemy) && CurrentState is AggroState`),
    `bool Watching` (true in this task; Task 4 adds discipline), `Vector3 AimPoint`, `bool Aims`,
    `void FixedTick(bool inSight)`, `void Reset()`.

- [ ] **Step 1:** `HidingPocket.TryBuild`: flood from `vanish.Position` out to `reach` through the fight's floor
  `FloorReach`, collect the reached points, `End`, then work it out, mirroring `HuntPlan.TryBuild`. A cell is
  **hidden** when no member in `fight.Members` (alive, in Aggro) has a clear eye line to it
  (`Vision.HasClearSightFrom(member.EyePosition, cellAtRubyHeight, null)`, where `cellAtRubyHeight` is the cell at
  the height of Ruby's root when she vanished). The pocket is the hidden cells joined to V. **Exits** are its cells
  next to a seen reached cell, or within one cell of the flood's edge (`PastReach = true`). V on no grid, off the
  fight's floor, or with no hidden cells: return false with a warning naming the case. A blocked V floods from
  `Navigator.TryGetNearestReachable` and logs it.
- [ ] **Step 2:** `Refresh`: a cell or exit is seen when a member with `Cover.Watching` has a clear line to it. Each
  exit records the first such member as `Watcher`. `SeenWhole` when every cell is seen. Budget: at most every
  0.2 s per pocket (a field on the pocket), or at once when a member's `Watching` changed since the last refresh.
- [ ] **Step 3:** `FightBoard.HoldPocket(Fight fight)`, called in `Advance` before `PlanHunt`, in this order:
  - **Clear** the pocket when a member in contact sees Ruby farther than `PocketReach` from it
    (`!Pocket.Near(player, reach)`): she's in the open; log it.
  - **Build or re-flood** when a member's newest Seen fact is newer than the pocket's (or there is no pocket), no
    member is in contact, the fact isn't `VanishPending` (wait for the call-out, as `PlanHunt` does), and a member
    who saw her (their own fact is `Knowledge.Seen` and from this vanish) stands within `ViewRange` of V. A re-flood
    near the old pocket (`Near(V, reach)`) uses `SetPocket`, keeping claims and roles; otherwise `ClearPocket`
    first. Beyond `ViewRange`: no pocket; log once per fact ("too far to hold: they cover the ways out").
  - **Refresh**, then when `SeenWhole` and nobody is in contact, `MarkPocketEmpty()` and log it.
  - A pocket stays until cleared, found empty and every holder has left, or the fight closes.
- [ ] **Step 4:** `PlanHunt` skips any hunter for whom `fight.Pocket?.KnownBy(hunter)` is true, and releases their
  slot.
- [ ] **Step 5:** `AggroState`:
  - `LostPlayer`: right after the contact check, when `Enemy.Cover.Holding`, return `Enemy.Fight.PocketFoundEmpty`.
  - `Tick`: `_lostTimer` doesn't count while `Enemy.Cover.Holding`.
  - `FixedTick`: after the `Drawing` block, `if (Enemy.Cover.Holding) { ReleaseSpot(); _looking = false; Enemy.Cover.FixedTick(inSight); HoldShoot(inSight); return; }`.
    `HoldShoot`: when tracked, up and in range, fire at her as `Shoot` does; otherwise `Aiming = Enemy.Cover.Aims`,
    `AimPoint = Enemy.Cover.AimPoint`, and aim or lower. The reload rule from Task 1 applies first.
  - `Enter`/`Exit` call `Enemy.Cover.Reset()`. `Exit`'s search request already starts from the newest fact, which
    is the pocket's V: add a log line naming "the pocket was found empty" when that's why.
- [ ] **Step 6:** `KnownBy`: a member knows the pocket when their newest Red fact is from it (they saw her vanish,
  or heard the call-out: no psychic knowledge), or is a newer Seen fact within `reach` of it (she popped out and
  ducked back).
- [ ] **Step 7:** `EnemyCover.FixedTick` for this task: stop where they stand, face `Pocket.Centre`, `Aims = true`,
  `AimPoint = Pocket.Centre`. Gizmos: selected officer, a line to `AimPoint`; `Intel` selected in Play, each held
  pocket's cells (small squares), exits (green when watched, grey otherwise, a ring when `PastReach`).
- [ ] **Step 8:** `enemy-ai.md`: **The crate fight** section (held, the pocket, Lose Sight Time waits, found empty,
  pop-out within reach, too far to hold). Run `python tools/compile_check.py`. Expected: exit 0.
- [ ] **Step 9: Play-test gate (the user).**
  1. Ruby ducks behind a crate in an officer's sight: they hold, gun on the crate, and don't search after 4 s.
  2. She creeps out along the shadow: when an officer next sees the whole pocket empty, they search at once.
  3. She pops out and ducks back: they keep holding.
  4. She ducks more than 12.5 m from everyone who saw her: they cover the ways out, as before.
  5. (Review Focus 4, 5) Behind a crate against a wall: logs the nearest reachable start. Two floors: no pocket
     across floors; warns.
- [ ] **Step 10:** Commit on the user's okay: "Hold the place Ruby ducks behind cover".

### Task 3: Officer cover

**Files:**
- Create: `Assets/Scripts/Enemies/CoverSpots.cs`
- Modify: `Assets/Scripts/Enemies/EnemyCover.cs`, `Assets/Scripts/Enemies/Fight.cs`, `Assets/Scripts/Enemies/FightBoard.cs` (`Prune` 182)
- Modify: `Assets/Scripts/PlayerController.cs`, `Assets/Scripts/EnemyController.cs`
- Modify: `docs/architecture/enemy-ai.md`

**Interfaces:**
- Consumes: Task 2's `HidingPocket`, `Fight.Pocket`, `EnemyCover`.
- Produces:
  - `PlayerController.MuzzleHeight : float` (her Fire Point's height above her root, read live from the
    `GunController` found in her children at `Awake`). None found: `LogError` at `Awake`, and it returns `NaN`.
  - `EnemyController.CoverMoveFactor : float` (`_coverMoveFactor = 0.6f`, `Range(0.1f, 1f)`) and
    `PeekStep : float` (`_peekStep = 1f`, `Min(0.25f)`).
  - `struct CoverSpot { Vector3 Stand; Vector3 Peek; bool Low; }` (`Peek == Stand` when `Low`).
  - `CoverSpots`:
    - `static bool TryPick(EnemyController who, Fight fight, HidingPocket pocket, CoverAsk ask, out CoverSpot spot)`
    - `static bool IsShielded(Vector3 stand, HidingPocket pocket, float muzzleHeight)`
    - `static bool SeesPocket(EnemyController who, Vector3 from, HidingPocket pocket)`
  - `struct CoverAsk { float? Bearing; bool FarHalf; Vector3? Avoid; }`. `Bearing` is the side wanted round
    `pocket.Centre` in degrees; Task 6 uses it.
  - `Fight`: `ClaimCover(EnemyController who, CoverSpot spot)`, `ReleaseCover(EnemyController who)`,
    `TryGetCover(EnemyController who, out CoverSpot spot)`,
    `IsCoverClaimedNear(Vector3 point, float spacing, EnemyController except)`. `Prune` and `ClearPocket` release
    cover with the firing claim.
  - `EnemyCover.HasCover : bool`, `EnemyCover.NoCover : bool` (the overlay reads both).

- [ ] **Step 1:** `CoverSpots.TryPick`: candidates on rings round `pocket.Centre` across the gun's band (Min
  Distance to Range, as `FiringSpots.TryGetBand`), 16 angles × 3 rings. Filter: walkable, on the floor's chase
  field with `who` (as `FiringSpots`), `IsCoverClaimedNear` false at `who.SpotSpacing`, not `ask.Avoid`, and on the
  far half of the band when `ask.FarHalf`. Score: closeness to `ask.Bearing` when given (the heaviest weight), low
  over tall, near where they stand, the band's middle. Ray-test the best 4: `IsShielded` and then `SeesPocket` from
  `Stand` (low) or from a **peek point** `PeekStep` to either side across the line to the pocket (tall). Test at
  most 6 exits per candidate, spread round the pocket.
- [ ] **Step 2:** `IsShielded`: every tested exit, raised to `muzzleHeight` above the floor, has no clear line to
  `stand` at chest height (the officer's root height), blocked by anything solid but characters (the sight
  blocker test). `NaN` muzzle height: false, with one warning per fight.
- [ ] **Step 3:** `EnemyCover.FixedTick` replaces Task 2's stand-still:
  - Pick about once a second (staggered ±20%), keeping the current spot unless a new one scores 20% better, or at
    once when a walk to it fails (avoid it 3 s, as `AggroState`'s `AvoidTime`), or it fails `IsShielded`
    (Review Focus 1).
  - Walk to `Stand` at `PatrolSpeed * CoverMoveFactor`, facing and aiming at the pocket the whole way.
  - At tall cover, stand at `Peek` to watch and step back to `Stand` while `Arms.IsReloading`.
  - `Aims` follows Task 2, aimed at the nearest exit.
- [ ] **Step 4:** **No cover** (the spec's rule A):
  - When `TryPick` fails: `NoCover = true`, logged once per officer per pocket.
  - Within gun range of the pocket, hold at a `FiringSpots.TryPick` spot round `pocket.Centre` and keep picking
    cover each second, walking slowly to it once found.
  - Out of range, walk slowly toward the nearest firing spot in range.
- [ ] **Step 5:** Gizmos: selected officer, cover `Stand` (filled square), `Peek` (hollow), a line between, "no
  cover" label when `NoCover`. `enemy-ai.md`: officer cover (shielded and sees, low and tall, slow moves, no
  cover). Run `python tools/compile_check.py`. Expected: exit 0.
- [ ] **Step 6:** Inspector work for the user (not YAML): enough crates and tables in the test room to hide behind
  (one against a wall, one in the open, one low enough to shoot over).
- [ ] **Step 7: Play-test gate (the user).**
  1. Officers move slowly to cover round her crate: over the low one, stepping out from behind the tall one.
  2. At tall cover they step back to reload.
  3. In an open room with no cover they hold in the open and keep firing.
  4. (Review Focus 1) Chain a crate an officer hides behind out of the way: they pick new cover within about a
     second.
- [ ] **Step 8:** Commit on the user's okay: "Have officers take cover round Ruby's hiding place".

### Task 4: Discipline and watching

**Files:**
- Modify: `Assets/Scripts/EnemyController.cs`, `Assets/Scripts/Enemies/EnemyCover.cs`,
  `Assets/Scripts/Enemies/EnemyVision.cs` (`InContactWithPlayer` 80, `CanTrackPlayer` 88),
  `Assets/Scripts/Enemies/EnemySenses.cs` (`Hear` 38)
- Modify: `docs/architecture/enemy-ai.md`

**Interfaces:**
- Consumes: `EnemyCover.Holding`, `HidingPocket.Refresh` (reads `Watching`).
- Produces: `EnemyController.Discipline : float` (`[SerializeField, Range(0f, 1f)] private float _discipline = 0.5f;`
  tooltip: "Set per character model. How steadily they watch a hidden Ruby: 1 never looks away."),
  `EnemyCover.Watching : bool`, `EnemyCover.LookingAway : bool`, `EnemyCover.OnNoise(Vector3 at) : void`.

- [ ] **Step 1:** Look-away, while `Holding` only:
  - Interval `3 / (1 - Discipline)` s; length `Mathf.Lerp(1.5f, 0.3f, Discipline)` s; each drawn ±20% at random.
  - At discipline 0.999 or more they never look away.
  - They look at a fight mate if any, else 90° off the pocket. The body turns there (`Movement.FaceToward`), so the
    cone follows, and `Aims` is false.
  - The constants live in `EnemyCover`, named, with why; discipline is the one knob.
- [ ] **Step 2:** `Watching => Holding && !LookingAway && !Enemy.Arms.IsReloading && !walkingAndFacingAway`. A walk
  between covers counts as looking away only for exits outside the cone, which `Refresh` already catches by testing
  the cone.
- [ ] **Step 3:** `HidingPocket.Refresh` counts a cell or exit as seen only when it's in the watcher's cone
  (`Vision.InCone`) as well as in clear line.
- [ ] **Step 4:** `EnemyVision`: while `_enemy.Cover.Holding`, `InContactWithPlayer` and `CanTrackPlayer` also
  require `InCone(player position)`. Comment why: an officer looking away really isn't looking (the user, "some
  should [take their eyes off her]").
- [ ] **Step 5:** `EnemySenses.Hear`, first thing: when `Cover.Holding` and the stimulus is Ruby's own noise (a
  Gunshot or WhipLanding whose `Source` is under her `PlayerController`, or an Impact whose `Source` isn't a
  `Bullet`), call `Cover.OnNoise(stimulus.Position)`. It ends any look-away and faces the noise for 0.5 s, then
  goes back to watching. Officers' own gunshots never count.
- [ ] **Step 6:** Overlay: exits green while watched, grey while not; selected officer's look point while looking
  away. `enemy-ai.md`: discipline, watching gates sight, noise snaps attention. Run
  `python tools/compile_check.py`. Expected: exit 0.
- [ ] **Step 7:** Inspector work for the user: set Discipline per character model on the prefab(s).
- [ ] **Step 8: Play-test gate (the user).**
  1. A sloppy officer (0.1) visibly glances away every few seconds; a disciplined one (1.0) never.
  2. Ruby slips out past the sloppy one while they look away, and is seen leaving past the disciplined one.
  3. Her gunshot from the crate snaps every look-away back.
  4. A reload counts as looking away.
- [ ] **Step 9:** Commit on the user's okay: "Give officers discipline in watching a hidden Ruby".

### Task 5: Roles: the Watcher, the Holder and suppressing fire

**Files:**
- Create: `Assets/Scripts/Enemies/CoverRoles.cs`
- Modify: `Assets/Scripts/Enemies/Fight.cs`, `Assets/Scripts/Enemies/FightBoard.cs`, `Assets/Scripts/Enemies/EnemyCover.cs`,
  `Assets/Scripts/States/AggroState.cs` (`HoldShoot`), `Assets/Scripts/EnemyController.cs`
- Modify: `docs/architecture/enemy-ai.md`

**Interfaces:**
- Consumes: Tasks 2-4.
- Produces:
  - `enum CoverRole { None, Watcher, Holder, Flanker, Charger, Coverer }`.
  - `CoverRoles.Deal(Fight fight, Intel intel) : void`; `CoverRoles.CountAble(Fight fight, List<EnemyController> into) : int`.
  - `Fight`: `CoverRole RoleOf(EnemyController who)`, `void SetRole(EnemyController who, CoverRole role)`,
    `float LastDeal`, `int DealtCount`.
  - `EnemyController.CoverPatience : float` (`_coverPatience = 8f`, `Min(1f)`).
  - `EnemyCover.Suppressing : bool`, `EnemyCover.SuppressPoint : Vector3`, `EnemyCover.LastSign : float`.

- [ ] **Step 1:** `CountAble`: members in Aggro, armed, not `ProvokedUnseen`, `Pocket.KnownBy`, and within their
  gun's Range of `Pocket.Centre` or walking to cover. Unarmed holders take cover with `CoverRole.None`.
- [ ] **Step 2:** `FightBoard.HoldPocket` calls `CoverRoles.Deal` when a pocket is first held, and on a count change
  with **damping**:
  - A loss by death, a grab or a knockdown re-deals at once.
  - A loss by Rearm or a provoked flip waits 1 s and re-deals only if it still holds.
  - An arrival re-deals at most once a second (`LastDeal`).
  - A Charger is never re-dealt unless they are the one lost.
  - Each deal logs the roles.
- [ ] **Step 3:** In this task `Deal` handles counts 1 and 3+ (Task 6 adds 2 and the pair inside 3+):
  - **1:** the Watcher.
  - **3+:** the member with the longest walk to the pocket is the Holder. The rest are Holders too until Task 6;
    from four on, the extras stay Holders, asking cover with a `Bearing` spread toward exits nobody watches.
- [ ] **Step 4:** Watcher: `CoverAsk.FarHalf = true`, never charges. **Cover Patience** (the user: "they need to see
  Ruby again after 8 or so seconds"):
  - `LastSign` is reset by a sighting or `OnNoise`.
  - After `CoverPatience` without one, they walk cover to cover, slowly, to a spot that `SeesPocket` the cells
    nobody has seen, still in the far half.
  - Log it.
- [ ] **Step 5:** Suppressing fire, a second fire path in `AggroState.HoldShoot`:
  - Not tracking her, with `Cover.Suppressing` (the role is Holder or Watcher, or Coverer before the charge), at
    their cover's watch point, not reloading, and `Enemy.PlayerIsUp`: `Arms.AimAt(SuppressPoint)` and
    `Arms.TryFireAt(SuppressPoint)`.
  - `SuppressPoint` is the exit nearest them, raised to muzzle height, so the bullets strike the cover.
  - `Aiming` true while suppressing.
  - `Firing` stays "shooting at her", as before.
- [ ] **Step 6:** Overlay: each officer's role as a label. `enemy-ai.md`: headcount, damping, Watcher, Holder,
  suppressing fire, Cover Patience. Run `python tools/compile_check.py`. Expected: exit 0.
- [ ] **Step 7: Play-test gate (the user).**
  1. One officer: cover in the far half, steady fire at the crate, reloads, never charges, a careful look from range
     after about 8 s without seeing her.
  2. Three: a Holder fires steadily at the crate.
  3. (Review Focus 2) Ruby knocked down behind the crate: nobody keeps firing at the crate.
- [ ] **Step 8:** Commit on the user's okay: "Deal officers roles round a hidden Ruby: the Watcher and the Holder".

### Task 6: The pair: pinch and double peek

**Files:**
- Modify: `Assets/Scripts/Enemies/CoverRoles.cs`, `Assets/Scripts/Enemies/EnemyCover.cs`,
  `Assets/Scripts/Enemies/Intel.cs`, `Assets/Scripts/EnemyController.cs`
- Modify: `docs/architecture/enemy-ai.md`, `docs/architecture/project-history.md`, `docs/manual/` (and reprint
  `docs/CODENAME-Ruby-Design-Manual.pdf` with headless Chrome), both specs' status lines

**Interfaces:**
- Consumes: Task 5's `CoverRoles.Deal`, `CoverAsk.Bearing`.
- Produces:
  - `Intel.PinchAngle : float` (`_pinchAngle = 100f`, `Range(30f, 180f)`).
  - `EnemyController.PinTime : float` (`_pinTime = 2f`, `Min(0f)`) and `PeekDelay : float` (`_peekDelay = 0.5f`,
    `Min(0f)`).
  - `CoverRoles.CanPinch(Fight fight, EnemyController a, EnemyController b, out float bearingA, out float bearingB) : bool`.

- [ ] **Step 1:** `CanPinch` succeeds when:
  - each of the two can get cover (or, failing that, a firing spot) that `SeesPocket` on bearings at least
    `PinchAngle` apart round `Pocket.Centre`;
  - and neither's path to theirs passes inside their gun's Min Distance of the pocket.
  - It sizes the two bearings, each officer taking the side nearer them.
- [ ] **Step 2:** `Deal` for 2 (and for the pair within 3+):
  - **Pinch:** two Flankers with those bearings. They move cover to cover, slowly, re-picking toward their bearing;
    whoever is standing still suppresses.
  - **Otherwise the double peek:** the shorter walk to the pocket's nearest corner is the Charger, the other the
    Coverer.
- [ ] **Step 3:** The double peek in `EnemyCover`:
  - Both go to cover. Once both are there and `PinTime` has passed, the Charger walks at `ChaseSpeed` to the
    corner, the walkable cell just outside the pocket beside the exit nearest them, on their own side. They stop
    there and aim round it. They stay on their side and never path into the pocket.
  - The Coverer suppresses until the Charger starts moving (`Suppressing` false from then on). `PeekDelay` after the
    Charger arrives, the Coverer goes to their peek point and watches.
  - The phase lives on the `Fight` (`PeekPhase { Settling, Charging, Peeking }`, set by the board), so both read
    the same phase.
- [ ] **Step 4:** Recount (the user: "survivor backs off and plays it like a lone"): when a pair drops to one,
  `Deal` gives the survivor the Watcher. They walk to far-half cover even mid-charge; log it.
- [ ] **Step 5:** Overlay: the pinch bearings as rays from `Pocket.Centre`, and the peek phase label on the
  `Intel` gizmo.
- [ ] **Step 6:** Docs and gate prep:
  - `enemy-ai.md`: the pinch, the double peek, the recount.
  - `project-history.md`: a dated entry under the 0.3 heading, noting roadmap steps 4 and 5 are now built in this
    form and step 6's "a three never rushes" and "rush when a flanker is downed" are superseded.
  - The design manual: officer section and stats table, then reprint the PDF.
  - Both specs' status: built, awaiting play-test.
  - Run `python tools/compile_check.py`. Expected: exit 0.
- [ ] **Step 7: Play-test gate (the user).**
  1. Two officers, crate in the open: they pinch from both sides, slowly.
  2. Two, crate against a wall: the double peek, the charger at the corner, the second gun 0.5 s after.
  3. Three: as two, with the Holder's steady fire.
  4. Kill one of a pair mid-charge: the survivor backs off to far cover.
  5. (Review Focus 3) Four officers, grab three in turn: the last becomes the Watcher within a second, with no stale
     claim (the overlay shows one cover square).
- [ ] **Step 8:** Commit on the user's okay: "Have pairs pinch or double-peek a hidden Ruby".
- [ ] **Step 9:** Run the end-of-plan reviewer in the background (the user's standing preference), model per
  `measure.py route`.
