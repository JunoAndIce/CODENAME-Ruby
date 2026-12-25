# Seen flying, searched where it came from — design

**Status:** approved by the user 2026-12-19 ("build.")

## Why

The user: "if they manage to catch an object flying, they need to search where it came from. It makes no sense that if
they watch something fly from another room, but they search the room where the thing died."

They were already meant to (`EnemySenses.Consider` sends them to a throw's origin). Three things kept it from happening:

- **They looked too rarely.** A scan every 0.2 s tested only where the body was at that moment. A thrown body does 72 m/s,
  14 m a scan, so it crossed their view, or landed at their feet, between two looks. They then "found a body" lying there
  and searched their own room (Briefing, play-test of 2026-12-18).
- **The same body sent them back.** Having gone to where it was thrown from, finding it lying where it landed moved their
  search there, as a new body does.
- **The thud outranked the sight.** A crate seen flying ranks below the impact it makes, so the sound sent them to where
  it landed.

## What it does

- **They see the whole path.** A thrown thing remembers where it has been for the last half second, and an enemy's scan
  tests all of it since their last one. Same view rules as before: the cone, or Motion Radius all round, with a clear line.
- **Anything seen flying that leads back to a throw moves a search to the throw,** crate or body, whatever its priority.
  Distraction Gap and "already searching there" still hold it back.
- **The thuds of a throw they are following don't pull them away.** They glance at it.
- **The body of someone they saw thrown, or saw killed, isn't a new find.** Another body is, even one the same throw
  killed.
- **What they only hear is still checked where it landed.** A sound can't show which way it came from.

## Approaches

1. **The thing keeps its own short path, and each scan reads it (picked).** Costs a few sight rays for each thing in
   flight, and no extra sweeps.
2. Scan every physics step. Ten times the cost of the sweep for every enemy, for the sake of the rare throw.
3. Send anyone who finds a body with a live origin to the origin. Simple, but then they know where it came from without
   having seen it.
