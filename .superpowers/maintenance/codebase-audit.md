# Codebase audit, beyond Enemies/ (2026-11-26)

Mechanical scan of all 112 scripts (repeated constants, same-named private helpers, public members used only in
their own file, walk-failure and look-around patterns), plus a read of the hot spots. The Enemies/ audit is
`enemies-audit.md`.

## Fixed in this pass
- **Pathing step costs in two places.** FlowField and GridPathfinder each declared StraightCost 10, DiagonalCost 14 and
  SnapRadius 2. AggroState weighs a flood's distance against an A* route, so they must agree. They now come from PathGrid
  (internal consts beside Steps, the units Wall Cost is already in).
- **Dead `PathGrid.CollectAreaGround`.** Its last caller moved to CollectGround in the rooms work.
- **FlatDistance copied** into GrappleNode and GunHolder: now `VelocityUtil.FlatDistance` in Core. PathGrid keeps its own,
  since Pathing can't reference Core.
- **The angle round a centre** (Atan2(dz, dx) in degrees) was written out in CoverSpots (3x), SpotFrame (2x) and
  CoverRoles. It is now `SpotFrame.BearingOf`, so the asked side, the dealt sides and the mates' spread share one
  convention.
- The empty `Assets/Scripts/Squad/` folder and its .meta are removed.

## Checked, fine
- Look-arounds: Patrol, Searching and Aggro all use `EnemyMovement.LookAround` and keep only their own timers.
- Same-named but unrelated: `Spread` (CoverSpots, EnemyCover, HuntAssigner), `RefreshInterval` (HidingPocket's ray
  budget vs FlowField's re-flood throttle), `LookDistance`, `MinAimDistance`, `Segments`, `MinSize`.
- JobBoard's long doc comments sit on the right methods.

## Open, for the user to pick
1. **JobBoard.cs is 1,511 lines** in four clusters: the job's run (Advance, call, fill), the checker, incidents
   (Handle, Serious, Mobilise, Noticed, check), and merging. Splitting it into partial-class files by cluster changes
   no behaviour and makes each part readable. Merging (MergeOne to TryFindExtraSpot) could also stand alone as its own
   helper.
2. **Over-exposed members**, public but used only in their own file. Make them private when the file is next touched:
   CoverSpots.IsShielded/SeesPocket/Misses, EnemyCover.LastSign, EnemyMemory.TimesSentToLook,
   EnemyMovement.IsSpaceTaken/TryPickFreeSpot, FiringSpots.HasClearShot, HuntPlan.FactTime/DeadEnd, SpotFrame.Rings,
   GrappleNode.Attachable, GridObstacle.IsJammed, PathGrid.IsTight/CellToWorld/IsBaked, PatrolRoute.WanderSpan,
   BehaviourMap.MaxPriority, StateMachine.Transitions.
3. **Gun.MagazineSize / RoundsLeft** are read by nothing. Keep them as the reusable Weapons API (a HUD will want them),
   or drop them.
4. **Walk-failure handling** (NavResult.Blocked / Unreachable) appears in Patrol (3), Searching (4), Rearm (1) and
   Aggro (1). Each state does something different on failure by design, but a pass could confirm that none of them
   silently swallows a failure.
5. **EnemyController has 97 public members.** Most are tuning accessors (the convention keeps tuning on the
   controller). Leave it unless it gets in the way.
