# JobBoard audit (2026-11-26)

`Assets/Scripts/Enemies/JobBoard.cs`, 1,511 lines, read in full, with its callers (Intel, SearchingState,
EnemyReactions) and the classes it leans on (GroupJob, SearchArea). Read-only: nothing here is changed yet.

## Verdict

The design holds up: there is one test for "is this the job's" (`Covers`, used by FindMatch and by a member's
own job), one way onto a job (`JoinMember`), one way to start one (`StartJob`) and one way to call someone in
(`CallIn`). Members read job state and never decide for the job, as the rules want. The rot is at the
edges: a handful of checks written out two to four times, a forwarding layer in Intel whose docs have
started to disagree with JobBoard's, and comments that tell history. The length itself is a readability cost,
not a design fault.

## A. Written more than once (behaviour-neutral fixes)

1. **"Is this point on the job's floor"**, with the same "name both floors" message, is written four times:
   TakeSerious, Noticed, GoToSignalledThing, and SearchingState.WalkToSource. Noticed also tests the condition
   twice, inverted, to fit a WorldToCell check in before it. Fix: one `SearchArea.IsOnFloor(point)` and one
   floor-name helper for the messages.
2. **"Is the job open"** (`Step != Done && Count > 0`) is written in Covers, AnotherJobHas and AnyJobSharesRoom.
   Fix: `GroupJob.IsOpen`.
3. **AnyJobCovers walks the jobs the way FindMatch already does.** Fix: `FindMatch(point) != null`.
4. **"Free to be called"** (not the lead, CanJoinJob, not dropped) appears in AnyoneFree and FindCallees, and
   a comment says it's "the same test". Fix: one `CanCall(job, enemy)`.
5. **The extras' distance** (Job Match Radius + 2 m to 2.5 times it) is written in TryFindExtraSpot and again
   in MergeExtras' dismissal message. Change one and the log lies. Fix: two named values that both read.
6. **"it is full / it has gone past needing anyone"** appears in Handle and JoinFromAggro. Fix: one helper.
7. **Every member follows the job** is a loop written four times (Upgrade, MoveTo, ResumeWhereItIs twice), and
   **every member goes wary** twice (Elevate, Upgrade). Fix: `FollowAll(job)` and `WaryAll(job)`.
8. **ClearLineAtEye restates CanSeeSpot's rule** (raise the line to eye height so the floor doesn't block it),
   but from another standing point. Fix: `EnemyController.CanSeeSpotFrom(stand, point)` next to CanSeeSpot.
9. *(Optional)* AdvanceCall and AdvanceFill share their queue loop (take the next, skip anyone already on
   the job, CallIn, restart a clock). They differ in the full check and in which clock restarts, so sharing
   the loop would need two parameters. Worth it only if a third caller appears.

## B. The forwarding layer in Intel

Intel forwards all 19 public JobBoard members, each with its own doc. That is by design ("Intel forwards
what the enemies call"), but two copies have drifted already:
- `Intel.InSearchArea` says "the circle round its place, or a room it marks". JobBoard's says any patch's
  circle, since grown searches have several. **It has no callers**, so delete it.
- `Intel.NoteArrived` says "reached the spot or a Search's area". JobBoard's says a Search counts arrival at
  its source (within Search Start Radius).

Three members are a GroupJob read passed through two layers, and their callers already hold the job:
`StepDuration` (job.StepLength), `CheckDone` (job.EndCheck, which is internal and reachable inside Ruby.Game)
and `InSearchArea` (job.Area.Contains). Fix: SearchingState reads the GroupJob directly, and these three go
from both classes. The other forwarders keep a one-line "See JobBoard.X." doc, so each rule is written down
in one place.

## C. Small hygiene

10. `_warnedNoChecker` never forgets a job, so closed jobs stay referenced for the whole session. Fix: drop
    the job from the set when it closes, or keep the flag on GroupJob.
11. A log line in TryGetSearchStart reads "they walk ... and spreads out" ("spread").

## D. Comments that tell history

These describe what the code used to do rather than the rule it follows now: line 298 ("the choice used to
be made by whoever asked first"), 311 ("as it always did"), 357-362 ("the old lazy choice", "the old first
query", three times), 632 ("as before rooms"), 770 ("in place of the old gunshot-only mobilise") and 1019
("the old reason ... was deleted with the single scout"). Fix: restate each as the present rule and the
failure it prevents. The "(user, 2026-11-11)" tags (772, 820, 1166) credit a decision. Keep or drop them as
you prefer; the rule they mark stays either way.

## E. Structure: split into partial-class files

Merging can't stand alone as its own class without opening up most of the board, because it calls Covers,
Upgrade, Leave, JoinMember, StartJob and the checker choice. Partial-class files give the readability gain
without that cost. Each file keeps the fields only it uses.

| File | Holds | About |
| --- | --- | --- |
| JobBoard.cs | fields shared by all, Advance, SearchIsOver, AdvanceTo, LengthOf, NoteArrived, DropFromSearch, Leave | 250 |
| JobBoard.Calling.cs | AdvanceCall, CallIn, AdvanceFill, FillOpenJobs, AnyoneFree, FindCallees (+ _calling, _candidates) | 170 |
| JobBoard.Checker.cs | CheckerOf, ChooseAfterRestart, ChooseChecker, NearestToSpot, LogChecker, ReconsiderOnJoin | 90 |
| JobBoard.Incidents.cs | Handle, JoinFromAggro, GrowToGuess, StartJob, Covers, FindMatch, Converts, HandleAtOwnJob, RaiseJobAt, JoinRunningSearch, Elevate, JoinMember, TellOfRed, Upgrade, TryGetSearchStart | 450 |
| JobBoard.Serious.cs | Serious, EnemyOf, Mobilise, TakeSerious, CanTakeSpot, LookAgainForGunshot, GoToSignalledThing, MoveTo, ResumeWhereItIs | 260 |
| JobBoard.Noticed.cs | AnotherJobHas, Noticed, CanCheck, SendToCheck, CoverageOf, CheckDone | 140 |
| JobBoard.Merging.cs | Working, MergeOne, SharedRoom, Merge, MergeExtras, TryFindExtraSpot, AnyJobCovers, AnyJobSharesRoom (+ _moving, _extras) | 160 |

Each new file needs its .meta made by Unity. enemy-searching-and-jobs.md and CLAUDE.md's Assemblies row
should name the split.

## Suggested order

1. A, B and C together: small, behaviour-neutral, and each one shrinks the file.
2. D, the comments.
3. E, the split, last, so the first two show up as readable diffs rather than as moved code.

## Checked, fine

- Members (SearchingState, EnemyReactions) read Step, Kind and Checker but make no job decisions.
- One Covers for FindMatch and an enemy's own job; one JoinMember; one StartJob; one CallIn.
- The two NearestToSpot overloads are one rule (skip members out checking, unless all are).
- The long doc comments sit on the right methods.

## Done (2026-11-26, uncommitted)

A to E applied. Deviation: `CheckDone` stays a board call through Intel, because it writes to the job and the
board is the one writer; only the read (`StepDuration`) and the dead `Intel.InSearchArea` were removed.
`GoToSignalledThing`'s guard is now `SearchArea.IsOnFloor`, which is false when both the thing and the area are
on no grid (before, two nulls compared equal and the move went ahead); that is a job already warned about at
its start, and it now resumes where it is with the error. The "(user, 2026-11-11)" tags were kept.
