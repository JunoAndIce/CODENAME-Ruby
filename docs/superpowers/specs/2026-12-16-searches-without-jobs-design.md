# Searches without group jobs: design

Date: 2026-12-16. Status: design, awaiting approval. Test scene: `TestPrecinct.unity`.

Supersedes `2026-12-11-paired-group-jobs-design.md` (never approved) and the group-job parts of the
enemy-searching specs before it. Folds in issue 5 of the 2026-12-16 list (searches end at once, nothing sets
enemies off again) and issue 1 (the hold's check isn't readable).

## Intent

Group jobs (`JobBoard`, `GroupJob`) were meant to show enemies working together. In this game they work
against it:

- **On a small Hotline Miami floor a team clears a room before Ruby can use the window.** A search should
  leave a gap the player can read and plan around: a lure, a slip past, a hit on someone alone.
- **A lone enemy searching across several rooms takes forever.** So the size of a search has to come from the
  place, not from how many enemies are on it.
- **The player can't see a job.** Nothing shows who was sent, where, or why. And about 25 rules decide the
  outcome: merges every Intel Interval, a fill that keeps pulling in anyone free within 15 m, extras sent to a
  random spot 10 to 20 m off, bumping, the third look turning into an attack search, and map-wide books that
  turn a body into a glance. A player can't plan around rules they can't see.

So jobs go. **Only the enemies who saw or heard something themselves go to it** (the user's pick), and a
search covers **one room**. Teamwork is what's left when two of them end up in the same room: they share what
has been seen and split it.

## Goals

- Who goes is exactly who sensed it. Nobody is called in, pulled along, bumped or sent home. Ruby decides
  who she lures by what she lets them see or hear: a thrown crate pulls one or two; a gunshot pulls everyone
  in earshot.
- A search covers the room where the thing happened, or, outside any room, the stretch of corridor round it.
- Each searcher gets a window the player can learn: they walk there, stand in a confused beat, then look. A
  room search lasts at least Search Minimum Time from **their own** arrival.
- Two searchers in one room share one record of what's been seen, and split it.
- Searches read only what the enemy knows themselves. A body they haven't seen is a search for them.
- The job code is deleted, not switched off.
- Every decision is logged with its reason (`DebugLog.Info`). Every case the design can't handle warns.

## Non-goals

- Fights, Aggro, the hunt and the hold's tactics. The one change to the hold is how it hands over to a search
  (below).
- The shared knowledge pool in fights (`FightBoard`, `AggroState` still read `Intel.Published` for Ruby).
- Glass (issue 4), search walks in tight corridors and crowding (issue 2), the bound pose on a grab (issue 3).
  Those come next, in that order.
- A real animation for the confused beat. It gets a slot and a stand-in clip; the user picks the clip later.

## Anti-goals

These would make it a failure even if it works:

- An enemy who comes over something and leaves without seeing it (today's "has no room for them ... they go
  back to patrol").
- Anyone moved by something they didn't sense: a hidden call, a fill, a merge by another name.
- A searcher cut short because someone else finished first (today's job #2 ending while Evidence Clerk walked in).
- Walking back over ground already covered. Stopping dead. A group acting on one frame.
- A silent fallback anywhere.

## Constraints

From `CLAUDE.md` and the user's standing rules:

- The state machine's table (`EnemyController.BuildTransitions`) is the graph. States don't name each other.
  Every change carries a logged reason.
- `EnemyReactions` holds the reactions. `EnemyReactions.BecomeWary` is the only writer of `Wary`.
- No serialized field moves out of `EnemyController` or `Intel` into the plain classes.
- One scratch flood at a time, read through `FloorReach`.
- Animation clips are data: a new beat is an `AnimBeat` value, a slot on `CharacterAnimationSet` and a Build
  Controller run, never code that picks a clip.
- Smooth, real movement: carry motion across state changes.
- Enemies are they/them in comments, logs and docs.

## Approaches

- **A. Strip in place (picked).** Delete the job code. `SearchingState`'s solo path becomes the only path
  and gains the room search, built from the existing `SearchArea` flood and `SearchCoverage`. Work goes in
  steps that each leave the game playable. Keeps every fix already in that code: stalls, deferrals,
  dropping unreachable points, the onward pick, starting where they stand after a fight, the beats. Risk:
  `SearchingState` is 913 lines with job and solo branches woven together, so leftovers need hunting down.
- **B. Rewrite `SearchingState` from scratch** around the same flood and coverage. Cleaner on day one, but
  each past fix in the old state is a bug to solve again, and each cost a play-test to find.
- **Dropped: keep jobs as one-enemy jobs** (cap 1, no calls, no merges). Smallest diff, but it keeps about
  2,000 lines nobody would use, and its merge rule would fold two searchers in one room back into a job.

The user picked A: "strip in place".

## The design

### Who goes

Whoever saw or heard it, each on their own, through `EnemyReactions.Investigate`. From Idle or Patrol it is
`BeginSearch` with the incident, every time: `Intel.Handle` and everything behind it go. There's no "left to a
job", no recruiting, no dismissal.

Several enemies who hear one thing each go. Arriving together is handled by the area walk that already exists
(arrive once progress stalls inside Search Reach or Search Start Radius).

### Two sizes

The size follows today's split between a Check and a Search, so the behaviour map keeps its meaning:

- **A room search** when the incident makes a search (`Incident.MakesSearch`: a body, a loose gun, an enemy
  seen flying, a fast object) or is an attack (`SearchForAttack`: a gunshot, a lost fight, anything to an enemy
  who has seen Ruby, anything near recent news of her).
- **A short look** for the rest: a thud, a crate landing, the whip, a moving thing, to an enemy who doesn't
  know Ruby is about.

*My call:* an enemy who has seen Ruby treats every later thud as an attack (`ShouldSearchForAttack`, today's
rule), so for them a thud is a room search. That's the "they know she's about" escalation, visible because
they saw her.

### Walking there, and the confused beat

On entry from Idle or Patrol they play the Notice beat toward the spot, as today. Then they walk:

- **Short look:** to Search Reach (1.5 m) round the spot, at Search Speed.
- **Room search:** to the source, within Search Start Radius, at Search Speed. The source is the spot, or
  when it has no way in, the nearest reachable ground of the area's own flood, or the nearest reachable
  ground in sight of it (today's `JobBoard.TryGetSearchStart`, moved to where the search lives).

**On arrival they play a new beat, `AnimBeat.Confused`,** for Confused Time (new, on `EnemyController`,
default 1 s): they stop, face the spot and stand there, puzzled. This is the "go, stand and wait in confusion
for a second" the user asked for. Then:

- **Short look:** Look (Look Time, the sweep they already do), then the Stand Down beat, then back to patrol
  or idle.
- **Room search:** clearing (below).

**When the walk in fails** (no path, which warns, or a stall that outlasts Search Travel Limit, which is
logged), they play the Confused beat where they stopped, so the player still sees the moment. Then, *my call*:

- **Short look:** the look and the stand-down from there, as today.
- **Room search, stopped inside the area:** they start clearing from where they stand, as if they had arrived.
- **Room search, stopped outside it:** they look about from there for Search Minimum Time and stand down.
  They claim nothing, so every point beyond the blockage stays in the record for whoever can reach it,
  instead of each being deferred and dropped with a warning. A stall short of the circle is not a failure
  until Search Travel Limit runs out: they keep trying, as today.

Nobody is taken off anything for failing to arrive: there's nothing to be taken off. They have still looked,
from as close as they could get.

*My call:* the beat needs a clip slot on `CharacterAnimationSet` and a Build Controller run. Until the user
picks a clip, the slot takes an existing idle (`HumanM@Idle01-Idle02` is the likeliest). It's a full-body beat
like Notice and Stand Down.

### What a room search covers

A `SearchArea` built at the spot, with **one patch and no growth**:

- **The spot is in a room holding no rooms** (`Intel.LeafRoomAt`): that room, whole, out to its walls. Nothing
  outside it.
- **Otherwise** (a corridor, or a floor-sized room's open floor): the ground within Search Area Radius (6 m)
  of the spot, **stopping at the doorways of rooms**. Today's flood walks through a doorway inside the
  circle and marks the room behind it. The new one doesn't, or a shot in a corridor would send the hearer
  through every office along it.
- **Amended 2026-12-17, after play:** either way, a side room whose doorway the flood meets within Search Area
  Radius of the spot is searched whole too, with no chains past it. Ruby lost at the end of Cell Walk hid in a
  cell; the searcher cleared the whole walk and gave the all-clear one doorway from her.

`RoomIndex` already warns at load about a room with no rooms inside it that covers more than half its floor.
That warning is the guard against a "room" search that is really the whole floor.

### Clearing and sharing

Clearing is today's roam, unchanged in feel: claim the nearest unseen point by the walk (finishing the room
they're in first), creep there at Search Creep Factor of Search Speed with the view sweeping, move on as soon
as it's seen. Defers, drops and their warnings stay. Re-checks fill the minimum when nothing is left unseen.

**Sharing is by place, not by team.** `Intel` keeps the live room searches: each is a `SearchArea`, its
`SearchCoverage` and the enemies using it. A searcher whose spot lies inside a live one's area
(`SearchArea.Contains`) uses that record. Otherwise they build a new one. The record is dropped when its last
user leaves. So two enemies who hear one shot clear one office between them, each heading for points the
other hasn't claimed (the claims already do this). Someone who comes 30 s after the last one left searches
it fresh, which is what a person would do.

*My call:* the record holds no steps, no clock and no lead. It never moves anyone, and nobody joins anyone
else's search by it; it only shares what has been seen. **A short look never touches a record:** an enemy
checking a thud in an office others are clearing walks to the thud, stands puzzled and looks, on their own.
That is what a person who only heard a thud would do. So the record lookup happens for room searches only.

### Ending

**Each searcher ends their own search** when nothing in the shared record is unseen **and** Search Minimum
Time has passed since they themselves arrived (or started where they stood). So a late arrival still gets
their own look, re-checking ground the other already saw, and two searchers in one room leave at different
moments. A re-check or a look in progress stops at once. With no ground to clear, they warn and look about for
Search Minimum Time, then stand down, as today.

Then the table sends them to Patrol (aggressive if wary) or Idle, as today.

### Something new mid-search

Their own count always takes it first (`CountDistraction`), with every rule as today: Distraction Gap,
Distraction Memory, Threshold, one throw counts once, a mate's shot doesn't count, a body lying there doesn't
count. At the threshold they go after Ruby, as today.

Then:

- **A serious thing** (a gunshot, an enemy seen killed, a body they haven't seen, an enemy seen flying;
  `Incident.Mobilises` and the flying test) **retargets them whatever its priority**: they search there,
  walking, with a new beat on arrival. Within Distraction Gap of their last serious retarget it only turns
  them (no yanking back and forth in a firefight). **Inside the area they're already searching**, a gunshot
  makes the record look again: every point is unseen again, and the minimum restarts for each searcher who
  heard it (their own clock). *My call:* at most once per Distraction Gap per record, as today's once per gap
  per job, so a run of shots is one look again. A user who didn't hear it keeps their own minimum; they find
  the points unseen again and clear them, which moves nobody. Anything else serious there only turns them,
  since they're already searching that room.
- **Anything else at a strictly higher priority** retargets them.
- **Anything else** turns them (the Notice beat, Distraction Time), and the search waits behind it.

Nobody is sent to check something for anyone else.

### After a lost fight

`AggroState.Exit` still asks for a search marked `AfterLostFight`, with the vanish point, the guess and the
onward heading. The area is built **at the guess** (where they think she went), by the same rule as any
spot: its room when it lies in a room holding no rooms, else the corridor stretch round it. *My call:* the
guess, because after a hunt they have run on toward it, and searching the vanish point's room would turn
them round.

**The vanish point is used instead, with a log line saying why,** when there is no guess (`AggroState.Exit`
gives none within 0.5 m of the vanish point), or the guess can't be searched from: on no grid or on another
floor (these warn), or with no open ground round it (inside a wall or a prop). A guess inside a wall is
first moved to the nearest reachable ground, as `AggroState.Exit` already does for the vanish point; only if
that fails does the vanish point take over.

They start where they stand when they're inside the area, with their first claim onward, as today
(`_startHere`, `SearchCoverage.LiesOnward`). Outside it, they walk in. Either way, no Notice beat (the user,
2026-12-08). No Confused beat for one who starts where they stand: they never arrived anywhere.

### The hold's end (issue 1)

Today the hold ends "found empty" as soon as the members' eyes together have seen the whole pocket
(`FightBoard`, `HidingPocket.SeenWhole`), often before the lead reaches where she went down. Then everyone
searches at once and nobody visibly checks her spot.

Now, **someone always walks to where she went down.** When the pocket is found empty:

- The lead, if there is one, is the one who goes. If there's none yet (found empty before Hold Time ran
  out), the board picks one the way it already picks a lead (`TryPickChecker`: the shortest walk).
- Everyone searches the pocket's room. Their requests are marked as a lost fight, as today, except the
  lead's: theirs walks to the spot (their check spot) and plays the Confused beat on arrival. A lead who is
  already standing there arrives at once and plays it there.
- The others start where they stand, as after any lost fight.

The record is shared, so while the lead stands puzzled the others are already clearing round them.

**When it can't be done as designed,** *my calls*:

- **The lead's walk fails** (blocked past Search Travel Limit, or no path): as for any room search, they play
  the beat where they stopped and go on by the rule under **When the walk in fails**. Nobody takes over: once
  she's found empty the hold's hand-over of a failed lead (`HoldRules.JudgeCheck`, `NewLead`) is gone, and a
  second enemy setting off late toward the spot would read as a new event.
- **No lead can be picked** (nobody can reach the spot, or every holder is barred or still in their pause):
  a warning saying why, and the room search goes ahead with everyone starting where they stand.
- The lead and their check spot are chosen **before** the holders leave Aggro (`EnemyHold.CatchUp` acts on
  found-empty the same frame), and the spot must outlive `Hold.Reset()` in `AggroState.Exit`, by travelling
  in the lead's search request.
- The lead's request is a lost fight's in every way but one (no start where they stand), so it doesn't trip
  `StartEntryBeat`'s warning for entering from Aggro: a flag on `SearchRequest` (name the builder's) says so.

### Bodies, guns and what a search knows

**A search reads only what the enemy knows themselves.**

- **Bodies:** a body they haven't seen themselves (`EnemyMemory.KnowsBody`) is a room search for them,
  whoever else has seen it. The squad's books no longer turn a body into a glance. Their own memory still
  stops the same enemy searching the same body twice.
- **Loose guns:** the same rule.
- **Is it an attack?** `ShouldSearchForAttack` reads their own memory only (`EnemyMemory`, which still holds
  what they heard said within Speech Range in a fight's call-outs). Not the pool. `EnemyAwareness.TryGetNewestRedFact`
  merges the pool, so this needs a memory-only read (`EnemyMemory.TryGetNewestRed` with `IntelSnapshot.Empty`
  does it); fights keep the merged one.
- **Telling** goes with jobs (`JobBoard.TellOfRed`, `WasToldOfRed`, `BeToldOfRed`). `KnowsRed` becomes
  `HasSeenRed`.

This settles the reopened map-wide knowledge question **for searches**. Fights keep the pool.

## What goes

- `JobBoard.cs` and its six partial files, and `GroupJob.cs`, with `JobKind` and `JobStep`.
- On `Intel`: every job forwarder (`Handle`, `Leave`, `JoinFromAggro`, `DropFromSearch`, `Covers`,
  `TryGetSearchStart`, `Serious`, `Mobilise`, `Noticed`, `AnotherJobHas`, `CoverageOf`, `CheckDone`,
  `HandleAtOwnJob`, `RaiseJobAt`, `NoteArrived`, `CheckerOf`), and the tuning Job Cap, Job Match Radius,
  Gather Time, React Time and Call Time. Intel Interval goes too, unless the builder finds a reader other than
  the board.
- On `EnemyController`: `Job`, `FollowJob`, Sent To Look Threshold, Follow Distance, Search Duration (a room
  search ends by clearing, and a short look by Look Time).
- On `EnemyReactions`: `CanJoinJob`, the job branches of `Investigate`, the job half of `BecomeWaryAt` and of
  `Distract`.
- On `EnemyMemory`: `TimesSentToLook`, `NoteSentToLook`, `NoteRaisedAt`, `WasToldOfRed`, `BeToldOfRed`.
- On `EnemySenses`: the squad-knows test for bodies and guns, and `Glance` if nothing else calls it.
- On `KnowledgePool` and `IntelSnapshot`: the body and gun books (only the glance, the job's serious test and
  the Intel gizmo read them).
- On `SearchArea`: the patches and growth (`Absorb`, `MoveSourceTo`, `TryGetPatchAt`, `SharedRoom`,
  `Growth`, the per-patch lists), and the flood's walk through doorways from outside a room.
- On `SearchCoverage`: `AddGround`, `RestartMinimum`, and `StartedAt` as the end test (the minimum moves to
  each searcher).
- In `SearchingState`: Call, Gather, Signal, the checker and followers, `CheckForJob` (sending one to check),
  `_throughCall`, `_arrivedInCall`, `_onJob`, `SyncJob`, `Dismiss`, the own-start-per-job fields, and the job
  halves of `Tick`, `FixedTick`, `Finished`, `Reason` and `Priority`.
- The Intel gizmos for jobs. The live room searches get their own (each record's area outlined, unseen points
  as dots), as `OnDrawGizmosSelected` does for jobs today.

## What stays

The `SearchArea` flood (one patch), `SearchCoverage` (claims, defers, drops, re-checks, the onward pick),
`SearchRequest`, `Incident`, the beats, the distraction count and provocation, `ProvokedUnseen`, wary and the
aggressive patrol, the behaviour map, speech and call-outs in fights, fights, the hold (but for its hand-over),
`OnwardPickTests`.

## Tuning

- New on `EnemyController`: Confused Time (1 s).
- Changed meaning on `Intel`: Search Area Radius is now only the stretch of a search outside any room. Search
  Minimum Time is now each searcher's own minimum from their arrival.
- Removed: as listed under **What goes**. Their scene values go with them, which is fine for deleted fields.
  TestPrecinct's Search Start Radius (5) and Search Minimum Time (6.92) carry on as they are.

## Order of work

Each step leaves the game compiling and playable in TestPrecinct.

1. **New rules on top, jobs off at the door.** `Investigate` begins a search of their own every time; the
   live room-search record on `Intel`; the one-room area; the per-searcher end; the Confused beat (enum,
   slot, stand-in clip, Build Controller: the user runs the rebuild if the CLI can't); serious-thing retargets;
   own-knowledge bodies, guns and attack test; the hold's hand-over. `Roam` and its helpers take a
   `SearchCoverage` instead of a `GroupJob`. Play-test.
2. **Delete the job code** and every branch it leaves dead. Compile check, EditMode tests.
3. **Trim `SearchArea` and `SearchCoverage`** to what's left. Compile check, tests, play-test.
4. **Docs and manual.** Rewrite `docs/architecture/enemy-searching-and-jobs.md` as `enemy-searching.md` and
   fix every link to it (`CLAUDE.md`'s topic table and assembly table, `enemy-ai.md`). Update
   `project-history.md`. Update the design manual's "Working together" section, the States list and the "Group
   jobs" rows of the tuning reference, and reprint the PDF. Mark the paired-jobs spec superseded.

Then the end-of-plan reviewer, in the background.

## Tests

EditMode, on `TestFloor`:

- The one-room area: a spot inside a room marks that room only; a spot in a corridor marks corridor ground
  within the radius and no room through a doorway.
- The live record: a second searcher whose spot is inside a live area gets the same record; one outside gets
  a new one; the record is dropped with its last user.
- The per-searcher end: one who arrives after the area is all seen still waits out their own minimum.

These cover the logic only. Behaviour is verified by play.

## Play-test list (TestPrecinct)

With `RUBY_STIMULUS_LOGS` on as well as `RUBY_DEBUG_LOGS`, so the gunshot trail of issue 5 shows:

1. Throw a crate near one enemy: only those who saw or heard it go; each stands puzzled, looks, stands down.
2. Fire a shot: everyone in earshot searches the room it came from; nobody else moves.
3. Two enemies hear one thing in one office: they split the room and leave at different moments.
4. Kill an enemy, let a second find the body after the first searched it: the second searches too.
5. Lose a hunt: the hunters search on from where they stand, into the room she headed for, without turning round.
6. Hide in a pocket during a hold: one walks to where she went down and stands puzzled; the rest search round.
7. Fire during a search, in the searched room: they look again.
8. Throw things at a searcher three times: they come for her.

## Left to the builder

- Names: the live-record class on `Intel`, the beat (`Confused` is a suggestion), where `TryGetSearchStart`
  lands.
- How the area stops at doorways (a test passed to `PathGrid.CollectGround`, as the room test is today).
- Whether the stand-in clip is `HumanM@Idle01-Idle02` or another idle; the user picks the real one.
- Whether Intel Interval has a reader left.
- What `Incident` and `SearchRequest` fields lose their last reader and go.
- Log wording, within the house style.

## Out of scope, noted

- `Assets/Scripts/SeeThrough.cs` and its `.meta` are untracked although committed code uses them: a fresh
  clone won't compile. To commit with the glass work (issue 4) or sooner.
- A ragdoll may tunnel through walls (a body flew 46 m after a 37 m/s hit, 2026-12-16 log).
