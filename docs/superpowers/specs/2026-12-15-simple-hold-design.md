# The simple hold: close in, check, then fight or search

Date: 2026-12-15. Status: approved by the user 2026-12-15.

## Why

The hold is what enemies do when Ruby ducks out of sight behind something in a fight. The game depends on it. The
current hold (the crate fight, spec `docs/specs/2026-11-25-crate-fight.md`) has grown into about 5,800 lines over a
dozen files: roles by headcount (Watcher, Holder, Flanker, Charger, Coverer), the pinch, the double peek, suppressing
fire, cover picking, looking away by Discipline. In play the tactics rarely happen, they break down in tight halls
and corridors (the pinch needs cover on two sides, the double peek a corner to rush), and a recent move to Chase Speed
for them made them buggier. The user can no longer tell from the code what an enemy will do.

The user also dropped the vision behind it (2026-12-15): GTA- and Hitman-style tactical enemies "don't feel like they
fit this game". Cover tactics might come back later, built on top of this; they are not kept in code for it (git
history has them).

## What the player sees (the user's words, 2026-12-15)

Ruby ducks behind a crate with three enemies on her.

1. They slow down and hold their fire at the crate, walking towards it, slowly. No more shooting at it.
2. After some time (Hold Time), one enemy takes the lead and checks the spot.
3. Hold Time is extended until that enemy has checked.
4. If Ruby is there, they go back to real Aggro. If they can't see her, they all search, at once.

No more really long holds with no result: every hold ends in Aggro or a search.

## Goals

- The hold reads at a glance: slow, guns up, closing in; then one goes to look.
- Every hold ends in one of two ways, Aggro or search, and the log says which and why.
- The hold's code is small enough to read top to bottom (target: one class of a few hundred lines for each enemy's
  part, plus the fight's decisions in `FightBoard`).
- It works in a corridor as well as in an open room.

## Non-goals

- Cover, peeking, pinching, flanking, suppressing fire, roles by headcount, Discipline. All deleted.
- Changing when a hold starts. `FightBoard.DecidePocket` and its witness rules (who saw her go, provoked-unseen
  members, members who have been down since, too old, another floor) stay as they are.
- Changing the hunt (`HuntPlan`, `HuntAssigner`, ways out) or searching itself.
- Map-wide knowledge (a separate topic, next after this).

## Anti-goals (a failure even if it works)

- Any enemy firing at a place where they can't see Ruby.
- A hold that ends in "hunt the ways out" after the lead found nothing. It ends in a search.
- Enemies stopping dead, turning on the spot while a timer runs, or acting on one frame (CLAUDE.md, smooth real
  movement). Each still takes up a hold after their own reaction pause.
- A silent fallback: a lead who can't reach the spot, or a hold with nobody able to check, warns and says what
  happens instead.

## Approaches considered

- **A. Rebuild the hold, delete the cover tactics (picked by the user).** One new small class for an enemy's part in
  the hold, the fight's hold decisions trimmed in `FightBoard`/`Fight`, `CoverRoles`, `CoverSpots`, `FlankPlan`
  deleted. Biggest single change, and play-test fixes that only patched the roles go with them; the result is the only
  one that is small enough to read.
- B. Strip `EnemyCover` in place, a piece at a time. Safer per step, but still leaves 1,100 lines built around tactics.
- C. Build the new hold beside the old behind a switch. Lets the two be compared in play, but doubles what there is to
  understand until the old one goes, and keeps `Fight`/`FightBoard` tangled meanwhile.

## The design

### Kept as is

- **Starting a hold**: `FightBoard.DecidePocket` and `HidingPocket` (the pocket: the hidden ground within Pocket Reach
  of where she went down, refreshed from the members' eyes, `SeenWhole`, `WasHiddenAt`, `DescribeHidden`).
- **Her noise farther away**: one that places her elsewhere ends the hold and they go after the sound
  (`FightBoard.HoldPocket`, as now). What counts as "elsewhere" changes, and her noise near the pocket no longer
  restarts Hold Time: see **Her noise during a hold** below.
- **Found empty**: when no ground of the pocket is hidden from the members any more and she isn't on it, everyone
  searches, each after their own pause (as now).
- **Each enemy's reaction pause** before taking up a hold (`EnemyCover.CatchUp`'s pending order, Reaction Time Min/Max).
- **Firing on sight** runs beside the hold as now (AggroState): they shoot Ruby when they see her, never the pocket.
- **The hold's rules in `AggroState`**: `LostPlayer` reads `Searching`, `FightStillDeciding` reads `HoldPending`.

### 1. Closing in

Once an enemy takes up the hold they walk towards the pocket at **Cover Move Speed** (`PatrolSpeed * CoverMoveFactor`,
kept), facing it, gun up and aimed at it, **never firing**. They stop at the nearer of:

- their gun's **Min Distance** from the place she went down (`HidingPocket.Fact.Position`), or
- the end of a walk that can't go on (blocked), which is logged.

Two members don't stop on the same spot: the approach uses the fight's spacing (`Fight.IsTakenNear`, already used by
firing spots), so in a corridor they string out along it instead of stacking.

Closing in uncovers ground: as they get nearer, the pocket's refresh may find it seen whole and empty, and they search
early. That is intended.

### 2. Waiting

Standing at their place they keep their gun on the pocket. Hold Time (Intel, 14 s) counts from the last sign of her
(as now). No looking away, no stepping out to peek.

### 3. The check

When Hold Time runs out with ground still hidden, the member with the shortest walk to the pocket becomes the **lead**
(`FightBoard.TryPickChecker`, kept). The lead walks to look round the pocket at Cover Move Speed, gun up, until either
they see her, or no ground of the pocket is hidden from them, or they stand where she went down. The rest stay where
they are, guns on the pocket.

**Hold Time is extended for as long as the check runs.** The current cap (`CheckLimit`, 12 s) goes: the hold waits on
the lead. What ends a check besides its result:

- **The lead is downed, grabbed or dead**: the next nearest member becomes the lead (logged). With nobody left able to
  check, the hold ends in a search (warned, since nobody looked).
- **The lead has no path to the pocket**: warned, and the next nearest who has one leads. With none, the hold ends in a
  search (warned).
- **She is seen**: the hold ends (see 4).

### Her noise during a hold (the user's pick A, 2026-12-15)

What a noise means depends on where Ruby might be, to the enemies. A noise that places her (her gunshot, the whip
landing) is judged against the pocket:

- **Near where she went down**: within Pocket Reach of `Fact.Position`, or in the same room as it (`Room` from the
  room index, smallest room containing each point). They assume it's Ruby, in the pocket. **The hold moves on:** Hold
  Time does not start over. With no check running, one starts at once (the lead is picked as in 3). With one running,
  the lead keeps going. Logged.
- **Somewhere else**: she has made noise away from the pocket, and the hold ends. They go to the source of the sound
  they heard, as the hunt does now for a far noise. Logged.
- When the pocket's sighting lies in no room (a hall, open ground), only Pocket Reach counts as near. This is a rule of
  the design, not a fallback, and the log line says which test decided.

A noise that doesn't place her (an impact, which lands where the thing fell) changes nothing about the hold. This
replaces today's rule (2026-11-26) that any noise of hers restarts Hold Time and calls off a check. That rule let a
Ruby who kept making noise from cover hold them off forever.

**What "checked" is.** The check doesn't need eyes of its own. It ends the way "found empty" already does: the pocket
is refreshed from every member's eyes (`HidingPocket.Refresh(fight.Members)`, `SeenWhole`), and when none of it is
hidden any more and she isn't on it, the hold ends in a search. The lead's walk is what brings someone close enough
for that to happen. If the lead reaches where she went down and ground is still hidden (a pocket larger than one look
can cover), the check also counts as done, and they search.

**Where the lead walks.** To where she went down (`Fact.Position`), or the nearest walkable cell to it when that is
inside a prop or unwalkable. The walk is cut short as soon as the pocket is found empty or she is seen. Spacing
(`IsTakenNear`) does not apply to the lead. "No path" means the grid finds no route to that cell when the lead is
picked. A walk blocked partway is warned, and the next nearest member leads from where they stand.

**Who can lead.** Only members who have taken up the hold (past their reaction pause), as `TryPickChecker` does now.
If Hold Time runs out while every member is still in their pause, the check waits for the first to take it up. Hold
Time counts from the last sign of her, as now. A hold that starts with that sign already older than Hold Time checks as
soon as someone has taken it up.

**Inside Min Distance already.** A member who takes up the hold closer than their gun's Min Distance stands where they
are, without backing off. Rearming members aren't in Aggro and hold nothing, as now.

### 4. How a hold ends

- **Ruby is seen**, by the lead or anyone: the hold ends and the fight is back in full Aggro (firing spots, firing). This
  replaces the pop-out rule (peek vs leaving, `Fight.TrackPopOut`): any sighting ends the hold. If she ducks again, the
  fight decides a new hold from that sighting, and they close in from wherever they now stand. (Claude's call, see
  below.)
- **The check finds nothing** (the lead stands where she went down, or sees the whole pocket, and she isn't there):
  every member searches from where they stand, at once (each after their own reaction pause), as "found empty" does
  now. Never the hunt's ways out. This reuses the found-empty path in `AggroState` unchanged: `Cover.Searching` makes
  `LostPlayer` true, and the search starts from their newest fact, the pocket's sighting.
- **Her noise places her somewhere else**: the hold ends and they go to the sound (see **Her noise during a hold**).

### Deleted

- `CoverRoles.cs`, `CoverSpots.cs`, `FlankPlan.cs`, and their tests (`FlankPlanTests`, and whatever of `SpotWalkTests`
  only covers cover).
- From `EnemyCover`: cover picking, roles, the charge and corner, peeking, suppressing fire, looking away and
  Discipline, `HoldOrCloseIn`. What's left is rewritten as the enemy's part above. Renaming the class to `EnemyHold` is
  the builder's call.
- From `FightBoard`: `DealRoles`, `AdvancePeek`, `CatchUpCover`'s cover part, the pop-out and "found" branches of
  `HoldPocket`. From `Fight`: roles, bearings, cover claims, peek phase, deal tracking, pop-out tracking.
- From `AggroState`: suppressing fire (`SuppressAtPocket`, `SuppressPoint`, `Suppressing`). It is the only path that
  fires at a place they can't see (`FireAtHer` fires only in sight), so deleting it is enough for "never firing at the
  pocket". `HoldShoot` keeps the gun aimed on the pocket while in range.
- Serialized fields: Discipline, Random Discipline, Cover Patience, Pin Time, Peek Delay, Peek Step
  (`EnemyController`), Pinch Angle (`Intel`). Their values on prefabs and scenes are lost, which is fine: nothing reads
  them any more. Cover Move Factor, Pocket Reach and Hold Time stay. Unity drops the stale keys from prefab and scene
  YAML the next time each is saved. Nobody needs to edit the YAML by hand.
- Gizmos and overlays for cover spots, roles and peeks (`EnemyGizmos`); the hold's overlay keeps the pocket, each
  member's place and the lead.

## Claude's calls (for the user to check)

- **Any sighting ends the hold**, replacing the pop-out rule the user play-tested on 2026-12-14. Reason: the user said
  "if Ruby is there, they go back to real Aggro", and keeping a peek-vs-leave rule is the kind of special case that
  made the hold unreadable. Ruby peeking to shoot now drops them to Aggro, and her ducking again starts a new hold,
  closer in.
- **Stop at Min Distance**, so the approach doesn't reach the crate before Hold Time ends.
- **The lead is the shortest walk**, the existing `TryPickChecker`.
- **"Checked" means the lead sees the whole pocket or stands where she went down**, not just reaching its corner.
- **The check ends on the squad's pooled eyes** (found empty), not the lead's alone, and reaching where she went down
  also ends it. This keeps one way of judging "seen" in the code.
- **The lead walks to where she went down**, snapped to walkable ground, with no spacing for the lead.
- **The lead is picked only from members past their reaction pause.**
- **No backing off** for a member already inside Min Distance.
- **"Near" for a noise is Pocket Reach or the same room**, the room taken as the smallest one containing each point.
  The user said "near where Ruby was, or even near the room where Ruby is".
- **Impacts don't touch the hold**, since they don't place her.
- **No cap on the check** (`CheckLimit` removed), with every way it can stall handled by a warning and a fallback the
  design names.

## Left to the builder

- Class and method names, and how `Fight` keeps the lead and the hold's state.
- Exact stop rule along the approach walk (path to the fact position cut at Min Distance, or a spot picked on the
  ring), as long as members string out rather than stack.
- Which of today's log lines survive; every hold start, lead pick, check result and ending must log its reason.
- Updating `docs/architecture/enemy-ai.md`, `docs/manual/design-manual.html` (and reprinting the PDF), and
  `project-history.md`, which says the crate fight's tactics were replaced and why.
- EditMode tests for the pure parts (picking the lead, the end of a check).
