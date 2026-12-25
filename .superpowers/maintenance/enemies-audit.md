# Enemies folder audit (2026-11-26)

Read-only until step 5 is committed.

## Unused
- EnemyVision.DistanceToPlayer(): no callers.
- HuntPlan.GroundMetres (+ _groundMetres if only fed for it): no readers.
- Room.InUseTime: no readers (the _inUseTime field is used internally).

## Conflicts / interactions
### C1. Firing-spot claims and cover claims never see each other (real conflict)
Fight keeps two claim sets: `_claims` (firing spots, FiringSpots.TryScore -> IsClaimedNear) and `_cover`
(cover spots, CoverSpots:372 -> IsCoverClaimedNear). Each picker checks only its own. They coexist in one fight:
- during a hold, a coverless holder picks a firing spot round the pocket (EnemyCover.PickFiring -> FiringSpots, `_claims`)
  while covered holders claim cover (`_cover`): the firing spot can land on a claimed cover stand and vice versa;
- during each officer's CatchUp pause, members not yet holding keep AggroState firing spots (`_claims`) next to cover stands.
Result: two officers walk to one place and personal space shoves them. Fix: one "is this ground taken?" query on Fight
that checks both sets (stand points of cover + firing claims), used by both pickers.

### C2. Hidden-pocket picks measure reach from Ruby's live position (knowledge leak, edge-case failures)
FiringSpots:76, CoverSpots:153 and CoverRoles:100 all use `grid.FieldToward(PlayerTransform)`, flooded from Ruby's *real*
cell (out to MaxFlowDistance). AggroState already rules this out for the glimpse grace (its MoveToSpot comment: the field
"read where she really is"). During a hold Ruby is unseen, yet:
- CoverRoles deals Holder/Watcher by walking metres to where she really is ("she is in the pocket" is assumed);
- if she slips out of the pocket and away, cover/firing candidates round the pocket fall off the field, or the officer reads
  as CutOff, though the pocket is unchanged.
Fix: reach round a pocket floods from the pocket centre (a field owned by the hold, or FloorReach), not her transform.

### C3. FiringSpots doubles as the no-cover pick round the pocket, with "Ruby" = pocket centre
EnemyCover.PickFiring calls FiringSpots.TryPick(centre). Names/docs in FiringSpots say "where they know she is" and
read her transform for reach (C2). Works, but the coupling is implicit: the API should take the target point and the
reach field explicitly, so both callers say what they aim at.

### C4. The firing-spot walk exists twice (drift risk)
AggroState (_spot/_atSpot/_pickNow/_nextPick/_lastPick/_avoid/_avoidUntil; SpotReach 0.5, SpotLeave 1, PickInterval 1,
RepickGap 0.25, AvoidTime 3) and EnemyCover (_firing/_atFiring/... ; FiringReach 0.5, FiringLeave 1, PickInterval 1,
RepickGap 0.25, AvoidTime 3) each carry the whole pick cadence, the avoid-after-failed-walk, and arrive/leave hysteresis,
with their own copies of the tuning. Retune one and an officer behaves differently on a firing spot round Ruby than on one
round a pocket. Fix: one small plain class (a claimed spot with its cadence, avoid and arrive/leave) both use.
Related minor: FiringSpots keeps its spot by an additive margin (KeepMargin 0.4), CoverSpots by a factor (KeepFactor 1.2);
fine while the score scales differ, but worth one comment saying why they differ.

## Stale comments
- AggroState.cs:115 names `FightBoard.PlanHunts`; the method is `PlanHunt`.
- AggroState.cs:470 "getting a line on her is step 3's cover": step 3 has shipped; say "that is EnemyCover's job".
- (Kept on purpose: the "used to ..." why-comments, CoverRoles' TODO for Task 6, EnemyAwareness' "Not called EnemyKnowledge".)

## Naming
- Two `HoldBand` constants mean different things: AggroState's is the metre above the gun's Min Distance where they stand
  still; FiringSpots' is the metre inside Range for the outer ring. Rename one (e.g. FiringSpots.RangeMargin).

## Checked, no conflict
- Jobs vs fights: job membership is Searching only (SearchingState.Exit -> Intel.Leave); fight membership is Aggro only
  (Join in Enter, the board prunes the rest). An officer is never on both.
- Sight: every gameplay read uses CanTrackPlayer / InContactWithPlayer; raw CanSeePlayer only in EnemyGizmos.
- Hunt slots vs pocket holds: FightBoard releases slots of those who hold, and re-plans for those who let go.
- Public members used only in their own file (could be private, low value): CoverSpots.IsShielded, EnemyMovement.IsSpaceTaken /
  TryPickFreeSpot, EnemyMemory.TimesSentToLook, BehaviourMap.MaxPriority.

## Proposed order (after step 5 is committed)
1. Dead members + stale comments + HoldBand rename (no behaviour change).
2. C1 one "ground taken" query across both claim sets.
3. C4 shared spot walker for AggroState and EnemyCover (makes 2 and later tuning one place).
4. C2/C3 pocket reach from the pocket, FiringSpots takes target + reach explicitly.
