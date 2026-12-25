# Step 2 review: FiringSpots / CoverSpots consolidation (SpotFrame)

Reviewed: working tree vs bd84e8e (CoverRoles, CoverSpots, EnemyCover, Fight, FiringSpots, AggroState, SpotFrame, docs/architecture/enemy-ai.md), plus FlowField, PathGrid, HidingPocket, FightBoard, EnemyCover.Pick. Nothing was edited or run.

## Verdict: APPROVE WITH FIXES

0 Critical, 1 Important, 6 Minor. The refactor is a faithful consolidation: no behaviour change slipped in beyond the four stated ones. The Important item is a "no silent fallbacks" gap in the new PocketReach; the rest is stale comments/log text and hygiene.

## Critical

None.

## Important

### I1. PocketReach can plant a flood with no goal, and every consumer then reads that as an ordinary "cut off" (silent fallback)
Fight.cs:132-147 (`PocketReach`), consumers CoverSpots.cs:150-156, CoverRoles.cs:97-105, EnemyCover.cs:731.

`FlowField.Flood` sets `_hasGoal = false` when `NearestWalkable(origin cell, SnapRadius 2, PropRule.Forceful)` finds nothing (FlowField.cs:114-115), and then every `TryGetDistance` returns false (FlowField.cs:334). `PocketReach` never checks `HasGoal`. Scenario: `pocket.Origin` is the nearest ground a member could reach (HidingPocket.TryBuild, the blocked-V branch) or V itself, validated under the default Careful rule (`IsWalkable(cell)`), then flooded under Forceful with a 2-ring snap. If a prop or a rebake leaves no Forceful-walkable cell within 2 rings of Origin, then:
- CoverSpots returns `CutOff` for every officer. `CutOff` is documented as a ruled case and is logged at `DebugLog.Info` only (compiled out by default), so the fault is invisible in a normal session. All officers then fall to the no-cover firing spot, which fails the same way.
- CoverRoles.Deal gives every walk `PositiveInfinity` and deals roles by sort order, and the "no floor" warning does not fire because `reach != null`.

The old code had the same hole at Ruby's cell, but it is now on a path the change owns, and the user's rule says a fault must warn with a reason.
Fix: in `PocketReach`, after `Flood`, if `!_pocketReach.HasGoal` then `FirstWarning($"pocket reach no goal {pocket.HoldId}")` and `Debug.LogWarning` ("no walkable ground within 2 cells of the pocket's origin {origin} under the Forceful rule: the pocket's reach is empty"), and return null. Callers already treat null as a fault (CoverSpots maps it to `NoGrid`, which warns once per officer per pocket; CoverRoles warns). Reword CoverRoles' warning (CoverRoles.cs:98-99) from "has no floor" to "has no floor or no ground at the pocket's origin", or pass the reason. Keep the "refreshed but still no goal" case in mind: `Refresh()` can re-flood on a grid change and lose the goal later, so check `HasGoal` on the refresh branch too.

## Minor

### M1. Stale comments and one stale user-visible log line that still say "chase field"
- CoverSpots.cs:61: `NoPlayer // a fault: nothing to build the chase field on`. CoverSpots no longer builds any field. The check (CoverSpots.cs:130) now guards `who.Player.MuzzleHeight`. Say "no player to take the muzzle height from".
- CoverSpots.cs:64: `NoGrid // they or the pocket stand off every grid` omits the new `reach == null` (fight has no floor) case. Also EnemyCover.cs:740, the matching warning text.
- CoverSpots.cs:67: `CutOff // they aren't on the chase field`. It is now the pocket's reach.
- EnemyCover.cs:731: the log says "(they are not on the floor's chase field)". After this change it is wrong, and it is exactly the line someone will read while debugging a CutOff. Say "not on the pocket's reach".
- docs/architecture/enemy-ai.md (~line 268): "kept unless a new one beats it by 0.4 (added, not a factor)". Firing spots' margin was never a factor, so "(added, not a factor)" only makes sense next to cover's old rule; drop the parenthesis there (the cover paragraph already explains it).

### M2. Per-fight FlowField allocation
Fight.cs:43-46, 135. Each Fight that ever holds a pocket allocates four `int[CellCount]` arrays (FlowField.cs:55-58; the SetRule comment prices a field at about 2 MB on a large grid) and drops them with the fight. Fights are created and dissolved as enemies join and leave Aggro, so a busy session can churn that. Cheap fix: keep one pocket field per `PathGrid`/`Intel` (fights on one floor hold one pocket each, and a deal and a pick never interleave), or reuse a `FlowField` the way `FieldToward` shares one per (target, rule). Not a correctness issue.

### M3. The mate buffers are only valid after a `CollectMates` call that nothing enforces
SpotFrame.cs:63 (`CollectMates`) and `Score`. Both callers call it right after building the frame, and I found no interleaving: `CoverSpots.TryPick` collects, then `TryScore`/`TryJudge` run (neither calls `FiringSpots`/`SpotFrame.Collect*`; `IsShielded`/`SeesPocket` use CoverSpots' own `Tested`); `EnemyCover.Pick` runs `CoverSpots.TryPick` to completion and only then `PickFiring` -> `FiringSpots.TryPick`, which collects afresh; `CoverRoles.Deal` and `AggroState.PickSpot` do not touch the buffers; all on the main thread. So (c) is safe today. But `Score` on a frame that was never collected would silently read the last pick's mates (wrong spread/line for a different centre). Suggest folding collection into frame creation (`SpotFrame.Begin(...)` returning the `Frame` and collecting), so the order cannot be got wrong.

### M4. `PathGrid.At(who)` vs `Fight.Floor`
CoverSpots.cs:149-150, FiringSpots.cs:67 (reach arrives from the caller), SpotFrame.Admits. `Frame.Grid` (walkability) is the member's grid while `Reach` is on `Fight.Floor`. They are the same floor by construction (the board joins members per floor, HidingPocket.TryBuild requires `grid == fight.Floor`), so no current failure. If a member walks onto another grid mid-fight (nothing prunes them), `WorldToCell` ignores Y, so a member stacked above the same XZ would read a distance from the wrong floor's field, where the old chase field was on the member's own grid. Optionally assert `reach.Grid == grid` and fail as `NoGrid` with the existing warning. Edge case only.

### M5. `FiringSpots.ChaseReach` and a null reach are still indistinguishable from "no spot"
FiringSpots.cs:47-56, 68-72. A missing player transform or no grid (faults) returns null and `TryPick` returns false after `fight.Release`; AggroState then logs the ruled "no firing spot" line through `DebugLog.Info` (AggroState.cs:570-571), which compiles away by default. Identical to the old behaviour (the old `PlayerTransform == null` branch did the same), so this is not a regression, but ChaseReach is now the natural place for a once-per-fight `Debug.LogWarning` for the two fault cases. Same remark for EnemyCover.PickFiring: a null `PocketReach` ends in the "no firing spot ... or they are cut off" message (EnemyCover.cs:712-714), which is visible (warning when out of range) but mislabels a fault as a ruled cut-off.
Also unchanged and worth noting: the grace re-pick after a failed walk (`_pickNow` in grace, AggroState.cs:513-515) still reads the chase field toward Ruby's live cell. The existing comment admits it; not part of this change.

### M6. SpotFrame class comment reads as history
SpotFrame.cs:3-10 ("The two were separate copies, and drifted: cover spots ignored firing claims ... never learnt the spread"). The project style allows naming the failure mode being avoided, but the paragraph narrates the refactor rather than the rule; the same failure is already recorded on `Fight.IsTakenNear` and in the doc. Trim to the rule ("one 'is this ground taken' query and one set of score terms, so the pickers cannot drift") if you want the file to age well.

## Check-by-check answers to the brief

### (a) Other behaviour changes: none found
Compared old and new line by line.
- **FiringSpots**:
  - Rejection order is unchanged: walkable, reach, avoid, taken-by-mate (now both kinds), then the Min-Distance-cut rule (`gunMin` is `f.Near`, which equals `HeldGun.MinDistance`).
  - The incumbent is still `score + KeepMargin` with the keep band `InKeepBand(ring, near, far, spacing*0.5)`, scored with `keeping: true` (band term full).
  - Ring order is unchanged (`RingCount`: 1 ring when the band is narrower than half a spacing, else 3; angles 0 to 15; radius `Lerp(near, far, (r+0.5)/rings)`; `y = Here.y`), as is the skip of the incumbent's point.
  - The ray budget (4, best-first, a blocked one set to -inf), the release on exhaustion, `HasClearShot`'s ignore transform, and `InKeepBand` are all identical.
  - Failure paths: old `PlayerTransform == null` or no band or no grid or `!Covers` all released and returned false. New: `reach == null` (no player or no grid in `ChaseReach`) or no band or no grid or `!Covers` all release and return false, so it is equivalent. Evaluation order differs only in that `ChaseReach` now runs (and refreshes the chase field) before the band check, which is harmless.
  - One benign difference: `EnemyCover.PickFiring` no longer needs `PlayerTransform != null` (the old code needed it only to build the chase field). Intended side effect of item 3.
- **CoverSpots**:
  - Failure order is unchanged: NoPlayer, NoGun, NoMuzzleHeight, PocketSeen, NoGrid, NoExits, CutOff. New: `reach == null` joins NoGrid. One nit: `PocketReach` is now called before the NoGrid/NoExits checks, so a flood can be planted for a pick that then fails NoExits. Harmless (lazy, and the next caller needs it anyway).
  - Incumbent handling (outside the budget, `lookHeld` early return, `ForLook`, the `Misses` grace and `incumbentValid`) is unchanged.
  - The FarHalf rule is the same expression (`ring < (Near+Far)/2` rejects), applied after `Admits` as before.
  - The cheap pre-filter, the 4-candidate full test, the Low bonus and the NoNewLook/NoneShields paths are unchanged.
  - Intended changes only: spread and line terms, additive 0.6 keep margin, Peek/claim/position mate places, avoiding firing claims.
- **KeepMargin arithmetic**: the old incumbent was `(score+low)*1.2`; the new is `score+low+0.6`. For a typical no-bearing score (near 1, band 1 full, plus low 1.5, about 3.3) that is +0.66 against +0.66 before, so the margin is the same at the low end and smaller when a bearing is asked for (score up to about 6, where 20% would be 1.2). That matches the stated rationale ("cover scores run larger") but the margin is now relatively smaller for Holders with a bearing; if flicker shows up in play there, that is where to look.
- **Static claims interplay**: `AggroState` calls `ReleaseSpot()` on the frame an officer starts holding (AggroState.cs:298-300), so an Aggro firing claim round Ruby's old position cannot linger and block cover candidates through the new `IsTakenNear`. Claims made after the change cannot land within spacing of each other (both pickers check both kinds), so there is no cover-vs-firing ping-pong.

### (b) PocketReach correctness
- Null-target `FlowField`: `RefreshIfStale` re-floods from `_floodedGoal` on a grid-version change (`FlowField.cs:328`), on the 0.2 s throttle, with the stored bound and wall rule. `PocketReach.Refresh()` therefore does what the comment claims. OK.
- Lazy flood: `TryGetDistance` goes through `TryGetStartCell` -> `Settle(index)`, which spreads the frontier until that cell is settled. A flood planted by `Flood` and never completed still answers correctly. OK.
- Re-flood on a new Origin (more than 1 cm): `Flood` bumps `_generation` and clears the frontier; nothing holds a stale reach across a pick (every caller fetches it at the start of the pick or deal). OK.
- Origin: walkable under Careful, or the nearest reachable ground a member found (HidingPocket.TryBuild:252-263), so it is a floor point and normally floods. The Forceful re-snap and its failure are I1.
- `Floor` vs `PathGrid.At(who)`: equal by construction; see M4.
- Bound: the same `MaxFlowDistance` as the chase field, centred on Origin instead of Ruby. A member farther than that along the path reads as cut off, as before.
- Compile-level: `PocketReach` is only reachable with a non-null pocket (callers dereference it already).

### (c) Static buffers
Safe today; see M3. `SpotFrame.MatePlaces/MateAngles` are shared by both pickers but each pick collects before it scores and nothing re-enters. `EnemyCover.Pick` calls CoverSpots then FiringSpots strictly in sequence.

### (d) Comments and docs
- No removed member is still referenced in Assets/Scripts or docs/architecture (grep for `IsClaimedNear`, `IsCoverClaimedNear`, `KeepFactor`, `MateRefs`, the old `CollectMates` and `DistanceToSegment` signatures found nothing outside `docs/plans/*` and `.superpowers/*`, which are historical).
- The docs/architecture/enemy-ai.md changes match the code: IsTakenNear, TryGetPlace, PocketReach, ChaseReach, 0.4 and 0.6 margins, and the roles line. The only inaccuracy is the "(added, not a factor)" remark in M1.
- Pronouns: new comments use they/them for enemies and she for Ruby throughout. SpotFrame.cs and its `.meta` exist, CRLF like its neighbours. `tools/compile_check.py` was not re-run (the brief says it passes); nothing here sits behind `RUBY_DEBUG_LOGS` except the existing `DebugLog.Info` calls.

### (e) No silent fallbacks
One real gap (I1) plus the mislabelling/visibility notes in M5. Ruled cases touched by this change are visible as before: PocketSeen, CutOff, NoNewLook and NoneShields each go through `SayNoCover`/`DebugLog.Info`, and CoverRoles' null-reach case warns once per fight.
