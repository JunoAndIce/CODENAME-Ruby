# Enemy AI: searching and distraction

Split out of `CLAUDE.md` to keep the per-prompt context small. Read it before changing this system, and keep it
current when you do. The rest of the enemy AI (ownership, sight, Aggro, fights, patrol, rooms, knowledge, senses, the
behaviour map) is in `enemy-ai.md`. The design is spec `docs/superpowers/specs/2026-12-16-searches-without-jobs-design.md`.

## Who searches

- **Only those who saw or heard it themselves, each on their own** (`EnemyReactions.Investigate`). Nobody is sent,
  called in or recruited, and nobody follows anyone. Group jobs did all of that until 2026-12-16 and were removed: on a
  small floor a team pooled onto one search cleared it long before the player could play round it, and everyone pulled
  in lost the clear role of the ones who had actually noticed something. Those who didn't notice stay where they are,
  which is what leaves room to sneak past a search.
- From Idle or Patrol, `Investigate` holds the incident for their own **Reaction Time** (Min to Max, 0.2 to 0.8 s,
  rolled each time; `PendingReaction`), and `EnemyReactions.Tick` makes it `BeginSearch` when it runs out. Meanwhile
  they carry on as they were. Without it, everyone who heard one gunshot started the search and its Notice beat on
  the same frame. Something stronger sensed in the wait (serious over not, then a strictly higher priority) takes the
  waiting one's place and is acted on when the first was due: hearing more never makes them slower. If a fight or the
  chain has taken them by then, the reaction is dropped, logged. Already searching, it goes to
  **Something new mid-search** below, at once. Aggro, Rearm and the overridden states (Grabbed, Ragdoll, Dead) ignore it.
- **Problem or attack.** A SearchForProblem becomes a **SearchForAttack** when they know Ruby is about
  (`ShouldSearchForAttack`): they have seen her (`EnemyMemory.HasSeenRed`), or their own newest news of her is at most
  Attack Near Time (15 s) old and within Attack Near Radius (20 m) of the point, on the same floor (floors are
  independent). It reads **their own memory only**, never the pool: map-wide news made every enemy on the floor treat a
  thud as an attack. An attack latches them wary for good (`EnemyReactions.BecomeWary`, the one writer of `Wary`), so
  their search ends on an aggressive patrol, taken or not.

## One way in

- Whoever sends them to Searching asks first, with `EnemyController.RequestSearch(SearchRequest)` (an `Incident`, and
  for a lost fight its flag, guess and onward heading), and `SearchingState.Enter` takes the request. `BeginSearch` is
  ask-then-`SetState`, for Idle and Patrol; `AggroState.Exit` asks alone, because the table makes that transition, and
  only when `LostPlayer` is what's sending them on. One already searching takes `Retarget`, which has no `Enter`.
- **Entering with no request logs an error** and searches where they stand at the lowest priority: a visible guard, not
  a silent default. A caller that forgot to stage the target once searched some remembered spot without a word.
- **Beats** (`EnemyBeat`, under Beats in `enemy-ai.md`). From Idle or Patrol they stop and turn to the spot for Notice
  Time before the first step. After a lost fight they start at once, with no Notice beat (the user, 2026-12-08). Anything
  else reaching Searching warns and starts no beat. The search's `Tick` and `FixedTick` wait behind any beat, so a beat
  never eats search time.

## Two sizes

- **A short look** for a thud, a crate landing, the whip or a moving thing, to someone who doesn't know Ruby is about.
  They walk to within Search Reach (1.5 m) of the spot at Search Speed, stand puzzled (below), look about for Look Time
  and stand down. A short look never touches a room-search record: one who only heard a thud in an office others are
  clearing checks the thud on their own, as a person who only heard a thud would.
- **A room search** when the incident makes one (`Incident.MakesSearch`: a body, a loose gun, an enemy seen flying, a
  fast object), is an attack, or is the empty pocket's check (`SearchRequest.ChecksSpot`). They walk to the area's
  source, stand puzzled, then clear the area (below). The split is the old Check/Search split, so the behaviour map keeps
  its meaning. Since an enemy who has seen Ruby treats every thud as an attack, for them a thud is a room search: the
  "she's about" escalation the player can see, because they saw her.
- **No `Intel` in the scene** warns and turns a room search into a short look: Search Minimum Time and Search Start
  Radius are the squad's.

## The walk in and the Confused beat

- **Room search source** (`RoomSearch.TryGetSearchStart`), best first: the spot itself when they can reach it; else the
  area's own ground nearest the spot that they can reach (flooded from the spot, so on its side of every wall: a source in
  an office starts them in that office, never in the corridor behind its wall); else the reachable ground nearest it as
  the crow flies, but only with a clear eye-height line to the spot, because that ground can lie behind a wall. The first
  two are kept on the record per place, so they flood once; the third is worked out from their own reachable ground and
  kept for them alone, since another searcher may not share it. Arriving is reaching Search Start Radius of the source,
  at once with a clear line to it, or when the area move stalls anywhere inside it, so several sent to one source stop
  where the first ones stand instead of pushing at them.
- **On arrival they play the Confused beat** (`AnimBeat.Confused`, Confused Time, 1 s, on `EnemyController`): they stop,
  face the spot and stand there puzzled. This is what makes a check readable: without it they reached the spot and
  carried straight on, and the player couldn't tell they had come to look.
- **Only a holder who lost the fight and arrived without a step skips it** (`SearchingState.PlaysConfusedOnArrival`),
  logged: the holders round an empty pocket all played it with the one sent to where Ruby went down, on one frame, and
  hid the one moment meant to show someone checking her spot. The one sent there always plays it. Anyone else came to
  check something, even from a step away (a gun dropped beside them), and stands puzzled to show it. A crowd who heard
  one shot from inside the room no longer plays it on one frame, because each waits their own Reaction Time before the
  search starts.
- **When the walk in fails** (no path, another floor, or no ground near the source, which warn; Search Travel Limit,
  which is logged), they still play the Confused beat where they stopped, so the player sees them come to look. Then a
  short look looks from there. A room search they stopped **inside** the area clears from there. One they stopped
  **outside** it looks about for Search Minimum Time and stands down, **claiming nothing**, so every point past what
  stopped them stays for whoever can get there, instead of each being walked at, deferred and dropped with a warning.
  A stall short of the circle isn't a failure until Search Travel Limit runs out: they keep trying, logged once per walk.
  Nobody is taken off anything for failing to arrive: there is nothing to be taken off.

## What a room search covers

- **One spot, one patch, no growth** (`SearchArea`). A spot in a room holding no rooms (`Intel.LeafRoomAt`) searches that
  room **whole**, out to its walls. Anywhere else (a corridor, a floor-sized room's open floor) it searches the ground
  within Search Area Radius of the spot. Either way the flood **stops at every doorway** of a room holding no rooms:
  walking through each sent a corridor's searcher through every office along it. A room a wall splits in two is
  searched in the part the spot is in, since the flood never crosses a wall.
- **Side rooms with a near doorway join.** A room whose doorway the flood met within Search Area Radius of the spot is
  searched whole as well, flooded from that doorway and stopping at its own far doorways (no chains). Someone lost
  by the cell doors may have ducked into a cell, and a searcher who walked the whole Cell Walk and gestured "all clear"
  with Ruby one doorway away looked blind. The flood only asks about cells a walker can step to, so a refused cell in
  another room is a doorway: no doorway data on `Room` is needed. Side rooms come after the spot's own in
  `SearchArea.Rooms`, and `SearchCoverage` finishes the room a searcher is in before they leave it, as it does for any
  room.
- **The area is the ground the flood reached**, not the room or circle it was cut from. `SearchArea.Contains` asks for the
  room or circle and also for the point's nearest open cell (as a walker standing there would snap) to be one the flood
  reached. A corridor running beside the spot's, behind a wall but within the circle, or the other half of a split
  room, is somewhere else: a spot there starts its own record, and an incident there isn't "inside" a searcher's area.
- The area floods **once**, when the record is made, never per step or per searcher (`PathGrid.CollectGround`, with the
  test passed in, so Pathing knows nothing of rooms). Its points are about a metre apart; a small room whose ground
  misses that lattice keeps where the flood started, so someone has to see into it.
- A spot on no grid, or with no open ground round it, gives an area with no ground: the coverage warns, and its searchers
  look about for Search Minimum Time and stand down.
- `RoomIndex`'s load-time warning about a room holding no rooms that covers more than half its floor is the guard against
  a "room" search that is really the whole floor.
- With `Intel` selected in Play, each live search's room is outlined (or its circle drawn faintly), its unseen points are
  dots, and a label gives how many search it.

## Sharing by place

- **The record** (`RoomSearch`, kept by `RoomSearches` on `Intel`): an area, its `SearchCoverage`, and who is using it. A
  searcher whose spot lies inside a live record's area (`SearchArea.Contains`, ground its flood reached) uses that record; otherwise their spot
  starts a new one. It is dropped when its last user leaves, so someone who comes 30 s later searches the room afresh,
  which is what a person would do.
- **It shares only what has been seen.** It holds no steps, no clock and no lead, never moves anyone, and nobody joins
  anyone else's search through it. Two enemies who heard one shot clear one office between them, each heading for points
  the other hasn't claimed.

## Clearing

- **Roam** (`SearchingState.Roam`, `SearchCoverage`). Each claims the unseen point nearest them **by their walk** (one
  flood from them per pick, out to three times the area's span plus 5 m; a point farther by the crow than the best walk
  so far isn't read). By the crow, a point through a wall won and they walked round the wall to it past the one beside
  them. They creep there at Search Creep Factor of Search Speed with body and view swinging Walk Sweep Angle across their
  way (`EnemyMovement.SweepTo`) instead of stopping to turn, and move on as soon as it is seen, so they walk only far
  enough to see round the crate.
- **A point is cleared** when anyone on the record has it in view with a clear line, the same test as for Ruby, so a
  cleared point is a place she couldn't have stood unseen. The view includes the close circle: cone-only had searchers
  stop and turn to clear spots a step away.
- **A room is finished before they leave it:** while the room of their last claim (or the one they stand in) still has a
  point nobody else is heading near, only its points are ranked. Nearest alone walked them out mid-room, since from near
  the door the corridor's points won while the room's far corners waited.
- **A point their walk doesn't reach still ranks**, after every reached one and by the crow, with a log line, so one
  nobody can reach is still claimed and its walk drops it, rather than holding the search open for good.
- **A point nobody can clear is dropped with a warning** naming the point and why (`SearchCoverage.Drop`): no path, Search
  Travel Limit, or arriving and still not seeing it (a stalled walk gets one direct look first). **A blocked walk only
  defers its point** (`SearchCoverage.Defer`): a crate being pushed or another searcher in the way says nothing about the
  point, so its claim is released and less-blocked points come first; one blocked three times in all, by anyone, is
  dropped with a warning. Counting a block as unclearable once dropped a whole 201-point search because a pushed crate
  stood in a lone searcher's way. Every walk clears, defers or drops one point, so a search can't be held open for good.
- **Re-checking:** with nothing free to clear before their minimum is up, they walk to a random spot of the area's ground
  at least a quarter of its span away (the farthest of a few draws, away from others' claims) and sweep it
  (`SearchCoverage.TryClaimRecheck`), so one who saw an open room at a glance still walks and sweeps for the minimum. With
  no such spot they look about where they stand.

## The per-searcher end

- **Each searcher ends their own search** (`RoomSearch.IsDoneFor`) when nothing in the record is unseen (or it had no
  ground) **and** Search Minimum Time has passed since they themselves arrived, or started where they stood
  (`RoomSearch.StartClock`). A late arrival still gets their own look, re-checking ground the other already saw, and
  searchers who arrived at different times leave at different times. There is **no time cap** (user: the max time must
  not break the search before it completes). A re-check or a look in progress stops at once.
- Then they gesture all clear (the Stand Down beat, Stand Down Time) and the table sends them to Patrol (aggressive if
  wary) or Idle. A searcher's distraction count ends with the search (`SearchingState.Exit` clears it): a count left over
  made the next, unrelated search aggro on its first or second disturbance.
- *Open:* searchers who arrived on the same frame still end on the same frame. A staggered end was proposed after the
  2026-12-16 play-test and set aside for now.

## Something new mid-search

- **Their own count takes it first**, whatever it is (`EnemyReactions.CountDistraction`, see **Distraction**). At the
  threshold they go after Ruby and nothing else happens.
- **A serious thing moves their search there, whatever its priority** (`EnemyReactions.IsSerious`): a gunshot or a
  killing (`Incident.Mobilises`), anything seen flying that leads back to a throw, crate or body (`Incident.SeenThrown`),
  an enemy seen flying even when nothing shows where from, or a body new to them. Priority alone let a
  gunshot pass as a distraction, and a searcher about to finish walked off from it. They search there afresh, walking,
  with a Confused beat on arrival. Two exceptions:
  - **Inside the area they already search,** a gunshot makes the record look again (`RoomSearch.TryLookAgain`: every
    point unseen again, at most once per Distraction Gap per record, so a burst is one look again) and restarts their own
    minimum if it is running; others on the record keep their own minimum and simply find the points unseen again.
    Anything else serious there only turns them: they are already searching that room.
  - **Within Distraction Gap of their last serious move** it only turns them, so a firefight's shots don't yank them back
    and forth.
- **The thud of a throw they saw** only turns them (`EnemyMemory.IsFollowingThrow`, for Origin Lifetime after they set
  off): they are searching where it came from, and a crate's thud outranks the sight of it, so the sound drew them off to
  where it landed. A thud of a throw they only heard is checked where it landed, as ever.
- **Anything else at a strictly higher priority** moves their search there. An equal or lower one never does, which is
  what stops flicker. A search from Aggro has priority 6 (`BehaviourMap.FromAggroPriority`, above every map row), so
  only a serious thing moves a lost-fight searcher.
- **Anything else** turns them (`SearchingState.Distract`: the Notice beat for Distraction Time), and the search waits
  behind the beat, then carries on where it was. Nobody is sent to check anything for anyone else.

## After a lost fight

- `AggroState.Exit` asks for a search marked `AfterLostFight`, with the vanish point, their guess where she went
  (`EnemyAwareness.TryGetGuess`) and the onward heading (`AggroState.OnwardHeading`).
- **The area is built at the guess**, by the same rule as any spot: after a hunt they have run on toward it, and
  searching the vanish point's room would turn them round. **The vanish point is used instead, with a line saying why,**
  when there is no guess beyond it, when the guess is on no grid or another floor (these warn), or when it has no ground
  round it they can reach. A guess they can't reach is first moved to the nearest ground they can, logged.
- **They start where they stand when they are inside that area** (`_startHere`), and their first claim is the nearest
  unseen point **onward** of them (`SearchCoverage.LiesOnward`, a half-plane through them along the onward heading; with
  none onward, the nearest anywhere, logged). After a hunt they had just run to a way out, and turning round to walk back
  to the vanish point read as robotic (fight #7). "Away from where she vanished" alone pointed back the way they came
  whenever they stopped Search Reach short of her spot. Outside the area they walk in, logged. Either way there is no
  Notice beat, and no Confused beat for one who starts where they stand: they never arrived anywhere.

## The hold's hand-over

- When a hold's pocket is found empty, **someone always walks to where she went down** (`FightBoard.LeadForEmptyPocket`,
  `Fight.EmptyPocketLead`). The hold used to end "found empty" as soon as the holders' eyes together had seen the whole
  pocket, often before anyone reached her spot, and everyone searched at once with nobody visibly checking it.
- The lead is the current checker, when they are still a holder in Aggro whose check hasn't failed; else the board picks
  one the way it picks a checker (`TryPickChecker`: the shortest walk), logged. **No one can be picked** (nobody can
  reach the spot, everyone barred or still pausing) warns, and everyone searches from where they stand.
- **A lead knocked out before setting off is replaced** (`FightBoard.HandOnEmptyPocketLead`, the rule
  `HoldRules.HandsOnEmptyPocketLead`). Each holder leaves on their own pause, and those who have gone were told someone
  else goes, so a lead grabbed, downed, killed or destroyed while still pausing would have left nobody to walk there.
  When the fight drops them (`Prune`), the next nearest still holding it goes instead, logged; with none left it warns.
  A lead who left to search keeps the walk, and is never replaced for what happens to them after.
- The lead's request is a lost fight's in every way but one: it is marked `ChecksSpot`, so they walk all the way to the
  check spot (`EnemyHold.TryGetCheckSpot`, else the pocket's spot) and play the Confused beat there, even standing on it
  already. The spot is read before `Hold.Reset()` in `AggroState.Exit` and travels in the request, since the reset clears
  it. The others search the pocket's area from where they stand, as after any lost fight, so they clear round the lead
  while the lead stands puzzled.
- **The lead's walk failing** goes by **When the walk in fails**: nobody takes over, because a second enemy setting off
  late toward the spot would read as a new event.

## Bodies, guns and what a search knows

- **A search reads only what the enemy knows themselves.** A body they haven't seen themselves (`EnemyMemory.KnowsBody`)
  is a room search for them, whoever else has seen it; their own memory stops them searching the same body twice
  (`EnemySenses.ScanCorpses`). Loose guns go the same way (`KnowsGun`, `RememberGun`). The squad's shared books of bodies
  and guns are gone with the jobs: they turned a body the squad knew into a glance for everyone else.
- The attack test reads their own memory only (above). Being "told" of Ruby went with the jobs: knowing she's about is
  having seen her (`HasSeenRed`) or holding their own news of her, which includes call-outs heard within Speech Range in
  a fight. Fights keep the pool.
- **A rack isn't a find:** a gun lying where the room's behaviour map ignores loose guns (an armory) is skipped before it
  is remembered (`EnemySenses.ScanLooseGuns`), so it still counts once Ruby whips it out into a corridor. Since each enemy
  keeps their own memory, a room whose map doesn't ignore its stocked guns sends every armed enemy who walks past it to
  search it, once each.

## Distraction

- **What a disturbance does mid-search** is under **Something new mid-search**. This is the count behind it.
- **Each enemy counts their own** (`EnemyMemory.NoteDistraction`). One within Distraction Gap (2 s) of the last
  disturbance of any kind is the same (a tumbling thrown body thuds about ten times, and a firefight is a run of shots),
  and it counts only when it is also that far from the last counted one. Each is forgotten after Distraction Memory
  (12 s). Counts are never shared: two who hear one thud are at one each.
- **What counts is whether Ruby is doing something, not its priority** (`Incident.SaysNothingOfRed`): a low thud during a
  body search counts; a body or gun lying there doesn't, nor a squadmate's shot; they turn to look either way.
- **One throw counts once** (`Incident.ThrowId`, `EnemyMemory.HasCountedThrow`; spec
  `docs/superpowers/specs/2026-12-11-count-a-throw-once-design.md`). Each hold on the chain is a throw
  (`Disturbance.NewThrow`, taken at the grab, carried by every stamp of the host while held), and the whip's crack, the
  sight of the host on the chain, its thuds, the sight of it flying, a killing it does and anything it knocks into share
  its id, so each enemy counts it the first time they sense it and never again, past Distraction Gap and across senses;
  the log says "the same throw". A new hold is a new throw, even of the same corpse. The list outlasts the count's
  clearing, so the throw that provoked them can't count again. A thrown body slower than Notice Speed is lying there and
  doesn't count (`EnemySenses.Consider`). One throw provoked an enemy on its own before this: two thuds more than
  Distraction Gap apart, then its corpse at 0 m/s (play-test 2026-12-11).
- **A serious thing counts too**, before it moves their search.
- Idle and patrolling enemies aren't distractible: they go and look.

## The provoked enemy

- The count portrays enemies provoked by Ruby throwing things at them, who get fed up and go after her. At Distraction
  Threshold (3) the count clears, they are taught where **she is at that moment**, once, as a Heard fact (not where the
  last thing landed), and `Alert()` into Aggro. Only they react.
- **They see her only with their own eyes** until she is in their view cone with a clear line
  (`EnemyController.ProvokedUnseen`, set by `GoAfterRed` before `Alert`; see **Aggro** in `enemy-ai.md`): they run at
  what they were told without giving up on the way, learn no Seen fact, don't call her out, track her, fire or take a
  firing spot. So a provoked enemy who hasn't looked at her can be slipped past from behind and can't spread her position
  on hearsay. The first time she is in their view they have seen her and every normal rule follows, the call-out that
  brings the others included. Everyone else in Aggro keeps all-round sight.

## Invariants

- **A room-search record never moves anyone;** each searcher's own `SearchingState` walks and looks. The record only
  shares what has been seen, and goes with its last user.
- **One record per searcher at a time:** `RoomSearches.Join` takes them off any record they were on before it puts them
  on another, and `SearchingState.Exit` and `Begin` leave it.
- **Short looks never touch a record.**
- **Every walk clears, defers or drops one point,** and a point is deferred at most three times, so no search is held
  open for good.
- **Floors are independent:** an area never spans floors, a point on another floor is never in it, and a search on no
  grid warns.
