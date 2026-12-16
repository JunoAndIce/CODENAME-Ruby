# Count a throw once — design

**Status:** awaiting approval (2026-12-11)

## Why

The distraction count portrays an enemy getting fed up with Ruby provoking them (see *Distraction and the provoked enemy* in
`docs/architecture/enemy-searching-and-jobs.md`). In the play-test of 2026-12-11, Enemy (3) was provoked by
**one** throw: Ruby slammed Enemy (18) into Wall (3), and Enemy (3) counted two of its impact sounds (more than the
0.8 s Distraction Gap apart) and then the sight of the corpse lying still at 0.0 m/s. One throw from her is one
provocation.

## Goals

- Everything one throw sets moving counts **once** per enemy, whether they hear it or see it, however many times
  it thuds. That includes anything it knocks into (a crate, another body): the user's pick, "same throw".
- A thrown body that has come to rest doesn't count: it is lying there, not Ruby doing anything. They still look.
- A new throw counts again, even of the same corpse picked up and thrown once more.

## Non-goals

- Changing what they do about each sound or sighting: they still turn, the job still grows and sends someone.
  Only the count changes.
- Changing the Distraction Gap, Memory or Threshold, or what counts as Ruby doing something apart from the cases above.

## Approaches

1. **A throw id on the stamp; each enemy remembers the throws they've counted (picked).** `Disturbance.Stamp`
   gives every throw a new id. Knock-ons inherit it with the throw's time, as they already do. Impact sounds and
   sightings carry the id to the incident.
2. **Key on the body.** This counts a crate the throw knocked over as a separate provocation, against the user's
   pick. It also counts a second throw of the same corpse as nothing new, which is wrong.
3. **Mute a throw's later impacts at the source.** This makes the throw quieter for everyone. An enemy who only
   hears the third bounce would never hear it. It breaks hearing, not just counting.

## Design

- **`Disturbance`** (Core): the root record holds a throw id, a new one per `Stamp(body, origin)`. A knock-on stamp
  copies the id along with the origin and time. A new way to read it alongside the origin, such as
  `TryGetOrigin(body, out origin, out throwId)`.
- **`Stimulus`** (Core): an impact carries its throw id. 0 means none (a gunshot, a speech line).
- **`Incident`**: carries the throw id. `EnemySenses` sets it from the stimulus (heard) and from the body's
  record (seen, both in `Consider` and in the body-hit path).
- **`EnemyMemory`**: a short list of throw ids already counted, each forgotten after Distraction Memory.
  `NoteDistraction` takes the id: a throw already on the list doesn't count, but the time-based gap still applies
  to what turns them (`isNew`), as today.
- **At rest:** `EnemySenses.Consider` marks a body moving slower than Notice Speed as saying nothing of Ruby
  (`saysNothingOfRuby`), origin or not. This is the "an enemy down in front of them counts even when slow" exception:
  they still notice it and look, but it isn't counted.
- **Visible:** a throw that has already counted says so in the log ("the same throw as before: not counted"), so it
  doesn't read as dropped.

## Left to the builder

- Where the id counter lives, and its type. A static int in `Disturbance` is enough.
- Tests: the throw list in `EnemyMemory` (same id counts once, a new id counts, expiry), and the knock-on inheriting
  the id if it can be tested without physics.
