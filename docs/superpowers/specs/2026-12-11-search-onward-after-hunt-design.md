# Searching onward after a hunt: design

Date: 2026-12-11. Status: approved design, not built.

## Intent

After losing Ruby, an enemy runs to their way out, stops dead, turns on the spot for Lose Sight Time (2.5 s on the
officer prefab), then walks at Search Speed **back** to where she vanished to start the search (fight #7, play-test
2026-12-11). The pause and the walk back read as robotic. A person would ease straight into searching from where they
got to, and carry on the way she probably went.

## Goals

- Reaching their place in the hunt, with nobody in the fight having her, ends the hunt at once: no look on the spot.
- The search after a lost fight starts **where they stand** and works **onward**, away from where she vanished.

## Non-goals

- Fights, holds, hunt plans and ways out (`FightBoard`, `HidingPocket`, `HuntAssigner`) don't change.
- Officers called in from outside the fight still walk to the job's source as today.
- Checks don't change: a Check is still a walk to its spot and one look.
- Paired jobs are a separate design (`2026-12-11-paired-group-jobs-design.md`).

## Anti-goals

- A stop, a turn on the spot or a walk back between the hunt and the search. Any of these is the bug this change fixes.
- Every member of a fight turning to search on one frame. Today each searches in their own time after reaching their
  place, and arrival keeps that staggered.

## Approaches

1. **Reaching their place ends the hunt (picked).** Arrival flips them to Searching. After a lost fight, the search
   skips the walk to the source and starts sweeping from where they stand. One walk, one handover. Cost: sight narrows
   to the search cone about 2.5 s sooner than today.
2. **Keep Lose Sight Time, walking through it.** A slow outward walk inside Aggro, then the search from where it ends.
   Keeps Aggro sight longer, but adds a third slow-walk mode beside the search's own, and leaves a seam where one walk
   hands to the other. Not picked.
3. **Only remove the pause** (they still walk back to the vanish point). Ruled out by the user: the walk back is half
   of what reads as robotic.

## The design

**In Aggro (`AggroState`)**
- Reaching their hunt target (`NavResult.Arrived` at their way out, or at their own guess when they have no slot) while
  nobody in the fight has her makes `LostPlayer` true at once. The exit line says why ("reached their place in the hunt
  and nobody has her: they search on from here").
- Lose Sight Time stays the countdown wherever they stand still for another reason: a mate has her and they face her
  from their slot, they can't get to their target (Blocked/Unreachable: "look round where they stand"), or Search
  Travel Limit runs out. Nothing else about it changes.
- Reaching her spot at the end of a Converge, without seeing her, counts as arriving. *(Builder's call, by the same
  rule: it is their place in the hunt.)*

**In Searching (a search started from Aggro after a lost fight, `AfterLostFight`)**
- When the job they lead or join is a Search, they **don't walk to the source**. They count as having arrived where
  they stand, so the coverage can start and the "search proper waits for every member" rule counts them in.
- If where they stand is outside the job's area, the area grows there first (`GroupJob.GrowAt`, logged, same rules as
  any growth: off-floor or nothing open round it refused with a warning, in which case they walk to the source as
  today and the warning says so).
- They set off at once at Search Creep with the walk sweep (`SweepTo`), as roaming does. There's no beat (already the
  rule after a lost fight).
- **Onward:** their first claim is the nearest unseen point that lies away from where she vanished: on their side of
  the vanish point, measured along the line from the vanish point to them. With no such point, the nearest anywhere,
  with a log line. Later claims use the normal rules (finish the room, nearest by walk). *(Builder's call on the exact
  test; the intent is that their first steps carry on outward.)*
- **This overrides the user's earlier rule** "walk to the source of the problem/attack THEN start searching", for
  lost-fight members only (user, 2026-12-11). That rule still holds for everyone else.

## Left to the builder

- Ending the hunt on arrival can't cut off a fight decision about a fresh vanish: a mate who has just lost her may
  still be in the glimpse grace, or the fight may be about to hold a pocket or deal new slots. Arrival ends the hunt
  only once the fight has nothing pending for this member. How that's read is the builder's call.
- Log wording, gizmos and tests. The onward pick and the "start where they stand" rule are pure enough for EditMode tests.

## Docs to update when built

- `docs/architecture/enemy-ai.md` (Aggro: Lose Sight Time, arriving).
- `docs/architecture/enemy-searching-and-jobs.md` (Joining from Aggro; "Members walk to the source" gets its exception).
- The design manual (`docs/manual/`) and its PDF, reprinted.
- The `_loseSightTime` tooltip on `EnemyController`.
- The paired-jobs spec: after a lost fight, members begin the search spread across different ways out, so partners
  have to find each other once pairs form.
