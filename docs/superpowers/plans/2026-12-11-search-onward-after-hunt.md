# Searching Onward After a Hunt Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An enemy who reaches their place in the hunt with nobody having Ruby goes straight into searching from where they stand, working outward, with no on-the-spot look and no walk back to where she vanished.

**Architecture:** `AggroState` gains an "arrived clear" flag that makes `LostPlayer` true on arrival. The lost-fight search skips `SearchingState.WalkToSource` for its first walk-in (after `JobBoard.JoinFromAggro` grows the area to their spot), arrives in place without snapping to face the source, and makes its first claim through a new onward filter on `SearchCoverage.TryClaimNearest`.

**Tech Stack:** Unity 6000.5.10f1, C# 9, NUnit EditMode tests (`Ruby.Tests.EditMode`), `tools/compile_check.py`.

**Spec:** `docs/superpowers/specs/2026-12-11-search-onward-after-hunt-design.md`

## Global Constraints

- Fights, holds, hunt plans and ways out (`FightBoard`, `HidingPocket`, `HuntAssigner`) don't change.
- Officers called in from outside the fight still walk to the source. Checks don't change.
- No serialized field moves out of `EnemyController` or `Intel`. No new serialized fields are needed.
- A job never moves anyone; `GroupJob.GrowAt` stays callable only from `JobBoard`.
- Every rule taken makes itself visible: a `DebugLog.Info` line for the ruled cases, `Debug.LogWarning` for a refusal (CLAUDE.md, no silent fallbacks).
- Enemies are "they/them" in comments and logs; Ruby is "she". Comments explain why.
- The user's uncommitted work (`FightBoard.cs`, `HidingPocket.cs`, `enemy-ai.md`, the scene and prefabs) is not part of this plan: `git add` only the files each task names. `enemy-ai.md` already has uncommitted edits by the user: in Task 4 commit it only after checking with the user.
- Code inside `#if RUBY_DEBUG_LOGS` isn't compiled by `tools/compile_check.py`; this plan adds none.

## Review Focus

1. **A lead with free officers to call** stops for the job's Call step (`SearchingState`, `case JobStep.Call: Enemy.Stop()`), so a lone fighter who calls in help still stops dead before searching. This is outside the spec. The reviewer confirms it's untouched and reports it; the user decides whether it's next.
2. **A member arrives at their slot while a mate has her, then the mate loses her.** Expected: no instant search; Lose Sight Time counts down as today, so the fight gets its glimpse grace, its call-out wait and its pocket decision first. Pinned in Task 3 by the rule "the flag is set only when nobody has her at the moment of arrival" and by the play-test check in Task 3, Step 5.
3. **Their spot can't join the area** (another floor, nothing open round it). Expected: a warning, and they walk to the source as today. Pinned in Task 2, Step 4 (the warning text) and the play-test check.
4. **A job moved or merged before they start** (a serious thing, a merge at the next Intel Interval). Expected: `Begin()` clears the start-here flag, so they walk to the new source as every member does. Pinned in Task 2, Step 3.
5. **Every unseen point lies behind them** (they reached a dead end). Expected: the nearest point anywhere, with a log line saying no point lay onward. Pinned by the `TryClaimNearest` fallback in Task 1, Step 3, and by `LiesOnward_BehindThem_IsFalse`.

---

### Task 1: The onward filter on a claim

**Files:**
- Modify: `Assets/Scripts/Enemies/SearchCoverage.cs` (`TryClaimNearest` at line 167, `Pick` at line 216)
- Create: `Assets/Tests/EditMode/OnwardPickTests.cs` (Unity writes the `.meta`; commit it with the file)

**Interfaces:**
- Produces: `public static bool SearchCoverage.LiesOnward(Vector3 point, Vector3 from, Vector3 awayFrom)` and `public bool SearchCoverage.TryClaimNearest(EnemyController who, out Vector3 point, Vector3? awayFrom = null)`. Existing callers keep compiling unchanged.

- [ ] **Step 1: Write the failing tests** in `OnwardPickTests.cs`, class `OnwardPickTests`, no namespace. Vanish point `awayFrom = (0,0,0)`, they stand at `from = (0,0,10)`:

```csharp
[Test] public void LiesOnward_AheadOfThem_IsTrue()      => Assert.IsTrue (SearchCoverage.LiesOnward(new Vector3(0, 0, 14), new Vector3(0, 0, 10), Vector3.zero));
[Test] public void LiesOnward_BehindThem_IsFalse()      => Assert.IsFalse(SearchCoverage.LiesOnward(new Vector3(0, 0, 7),  new Vector3(0, 0, 10), Vector3.zero));
[Test] public void LiesOnward_BesideThem_IsTrue()       => Assert.IsTrue (SearchCoverage.LiesOnward(new Vector3(5, 0, 10), new Vector3(0, 0, 10), Vector3.zero));
[Test] public void LiesOnward_HeightIgnored()           => Assert.IsFalse(SearchCoverage.LiesOnward(new Vector3(0, 9, 7),  new Vector3(0, 0, 10), new Vector3(0, -3, 0)));
[Test] public void LiesOnward_StandingOnVanish_IsTrue() => Assert.IsTrue (SearchCoverage.LiesOnward(new Vector3(0, 0, -4), new Vector3(0, 0, 0.05f), Vector3.zero));
```

- [ ] **Step 2: Run the tests to see them fail** (editor open, not in Play: check `isPlaying` first, per the project's rule):

Run: `unity command test run --caller plugin --skill unity-cli --mode editor --filter OnwardPickTests --filter-type class --project-path "E:/Unity/Projects/CODENAME-Ruby"`
Expected: compile error, `SearchCoverage` does not contain `LiesOnward`.

- [ ] **Step 3: Implement**
  - `LiesOnward`: flat (XZ) only. True when the point's offset from them has a non-negative component along the direction from `awayFrom` to them: `dot(point - from, from - awayFrom) >= 0`. With them within 0.1 m of `awayFrom` there is no direction: true. This is a half-plane through **them**, not through the vanish point: the design left the exact test to the builder, and through them is what keeps their first steps from going back over ground between them and the vanish point.
  - `TryClaimNearest(who, out point, Vector3? awayFrom = null)`: give `Pick` a `Vector3? awayFrom` parameter that skips candidates for which `!LiesOnward(candidate, from, awayFrom.Value)`. With `awayFrom` set, try (their room, onward), then (anywhere, onward); with nothing found, log `"{who.name} has no unseen point onward of where they stand, away from {awayFrom}: they take the nearest anywhere."` and run today's ranking unchanged. With `awayFrom` null, the method behaves exactly as today.

- [ ] **Step 4: Run the tests and the compile check**

Run the Step 2 command. Expected: 5 passed.
Run: `python tools/compile_check.py`. Expected: exit 0.

- [ ] **Step 5: Commit**

```bash
git add Assets/Scripts/Enemies/SearchCoverage.cs Assets/Tests/EditMode/OnwardPickTests.cs Assets/Tests/EditMode/OnwardPickTests.cs.meta docs/superpowers/specs/2026-12-11-search-onward-after-hunt-design.md docs/superpowers/plans/2026-12-11-search-onward-after-hunt.md
git commit   # imperative subject, e.g. "Let a search's first claim carry on away from where Ruby vanished"; prose body
```

---

### Task 2: The lost-fight search starts where they stand

**Files:**
- Modify: `Assets/Scripts/Enemies/JobBoard.Incidents.cs` (`JoinFromAggro` at line 104, beside `GrowToGuess`)
- Modify: `Assets/Scripts/States/SearchingState.cs` (`Enter` at line 110, `Begin` at line 203, `WalkToSource` at line 771, `Arrive` at line 837, the roam pick at line 608)

**Interfaces:**
- Consumes: `SearchCoverage.TryClaimNearest(EnemyController, out Vector3, Vector3?)` from Task 1; `SearchArea.Contains(Vector3)`; `GroupJob.GrowAt(Vector3, string)`.
- Produces: nothing other tasks call.

- [ ] **Step 1: Grow the area to their spot.** In `JobBoard.JoinFromAggro`, after both `GrowToGuess` calls, call a new `private static void GrowToStand(EnemyController who)`: when `who.Job` is a Search and `!job.Area.Contains(who.transform.position)`, `job.GrowAt(who.transform.position, $"where {who.name} stood when they lost Ruby")`. A Check, or a spot the area already has, does nothing (`GrowAt` logs its own refusals).

- [ ] **Step 2: Remember the start.** In `SearchingState` add `private bool _startHere;` and `private Vector3 _onwardFrom;`, plus `private bool _firstPickOnward;`. In `Enter`, **after** `JoinFromAggro` returns (it can `Retarget`, which runs `Begin`), when `request.AfterLostFight && Enemy.Job != null && Enemy.Job.Kind == JobKind.Search`: set `_startHere = true` and `_onwardFrom = request.Incident.Point` (where she vanished: `AggroState.Exit` passes the newest red fact).

- [ ] **Step 3: Clear on any restart.** In `Begin()`, set `_startHere = false` and `_firstPickOnward = false`, so a job moved or merged sends them to the new source as today.

- [ ] **Step 4: Arrive in place.** At the top of `WalkToSource`, **after** the floor check (an off-floor member is still dropped first), when `_startHere`: clear it; if `job.Area.Contains(Enemy.transform.position)`, call `Arrive($"{Enemy.name} starts searching {job} where they stand, after losing Ruby", faceSource: false)`, set `_firstPickOnward = true` and return true. Otherwise warn `"{Enemy.name} can't start searching {job} where they stand ({pos}): their spot couldn't join its area; they walk to the source."` and carry on with today's walk.
  - `Arrive(string why, bool faceSource = true)`: skip `FaceToward(Job.Point)` when `faceSource` is false. That call is an instant rotation, and here it would snap them back toward the vanish point, the opposite of onward.

- [ ] **Step 5: The first pick is onward.** At the roam pick (`coverage.TryClaimNearest(Enemy, out _roamSpot)`), pass `_firstPickOnward ? _onwardFrom : (Vector3?)null`, then clear `_firstPickOnward`. The walk itself is unchanged: `SweepTo` at Search Creep.

- [ ] **Step 6: Compile check**

Run: `python tools/compile_check.py`. Expected: exit 0.

- [ ] **Step 7: Commit**

```bash
git add Assets/Scripts/Enemies/JobBoard.Incidents.cs Assets/Scripts/States/SearchingState.cs
git commit   # e.g. "Start a lost fight's search where each officer stands"
```

---

### Task 3: Reaching their place ends the hunt

**Files:**
- Modify: `Assets/Scripts/States/AggroState.cs` (`LostPlayer` at line 81, the contact reset around line 262, `HuntGuess` at line 434, `Converge` arrival at line 565, `EndConverge` at line 575, `Enter` at line 136, `Exit`'s log at line 204)
- Modify: `Assets/Scripts/EnemyController.cs:48` (the `_loseSightTime` tooltip)

**Interfaces:**
- Consumes: nothing from Tasks 1–2 directly. Their behaviour is what follows `Exit`.
- Produces: `AggroState.LostPlayer` true on arrival, read by the existing transition table. No new table rows.

- [ ] **Step 1: Add the flag.** `private bool _arrivedClear;` with a why-comment. It's set **only** when nobody has her at the moment they arrive. If a mate has her then, the flag stays false and Lose Sight Time counts after the mate loses her, as today. That gives the fight its glimpse grace, call-out wait and pocket decision before anyone searches (the design's "left to the builder" point, settled this way).

- [ ] **Step 2: Set it.**
  - In `HuntGuess`, on `NavResult.Arrived` (not Blocked/Unreachable: those keep "look round where they stand" with Lose Sight Time): when `!MateInContact() && !Enemy.Vision.CanTrackPlayer()`, set it.
  - In `Converge`, when `_convergeArrived` is set with `result == NavResult.Arrived`: set it under the same test.

- [ ] **Step 3: Clear it** in `Enter`, in the contact branch that zeroes `_lostTimer`, wherever `_looking` is reset to false (a new target or a new walk), and in `EndConverge`.

- [ ] **Step 4: Read it.** In `LostPlayer`, after the `MateInContact()` line and before the `_lostTimer` test: `if (_arrivedClear) return true;`. Contact and holding are still tested first, so it can't end a fight on a frame they see her. In `Exit`'s log, add a first branch for it: `"{Enemy.name} has lost Ruby: they reached their place in the hunt and nobody has her: they search on from here."`. Update the `_loseSightTime` tooltip to say it counts only where they stand still (a mate has her, they can't get to their place, or Search Travel Limit ran out), and that reaching their place with nobody having her ends the hunt at once.

- [ ] **Step 5: Compile check, EditMode suite, then hand to the user for a play-test**

Run: `python tools/compile_check.py`. Expected: exit 0.
Run: `unity command test run --caller plugin --skill unity-cli --mode editor --filter Ruby.Tests.EditMode --filter-type assembly --project-path "E:/Unity/Projects/CODENAME-Ruby"`. Expected: all pass.
Ask the user to play-test with `RUBY_DEBUG_LOGS` on, losing an enemy behind a crate as in fight #7. In `Logs/Editor.log` expect, per officer: `reached route N … look outward round` → `has lost Ruby: they reached their place in the hunt` on the next frame → `starts searching job #N where they stand` → a claim ahead of them, with no `reaches the source` line for that officer. For Review Focus 2, a second officer arriving while a mate still sees her should show `has lost Ruby: nobody in their fight has seen her for 2.5s` instead.

- [ ] **Step 6: Commit**

```bash
git add Assets/Scripts/States/AggroState.cs Assets/Scripts/EnemyController.cs
git commit   # e.g. "End the hunt the moment an officer reaches their place with nobody on Ruby"
```

---

### Task 4: Docs, manual and PDF

**Files:**
- Modify: `docs/architecture/enemy-ai.md` (Aggro: Lose Sight Time and arriving). It has uncommitted user edits: ask before committing it.
- Modify: `docs/architecture/enemy-searching-and-jobs.md` ("Joining from Aggro" at line 175; the "Members walk to the source" exception in the line-121 paragraph; the line-9 beat note)
- Modify: `docs/manual/design-manual.html` (the Lose Sight Time row at line 233, "Losing her" at line 900) and reprint `docs/CODENAME-Ruby-Design-Manual.pdf`
- Modify: `docs/superpowers/specs/2026-12-11-paired-group-jobs-design.md` (note: after a lost fight, members begin spread across different ways out, so partners have to find each other once pairs form)
- Modify: `CLAUDE.md` (already edited this session: the "smooth and clean, enemies feel real" paragraph)

- [ ] **Step 1:** Write each doc change in the docs' existing voice: the rule, why, and the failure it avoids (fight #7, play-test 2026-12-11: stop dead, turn on the spot, walk back). Credit the exception to "walk to the source THEN search" to the user, 2026-12-11.
- [ ] **Step 2: Reprint the PDF** with headless Chrome:

Run: `"C:/Program Files/Google/Chrome/Application/chrome.exe" --headless --no-pdf-header-footer --print-to-pdf="E:/Unity/Projects/CODENAME-Ruby/docs/CODENAME-Ruby-Design-Manual.pdf" "file:///E:/Unity/Projects/CODENAME-Ruby/docs/manual/design-manual.html"`
Expected: the PDF's modified time updates, and the "Losing her" page reads the new rule.

- [ ] **Step 3: Commit** (docs only; `enemy-ai.md` only with the user's OK)

```bash
git add docs/architecture/enemy-searching-and-jobs.md docs/manual/design-manual.html docs/CODENAME-Ruby-Design-Manual.pdf docs/superpowers/specs/2026-12-11-paired-group-jobs-design.md CLAUDE.md
git commit   # e.g. "Document searching onward after a hunt"
```
