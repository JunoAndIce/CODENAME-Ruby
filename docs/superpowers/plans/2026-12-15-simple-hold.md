# The Simple Hold Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the crate fight's cover tactics with the simple hold: close in slowly with guns held, the nearest
goes in to look when Hold Time runs out, then Aggro or search.

**Architecture:** `EnemyCover` becomes `EnemyHold`, a small plain class for one enemy's part (take up after a
reaction pause, close in, wait, lead the check). `FightBoard.HoldPocket` keeps deciding the fight's hold, minus roles
and peeks. Pure decisions (who leads, how a check ends, whether a noise is near) go in a static `HoldRules` so EditMode
tests can pin them. `CoverRoles`, `CoverSpots`, `FlankPlan` and suppressing fire are deleted.

**Tech Stack:** Unity 6000.5.10f1, C# 9, NUnit EditMode tests (`Ruby.Tests.EditMode`).

**Spec:** `docs/superpowers/specs/2026-12-15-simple-hold-design.md` (approved 2026-12-15). Read it first; this plan
argues from it.

## Global Constraints

- Read `CLAUDE.md` and `docs/architecture/enemy-ai.md` (Fights, the hold) before any task.
- No namespaces. Private serialized fields `[SerializeField] private float _name`, exposed by expression-bodied properties.
- Enemies are "they/them" in comments, logs and docs; Ruby is "she". Comments say why, naming the failure avoided.
- Chatter through `DebugLog.Info`; real problems (a lead with nobody to replace them, a hold ending because nobody
  could check) are `Debug.LogWarning`, always on. No silent fallbacks: every fallback the spec names is logged or warned.
- Never write a character's Rigidbody velocity; walk through `_enemy.Movement.WalkFacing(target, reach, speed, faceAt)`
  and stand through `_enemy.Stop()` plus `Movement.TurnToward` / `Movement.FaceTarget`.
- Hold movement speed is `PatrolSpeed * CoverMoveFactor` everywhere (closing in and the lead's walk). Never Chase Speed.
- Each enemy takes up a hold after their own pause (`Random.Range(ReactionTimeMin, ReactionTimeMax)`); leaving one is at
  once. Nothing acts on one frame for the whole fight.
- Rename files with `git mv` together with their `.meta`, so GUIDs survive.
- Before any `unity command` run, check the Editor isn't in Play mode:
  `unity command script eval --project-path "E:/Unity/Projects/CODENAME-Ruby" --code 'return UnityEngine.Application.isPlaying.ToString();'`
  must print `False`. If it prints `True`, stop and ask the user.
- Compile check after every task: `python tools/compile_check.py` from the repo root, exit 0.
- EditMode tests: `unity command test run --caller plugin --skill unity-cli --mode editor --filter Ruby.Tests.EditMode --filter-type assembly --project-path "E:/Unity/Projects/CODENAME-Ruby"`, all pass
  (`EnemyStateTests.LongPauseRoams` is known flaky).
- Don't touch `.unity` / `.prefab` YAML. Leave the user's uncommitted files alone (`git status` before each commit; add
  only the task's files).

## Review Focus

Behaviour the spec implies that EditMode tests can't reach; each is a play check the final review and the user's
play-test confirm, listed in Task 4's play-test list:

1. **A corridor with three enemies**: they string out along it (spacing), and the lead gets past mates standing in it,
   or is replaced by the next nearest with a log line. Nobody stands still behind a mate until Hold Time runs out again.
2. **The lead is grabbed or killed by Ruby mid-walk**: the next nearest member leads, logged; with nobody, a warning
   and everyone searches.
3. **Where she went down is against or inside a crate**: the lead's target snaps to the nearest walkable cell and the
   walk ends there; it never reports "no path" for the crate itself.
4. **Hold Time runs out while every member is still in their reaction pause**: the check waits for the first to take
   up the hold, then starts. It never releases the pocket to the hunt.
5. **Ruby fires from behind the crate in a room, 6 m from where she went down** (beyond Pocket Reach 3 m, same room):
   counted as near, the check starts at once, Hold Time does not restart. Pinned by `HoldRulesTests` in Task 3.

---

### Task 1: `EnemyHold` replaces `EnemyCover`, and the cover tactics go

The one large task: the tactics are interlinked (roles feed cover picks feed the peek feed the check), so they leave
together and the project compiles only at the end of it.

**Files:**
- Rename: `Assets/Scripts/Enemies/EnemyCover.cs` (+ `.meta`) to `Assets/Scripts/Enemies/EnemyHold.cs`, rewritten.
- Create: `Assets/Scripts/Enemies/HoldRules.cs`, `Assets/Tests/EditMode/HoldRulesTests.cs`
- Delete: `Assets/Scripts/Enemies/CoverRoles.cs`, `CoverSpots.cs`, `FlankPlan.cs`, `Assets/Tests/EditMode/FlankPlanTests.cs` (each with `.meta`)
- Modify: `Assets/Scripts/Enemies/Fight.cs`, `FightBoard.cs`, `HidingPocket.cs`, `EnemyGizmos.cs`, `EnemySenses.cs`,
  `EnemyVision.cs`, `Intel.cs`, `SpotFrame.cs`, `FiringSpots.cs`, `HeldSpot.cs`, `PickCadence.cs` (only where they name
  removed types), `Assets/Scripts/EnemyController.cs`, `Assets/Scripts/States/AggroState.cs`,
  `Assets/Scripts/Editor/EnemyControllerEditor.cs` (if it draws removed fields)

**Interfaces:**
- Produces, `EnemyHold` (plain class, owned by `EnemyController`, property renamed `Cover` to `Hold`):
  - `public EnemyHold(EnemyController enemy)`
  - `public bool Holding`, `public bool Searching`, `public bool HoldsPocket`, `public bool HoldPending`: same meaning as
    today's `EnemyCover` members of those names.
  - `public HidingPocket Pocket`
  - `public bool Watching`: `HoldsPocket` and not reloading (read by `HidingPocket`'s watching-only eyes).
  - `public bool AtSpot`: they are the lead and stand where the check goes (within `HeldSpot.Reach`).
  - `public bool LeadFailed`: they are the lead and their walk there ended `Blocked`/no path; cleared when they stop leading.
  - `public Vector3 AimPoint`, `public bool Aims`: as today, without looking away.
  - `public void OnNoise(Vector3 at, Vector3? her)`, `public bool TakeNoise(out float at, out bool placed, out Vector3 her)`: as today, minus look-away and Cover Patience bookkeeping.
  - `public bool CatchUp()`: today's body unchanged apart from `ClearPlace` becoming clearing the stop spot.
  - `public void FixedTick(bool inSight)`, `public void Reset()`
- Produces, `HoldRules` (static, `Ruby.Game`):
  - `public static int PickLead(IReadOnlyList<float> walks, IReadOnlyList<bool> canLead)`: index of the shortest walk
    among those that can lead, `-1` with none. Ties go to the lower index.
  - `public enum CheckEnd { Running, FoundEmpty, Looked, NewLead }`
  - `public static CheckEnd JudgeCheck(bool foundEmpty, bool leadStillHolds, bool leadFailed, bool leadAtSpot)`:
    `FoundEmpty` first, then `NewLead` when the lead no longer holds or failed, then `Looked` at the spot, else `Running`.
- Produces, `Fight`: `Checker`, `CheckSince`, `BeginCheck(EnemyController who, int holdId)`, `EndCheck()` kept;
  `public bool CannotLead(EnemyController who)` and `public void BarFromLeading(EnemyController who)`, the set cleared
  by `SetPocket`/`ClearPocket`. `CheckedAt`, `CheckedHold`, roles, bearings, cover claims, peek phase, deal tracking go.

- [ ] **Step 1: Write the failing tests** in `HoldRulesTests.cs` (class `HoldRulesTests`):

```csharp
[Test] public void LeadIsTheShortestWalk() =>
    Assert.AreEqual(1, HoldRules.PickLead(new[] { 9f, 4f, 6f }, new[] { true, true, true }));
[Test] public void LeadSkipsThoseWhoCannot() =>
    Assert.AreEqual(2, HoldRules.PickLead(new[] { 9f, 4f, 6f }, new[] { true, false, true }));
[Test] public void NoLeadWhenNobodyCan() =>
    Assert.AreEqual(-1, HoldRules.PickLead(new[] { 4f }, new[] { false }));
[Test] public void FoundEmptyEndsTheCheckFirst() =>
    Assert.AreEqual(HoldRules.CheckEnd.FoundEmpty, HoldRules.JudgeCheck(true, false, true, true));
[Test] public void ALeadOutOfTheHoldIsReplaced() =>
    Assert.AreEqual(HoldRules.CheckEnd.NewLead, HoldRules.JudgeCheck(false, false, false, false));
[Test] public void AFailedWalkIsReplaced() =>
    Assert.AreEqual(HoldRules.CheckEnd.NewLead, HoldRules.JudgeCheck(false, true, true, false));
[Test] public void AtTheSpotTheyHaveLooked() =>
    Assert.AreEqual(HoldRules.CheckEnd.Looked, HoldRules.JudgeCheck(false, true, false, true));
[Test] public void OtherwiseTheCheckRuns() =>
    Assert.AreEqual(HoldRules.CheckEnd.Running, HoldRules.JudgeCheck(false, true, false, false));
```

- [ ] **Step 2: Run the EditMode tests.** Expected: compile failure, `HoldRules` not defined.

- [ ] **Step 3: Implement `HoldRules`** with the two methods and the enum above.

- [ ] **Step 4: Rewrite `EnemyHold`** (after `git mv` of `EnemyCover.cs` and its `.meta`). What a hold step does:
  - **Not the lead, closing in:** `WalkFacing(pocket.Fact.Position, reach: gun Min Distance from `FiringSpots.TryGetBand(_enemy, out near, out _)`, PatrolSpeed * CoverMoveFactor, faceAt: aim target)`.
    Stop (stand, gun on the pocket) when within that distance, when `Fight.IsTakenNear(position, HoldSpacing, _enemy)`
    for a point `HoldSpacing` ahead along their heading, or when the walk returns anything but `Moving`
    (logged once per enemy per hold with the `NavResult` and `Navigator.FailureReason`). `HoldSpacing = 1.2f`. A member
    who stops claims their spot (`Fight.Claim(enemy, spot, spot)`) so mates' spacing sees it; the claim goes with the
    hold. Already within Min Distance when they take it up: they stand, no backing off. Unarmed: stand where they are.
  - **The lead** (`_enemy.Fight.Checker == _enemy`): walk to the check spot, the nearest walkable cell to
    `pocket.Fact.Position` that they can reach (`PathGrid.NearestReachable(from: their position, point: Fact.Position,
    maxDistance: Intel.PocketReach, rule: the enemy's prop rule, out spot)`, picked once when they become the lead;
    `false` sets `LeadFailed` with the reason "no reachable ground within Pocket Reach of where she went down"), reach
    `HeldSpot.Reach`, same speed, facing it. `Arrived` sets `AtSpot`; `Blocked`/unreachable sets `LeadFailed`
    (logged). No spacing check for the lead.
  - **Facing and aim:** face Ruby when in sight, a noise of hers for `NoiseFaceTime` (0.5 s), else the pocket's
    nearest exit, as today. `Aims = true` while holding. No looking away.
  - Delete everything else: cover picks, roles, the charge and corner, the Coverer's peek, suppressing, Discipline
    looks, `HoldOrCloseIn`, `SayNoCover`, `CoverFailure`.

- [ ] **Step 5: Trim `FightBoard`:** delete `DealRoles`, `AdvancePeek`, `LossWait`, `ArrivalGap`, `_able`,
  `CheckLimit`, `CheckRunning`; `Prune` drops `ReleaseCover` and `LoseRole`; `CatchUpCover` renamed `CatchUpHolds`.
  In `HoldPocket`, after the found-empty refresh, the check runs as follows (each line logs its reason):
  - `Unseen(pocket) >= HoldTime`, not found empty, no checker: pick with `TryPickChecker` rewritten over
    `HoldRules.PickLead` (walks by `fight.PocketReach(pocket)`, `canLead` = in Aggro, `Hold.HoldsPocket`, not
    `fight.CannotLead`). None yet because everyone is still pending: wait (logged once per hold). Nobody holds or is
    pending: the pocket is released to the hunt, logged "nobody holds it".
  - With a checker, `HoldRules.JudgeCheck(fight.PocketFoundEmpty, InAggro(lead) && lead.Hold.HoldsPocket, lead.Hold.LeadFailed, lead.Hold.AtSpot)`:
    `NewLead`: `BarFromLeading` when failed, `EndCheck`, pick again at once; with none able, `Debug.LogWarning` and
    `fight.MarkPocketEmpty()`. `Looked`: log "looked where she went down: nothing", `MarkPocketEmpty()`.
    `FoundEmpty`: `EndCheck` (the found-empty path already searches).
  - Delete the "give up holding and hunt the ways out" branch: a hold never ends in the hunt after Hold Time.
  - Hold Time is never compared without a check: the check is the only way a hold ends on time.

- [ ] **Step 6: Trim the rest.** `AggroState`: delete `SuppressAtPocket`; `HoldShoot` fires only through `FireAtHer` in
  sight, else aims at `Hold.AimPoint` in range. `EnemyController`: delete `_discipline`, `_randomDiscipline`,
  `_coverPatience`, `_pinTime`, `_peekDelay`, `_peekStep` and their properties; `Intel`: delete `_pinchAngle`. Fix
  every caller the compile check names. `EnemyGizmos`/`Intel` overlays: draw the pocket, each holder's stop spot, and
  label the lead; delete role, cover, corner, look and suppress drawing.

- [ ] **Step 7: Compile and test.** `python tools/compile_check.py` exits 0; EditMode tests all pass, the 8 new ones included.

- [ ] **Step 8: Commit** the task's files only, subject "Replace the cover tactics with the simple hold's close-in and check", body in prose: what went and why (spec), what `EnemyHold` does now.

### Task 2: Any sighting ends the hold

**Files:**
- Modify: `Assets/Scripts/Enemies/FightBoard.cs` (`HoldPocket`), `Assets/Scripts/Enemies/Fight.cs`, `Assets/Scripts/Enemies/HidingPocket.cs`

**Interfaces:**
- Consumes: Task 1's `FightBoard.HoldPocket` and `Fight`.
- Produces: nothing new. Removes `Fight.TrackPopOut`, `PopOutFrom`, `PopOutDistance`, `EndPopOut`,
  `FirstUnjudgedSighting`, `WithdrawPocketEmpty`, and `HidingPocket.WasHiddenAt` if nothing else calls it.

- [ ] **Step 1: Replace the contact branches** of `HoldPocket` (seen far, found, popped out, leaving, seen after found
  empty) with one: `contact && fight.Pocket != null` releases the pocket (also ending any check), logged
  "`{spotter}` sees Ruby at `{her}`: the hold at `{fact}` is over and `{fight}` is back in Aggro". `NoteContact`
  stays. `DecidePocket` still runs only without contact, so her next loss of sight decides a new hold.
- [ ] **Step 2: Delete** the pop-out state from `Fight` and anything only it used.
- [ ] **Step 3: Compile and test** as in Global Constraints.
- [ ] **Step 4: Commit**, subject "End the hold whenever anyone sees Ruby", body: replaces the peek-vs-leaving rule of
  2026-12-13; a peek now drops them to Aggro and her ducking again starts a new hold from closer in.

### Task 3: Her noise near the hold starts the check

**Files:**
- Modify: `Assets/Scripts/Enemies/HoldRules.cs`, `Assets/Scripts/Enemies/Intel.cs`, `Assets/Scripts/Enemies/FightBoard.cs`, `Assets/Scripts/Enemies/EnemyHold.cs`
- Test: `Assets/Tests/EditMode/HoldRulesTests.cs`

**Interfaces:**
- Produces: `public static bool NoiseNearPocket(Vector3 noise, Vector3 fact, float reach, Room noiseRoom, Room factRoom)`
  in `HoldRules`: true within `reach` (flat distance) or when `factRoom != null && noiseRoom == factRoom`.
  `public Room RoomAt(Vector3 point)` on `Intel`: `_roomIndex.SmallestAt(point)`, null with no index (warned once).

- [ ] **Step 1: Write the failing tests:**

```csharp
[Test] public void NoiseWithinReachIsNear() =>
    Assert.IsTrue(HoldRules.NoiseNearPocket(new Vector3(2, 0, 0), Vector3.zero, 3f, null, null));
[Test] public void NoiseInTheSameRoomIsNearPastReach()
{
    var room = new GameObject("Office").AddComponent<Room>();
    Assert.IsTrue(HoldRules.NoiseNearPocket(new Vector3(6, 0, 0), Vector3.zero, 3f, room, room));
    Object.DestroyImmediate(room.gameObject);
}
[Test] public void NoiseInAnotherRoomPastReachIsElsewhere()
{
    var a = new GameObject("A").AddComponent<Room>();
    var b = new GameObject("B").AddComponent<Room>();
    Assert.IsFalse(HoldRules.NoiseNearPocket(new Vector3(6, 0, 0), Vector3.zero, 3f, b, a));
    Object.DestroyImmediate(a.gameObject); Object.DestroyImmediate(b.gameObject);
}
[Test] public void InNoRoomOnlyReachCounts() =>
    Assert.IsFalse(HoldRules.NoiseNearPocket(new Vector3(6, 0, 0), Vector3.zero, 3f, null, null));
```

- [ ] **Step 2: Run; expect** compile failure, `NoiseNearPocket` not defined.
- [ ] **Step 3: Implement** `NoiseNearPocket` and `Intel.RoomAt`.
- [ ] **Step 4: Rewire the noise in `HoldPocket`:** a taken noise no longer calls `fight.NoteSign`. A placed noise
  (`placed == true`) judged by `NoiseNearPocket(her, pocket.Fact.Position, PocketReach, RoomAt(her), RoomAt(fact))`:
  near, with no checker: start the check now (as Task 1's start, without waiting for Hold Time), logged "heard Ruby
  near where she went down (`within reach` / `in the same room, {room}`): `{lead}` goes in now". Near with a check
  running: nothing changes, logged once per hold. Elsewhere: release the pocket, logged as today's far-noise line.
  Unplaced noises (impacts) change nothing about the hold. `EnemyHold.OnNoise` keeps turning them to face it.
- [ ] **Step 5: Compile and test**; the 4 new tests pass.
- [ ] **Step 6: Commit**, subject "Go in on Ruby's noise near the hold instead of waiting longer", body: the user's
  pick A, near = Pocket Reach or the same room; replaces the 2026-11-26 rule that her noise restarts Hold Time.

### Task 4: Docs, manual and the play-test list

**Files:**
- Modify: `docs/architecture/enemy-ai.md` (the hold's sections: rewrite to the spec; delete roles, pinch, double peek,
  suppressing, Discipline, Cover Patience, pop-out), `docs/architecture/project-history.md` (a paragraph: the crate
  fight's tactics replaced 2026-12-15 and why), `docs/manual/design-manual.html` and the reprinted
  `docs/CODENAME-Ruby-Design-Manual.pdf` (headless Chrome `--print-to-pdf`, as the last reprint did), `CLAUDE.md` only if
  a line there names a removed type.
- Create: `docs/plans/2026-12-15-simple-hold-playtest.md`: the five Review Focus cases plus "three enemies on a crate in
  an open room: close in slowly, no shots, nearest goes in at Hold Time, search on nothing".

- [ ] **Step 1:** `grep -rn -i "CoverRoles\|CoverSpots\|FlankPlan\|Discipline\|Pin Time\|Peek Delay\|Pinch\|Charger\|Coverer\|suppress" docs CLAUDE.md` and fix every hit that describes the hold as built.
- [ ] **Step 2:** Write the play-test list.
- [ ] **Step 3:** Reprint the PDF; open it to check the hold's section rendered.
- [ ] **Step 4: Commit**, subject "Document the simple hold and list its play-test".

After Task 4: the whole-branch review runs in the background (per the user's standing rule), then the user play-tests
with the list. The hold isn't "done" until they sign it off.
