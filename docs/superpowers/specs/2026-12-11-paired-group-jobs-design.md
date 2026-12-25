# Paired group jobs: design

Date: 2026-12-11. Status: Superseded by 2026-12-16-searches-without-jobs-design.md (never built).

## Intent

Group jobs (Checks and Searches, `GroupJob` / `JobBoard`) are worked in **pairs**. Two enemies who share a job stay
near each other the whole time, go to disturbances together, and regroup when the job calls for it. A job with an odd
number of members has one **lone** member.

Why: pairs are where the officers will later get animations and interactions with each other (nods, signals, one
covering the other). This change builds the behaviour those will hang on, with no new animations yet. A pair should
already read as two people working together from the camera.

## Goals

- Every member of a group job belongs to a **unit**: a pair or a lone member.
- Partners search **within Pair Radius of each other**: each clears points of their own, may drift and pause, but never
  ends up more than Pair Radius from their partner for long. Whoever gets too far waits for the other.
- When walking somewhere together (to the job's source, to a disturbance, to a regroup point), the pair walks as one: the
  leader walks there, the partner a step behind and to one side.
- Disturbances a job notices are handled per unit, by the rules under **Who goes to a disturbance**.
- A regroup brings every unit to one spot; when the search resumes they split back into their pairs and lone member.
- The **confirm beat**: a paired member who heard the same thing as the lone member goes over to meet them, both stop
  facing each other for a beat, and the paired member returns to their partner.
- Every unit decision is logged with its reason (`DebugLog.Info`), and every case the design can't handle warns.

## Non-goals

- Fights (Aggro, `Fight`, `FightBoard`, holds, hunts) don't change. Pairs exist only inside group jobs.
- **Serious things** (gunshot, enemy seen killed or flying, an unbooked body: `Incident.Mobilises`) still bring the
  whole job, as today (`JobBoard.Serious`).
- **The provoked one alone reacts** (`EnemyReactions.CountDistraction`) stays as it is: what provoked a member never
  reaches their job, paired or not. Distraction counting per noticer is unchanged.
- No new animations or animation set entries. The confirm beat is a facing pause with a clear place to hook a gesture
  later.
- Searches of their own (a lone glance, a scene with no `Intel`) are untouched.

## Anti-goals (failure even if it technically works)

- A partner wandering off alone, or the two drifting apart across a room.
- Partners snagging on each other in doorways or jittering side to side while keeping formation.
- A search that takes noticeably longer than today or leaves enemies standing still for long stretches. Waiting for a
  partner is a short pause, never a freeze.
- Members left between two systems: everyone always has exactly one unit and one thing to do (the existing "nobody left
  between two systems" rule extends to units).

## Constraints (project rules this must keep)

- **A job never moves anyone;** each member's state does (`SearchingState`). The job hands out roles and targets; the
  member's state walks.
- States never name other states; things done to an actor go through `SetState` with a reason.
- One scratch flood at a time (`FloorReach`): collect first, act afterwards.
- No serialized field moves out of `EnemyController` or `Intel`. New tuning goes on `Intel` (job-wide) as
  `[SerializeField] private` with a tooltip and an expression-bodied property.
- Enemies are they/them everywhere; AI types are named after enemies, never officers.
- No silent fallbacks: a case the design has a rule for is logged; a case it can't handle warns.

## Approaches considered

1. **Pairs as units inside the job (picked).** `GroupJob` groups members into units; coverage claims, checks and
   regroups are decided per unit; each member's state reads its role. One home for every rule, and pairs become real
   objects later animation work can hang on. Largest rewrite of `JobBoard.Noticed`, `JobBoard.Checker`, `GroupJob`'s
   check map and `SearchCoverage`'s claims.
2. **A partner link beside today's system.** Members stay individuals with a `Partner` field; followers shadow. About
   half the change, but every rule (nearest pair, regroup, confirm beat, re-pairing) becomes a special case spread
   across files, and any new rule that forgets followers lets one wander off.
3. **Formation movement.** Each pair is one virtual member in the job, and the movement layer glues the partner to the
   leader. Tightest look, but it fights `GridNavigator`'s per-enemy steering (snags in doorways), and the confirm beat
   needs the partner to act alone, which a formation can't.

The user picked 1, with partners searching on their own within a radius of each other rather than glued together.

## The design

### Units

- A **unit** is a pair (a **leader** and a **partner**) or one **lone** member. It is a plain class owned by `GroupJob`
  (like `SearchCoverage`): it moves nobody.
- **Pairs are made when the search starts** (everyone called in has arrived, `TryStartSearch`), not at the job's
  first frame, because members are called in one at a time. Members are matched closest-to-each-other first (greedy
  on distance, logged); with an odd count, the one left over is lone. Before that (Call, Gather, Go) members move as
  today. The pass runs once; later changes go only through the join and leave rules. *(My call.)*
  *Note (2026-12-11, searching onward after a hunt):* a lost fight's own officers now start the search where they
  stand, each at their own way out, instead of gathering at the source
  (`2026-12-11-search-onward-after-hunt-design.md`). So when pairs form after a lost fight, partners can be far apart,
  and the plan has to say how they come together without a walk back that reads as robotic.
- **Pairs are fixed:** the same two stay partners through splits and regroups, so later pair animations always involve
  the same people. A pair only changes when one of its two leaves.
- **Leader:** the one of the two who joined the job first. *(Builder's call how to break a tie on one frame.)*
- **Joining mid-job:** pairs with the lone member if there is one, as that pair's partner; otherwise becomes the lone
  member.
- **Leaving** (death, a grab, a fall, Aggro, dropped, merged away: every path through `GroupJob.Remove`): their partner
  becomes lone; if a lone member already exists, the two pair up (the one in the job longer leads). Logged.
- **Job size:** 4 and 6 are all pairs; 3 and 5 have one lone member; 1 is lone; 2 is one pair.
- **Merging jobs** (`JobBoard.Merging`): both jobs keep their pairs intact; only the lone members are re-matched (two
  lone members pair up, the survivor's leading). *(My call: "same two people" outranks closest-first.)*

### Walking together

When a unit walks somewhere as one (to the job's source, to a disturbance, to a regroup point, a Check's spot), the
leader walks to the target and the partner walks to a spot a step behind and to one side of the leader (a short
offset, kept on the side they stood on). The partner re-targets as the leader moves, through the ordinary navigator,
not by writing velocity. The pair arrives when the leader does. A partner who can't keep up (blocked, no path) logs it
and walks straight to the target instead. *(Offset size and how often the partner re-targets are the builder's call;
the anti-goal is snagging and jitter.)*

### Searching in pairs

- **Pair Radius** (new, on `Intel`, default 4 m): partners clear the area on their own, but a member may only **claim**
  an unseen point within Pair Radius of their partner's current position (`SearchCoverage.TryClaimNearest` and
  `TryClaimRecheck` gain the constraint). The room-finishing rule and walk-distance ranking apply within that.
- **Waiting:** when partners are more than Pair Radius apart, the one farther from the pair's last shared spot (where
  they last stood together) stops and looks about until the other comes within Pair Radius. Never both at once.
  *(Builder's call on the exact "who waits" test, as long as exactly one waits and it reads as natural.)*
- **Nothing free within Pair Radius** but free points elsewhere: the leader picks the nearest free point anywhere and the
  pair walks there together (Walking together), then splits to clear round it. The partner never leaves on their own
  for a far point.
- **Lone members** search exactly as members do today.
- Coverage, Search Minimum Time, drops and defers, re-checks and the end of the search are otherwise unchanged.

### Who goes to a disturbance

A disturbance here is an ordinary thing members of a running job notice (the path through `JobBoard.Noticed`). The
existing "same thing" grouping (same source and kind, or same cell for a sourceless sound, within 0.5 s:
`GroupJob.FindNoticing`) decides who noticed the same thing. Once the grouping window closes, the job decides once,
with the set of members who noticed it:

1. **Every unit noticed it** (all members of the job):
   - The **first** such disturbance since the search started or last resumed: the **nearest pair** to it goes, together.
     The others carry on searching. With no pair (a job of 1), the lone member goes.
   - The **second** such disturbance (before the search resumes from a regroup): **regroup**. Every unit walks to the
     disturbance's spot and meets there. See **Regroup**.
2. **Only one member noticed it:**
   - Lone: they go alone, as today.
   - Paired: they go, and their partner follows (the pair walks together, the noticer leading for this walk).
3. **Both members of one pair noticed it** (and not everyone): that pair goes together.
4. **The lone member and one member of a pair noticed it** (and not everyone): the lone member goes; the paired noticer
   does the **confirm beat** (below). Their partner stays.
5. **Several pairs noticed it** (not everyone): the nearest noticing pair goes; a lone noticer among them as in case 4
   with the nearest noticing pair's noticer. *(Builder: if case 5 with a lone noticer is awkward, the lone member going
   alone and nobody confirming is acceptable; say so in the log.)*

"Nearest" is by walk (the existing per-pick flood), falling back to the crow only when a unit is off the grid, logged.
A unit sent to a disturbance looks for Look Time and goes back to searching, as a single checker does today. The
search grows at the disturbance's spot when it's noticed (`GroupJob.GrowAt`), as today. A **Check** job (no area) sends
its whole unit: the pair walks to the spot together, looks, and returns. Who may go is otherwise unchanged (job under
way, not a Check's checker on their own spot, another job's thing stays that job's).

### Regroup

- Every unit walks to the disturbance's spot (pairs walking together), at Search Speed.
- When everyone has arrived, or after a short limit for stragglers (*builder's call; log who was late*), they look about
  together for Look Time, then the search **resumes**: units split back into pairs and lone member, the first/second
  count resets, and claiming starts from where each stands.
- A member who can't reach the spot is taken off the job as one who can't reach a source is today (with a warning).
- A serious thing during a regroup is handled as today (it moves the whole job anyway).

### The confirm beat

The lone member L and a paired member P (partner of A) noticed the same thing, and L goes to check it (case 4).

1. P stays with A for **Confirm Delay** (new, on `Intel`, default 1.5 s), facing the thing.
2. P walks to L, wherever L is now (on their way or at the spot).
3. When the two are within a few metres with a clear line, both stop facing each other for **React Time** (the
   existing `Intel.ReactTime`): the beat. This is the hook for a later gesture (nod, signal).
4. P walks back to A, wherever A is now, and resumes searching near them. L carries on with their check.

While P is away, A stops claiming new points and looks about where they stand until P is back (*my call: keeps the
pair together for the return and keeps the rule "always near their pair" true from A's side*). P's trip is limited by
Search Travel Limit; failing it, P logs why and walks back to A without the beat. If L leaves the job or the check
ends before P reaches them, P walks straight back to A, logged.

### Tuning added (on `Intel`)

| Field | Default | Meaning |
| --- | --- | --- |
| Pair Radius | 4 m | how far partners may be from each other while searching |
| Confirm Delay | 1.5 s | how long a paired member stays with their partner before going to meet the lone member |

Reused: React Time (the beat), Look Time, Search Speed, Search Travel Limit, Search Creep Factor.

### Debug and logs

- With `Intel` selected in Play: a line between each pair's members (the job's colour), and a ring of Pair Radius round
  each leader. The lone member gets a small marker.
- A selected enemy shows their unit role (leader / partner / lone) in the label `EnemyGizmos` already draws.
- Log lines: pairs made at job start; every case decision in **Who goes** naming the case and who; regroup start and
  end; waiting for a partner (once per wait); the confirm beat's steps; every re-pairing.

### Tests (EditMode, pure logic)

- Pairing: closest first; odd count leaves one lone; join and leave rules.
- The **Who goes** decision as a pure function from (units, noticers, first/second count, distances) to an outcome,
  covering cases 1–5.
- Pair Radius claim filter: a point beyond it is refused; nothing within it moves the pair.

Behaviour is still verified by play-testing the scene.

### Docs

`docs/architecture/enemy-searching-and-jobs.md` gets the pairs rules (and the "sending one to check" section is
rewritten); the design manual's group jobs section and tuning table follow, and the PDF is reprinted.

## Left to the builder

Marked *(builder's call)* above: tie-breaks for leader, merge handling of absorbed pairs, walking offset and re-target
rate, the exact "who waits" test, the straggler limit at a regroup, and case 5's lone noticer. The class and file
layout, and how `SearchingState` reads roles (sub-steps or a role object), are the builder's, within the constraints.

## Settled after the builder check (my calls)

- **When the job decides.** Each noticer faces the thing at once, as today; the job decides who goes when the 0.5 s
  grouping window closes, with the full noticer set, and nobody walks before that. The half-second reads as the beat
  an enemy gives before acting. `Noticed` stops answering synchronously; it records the noticer and the decision runs
  from the job's tick.
- **The first/second count** only counts disturbances every member noticed. Cases 2–5 don't touch it. In a job of 2,
  the second all-heard thing is a regroup at its spot, which is simply the pair going there together. In a job of 1,
  the lone member goes every time.
- **Checks.** The checker is a unit's leader; `ChooseChecker` and `ReconsiderOnJoin` pick a unit (its leader by
  today's rule), and the checker's partner walks with them. The other units follow the checker at Follow Distance as
  today, each partner walking with their leader. `CanCheck`'s guard covers the checker's whole unit.
- **Go, arrivals and Search Minimum Time** stay per member: partners walk to the source together, but each member's
  own arrival counts, as today.
- **Regroup and the confirm beat** are sub-steps inside the Search step, not new `JobStep` values. A Signal or
  Mobilise (a serious thing) cancels any regroup, confirm beat or pair check under way, logged, and takes the whole
  job as today.
- **Distraction counts** stay per noticer. A partner who follows their noticer isn't distracted by it and counts
  nothing. A member provoked into Aggro leaves the job, and the leave rule applies, whatever they were doing.
- **Claims.** The room-finishing rule works within Pair Radius and never pulls a member beyond it. When the leader
  picks a far point for the pair, both release their current claims (`Coverage.Release`) first. A partner's walk to
  their own claim is dropped, with its claim, when the pair starts walking somewhere together.
