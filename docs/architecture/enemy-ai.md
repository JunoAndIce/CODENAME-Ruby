# Enemy AI

Split out of `CLAUDE.md` to keep the per-prompt context small. Read it before changing this system, and keep it current when you do. Searching, group jobs and distraction are in `enemy-searching-and-jobs.md`; bullets here that say "see **Group jobs**", "**Searching**" or "**Distraction**" point there.

#### The state machine

Moved here from `CLAUDE.md` (2026-11-24), which keeps the rules in short.

[StateMachine.cs](../../Assets/Scripts/Core/StateMachine/StateMachine.cs) is generic; the enemy runs on it.
It keys states **by `Type`**, so there is exactly one instance per state class per machine — state
objects are constructed once in `Awake` and reused, never allocated per transition. Handing it a second
instance of a class it already has throws, rather than quietly using the first.

Two ways in:

- **Declared transitions.** The whole enemy graph is built in one place —
  `EnemyController.BuildTransitions()` — as `At(from, to, when, why)` / `Any(to, when, why)` rows,
  where `when` is a `Func<bool>` polled each `Tick` and `why` says what the row means ("sees Ruby").
  **States never name other
  states.** A state exposes a bool (`AggroState.LostPlayer`, `SearchingState.Finished`) and the
  table reads it. **The table's order is its priority:** the machine keeps transitions in lists, tries
  the any-state ones first (`Any(Dead, ...)`, skipped while already in their target so they can't hold
  that state's own rows back), then the current state's in the order they were added, and the first
  whose condition holds wins. So a row's place in `BuildTransitions` is a rule: the
  Aggro rows are listed before the Rearm ones so an unarmed enemy who sees Ruby takes Aggro first
  (which hands on to Rearm). Move a row and you change who wins. The machine transitions first and
  ticks the state after, inside `Update`.
- **External `SetState`.** Things done *to* an actor can't be polled for, so they bypass the table:
  `EnemyController.Alert(why)` (damaged, or told by word of mouth), `BeginSearch(request, why)` (starts a search
  from Idle or Patrol: reached through `Investigate` and `FollowJob`, see [enemy-searching-and-jobs.md](enemy-searching-and-jobs.md)),
  the chain's `IGrabbable.Grabbed()` and `Released(thrown)` (thrown or flung from a spin it flies on, dropped it
  crumples), `KnockDown()` (a hit at Knockdown Speed). These guard on current state
  themselves. `SetState` itself stays on `EnemyController`: the decisions behind it live in
  `EnemyReactions`, which asks the controller to move them.

`StateMachine.Changed` reports every change, the table's and `SetState`'s alike, as (from, to) between
the old state's Exit and the new one's Enter. It is for state the owner keeps across several states,
which no one Exit can clear because Exit doesn't know where it goes: `EnemyController` uses it to drop
`ProvokedUnseen` on any way out of the hunt (see the Aggro section below). An Exit or a `Changed` handler
that calls `SetState` throws: its change would run inside this one, entering the new state from one
already left.

**Every change carries its reason.** A row's `why`, or the one `SetState` was given, is in
`StateMachine.Reason` before `Changed` is raised, and `EnemyController.OnStateChanged` logs each change
as `Enemy (2): Patrol → Aggro: sees Ruby` through `DebugLog.Info`, so a change nobody expected can be
traced to the one decision that made it.

AI states (Idle/Patrol/Searching/Aggro/Rearm) are told apart from **overrides** (Grabbed/Ragdoll/Dead)
that are imposed externally by `EnemyStateBase.IsOverride`, and every "can they act?" test reads
`EnemyController.IsOverridden`, not a repeated `is GrabbedState or RagdollState or DeadState`.
`KnockDown` keeps its own set, which differs (it lets a getting-up Ragdoll be floored again). The enemy
plan, with progress, lives in `docs/specs/2026-09-29-enemy-states-v2.md`.

#### State marks

`EnemyController` reads `EnemyStateBase.Mark` from the current state each frame and shows it above the enemy with
`StateMark`. Aggro and Rearm show a red `!`; Searching shows a yellow `?`; Idle, Patrol and overrides show none.
In a hold the `!` changes colour so she can read their intent (the user, 2026-12-14; `EnemyController.MarkColour`):
green over everyone holding the pocket (`EnemyCover.HoldsPocket`), blue over the pair who will come for it (the
pinch's Flankers, the double peek's Charger and Coverer).
The mark is a collider-free code-built `TextMesh`, independent of the body rotation, so it remains readable from above
and cannot interfere with sight or bullets. Its font or shader setup reports one error if unavailable.

#### Enemy AI

- **Who owns what.** `EnemyController` is the one MonoBehaviour per enemy: it holds every serialized
  tuning field, the state machine, and the plain classes that do the deciding, each built in
  `Awake`: `EnemyMemory` (what they know), and, handed the controller to read, `EnemySenses` (hearing
  and scans), `EnemyVision` (the view and the line to a point) and `EnemyReactions` (what they do
  about what they sense), and the parts that carry the rest of the controller's old work:
  `EnemyMovement` (their walking, turning and facing, and the walks the states ask for),
  `EnemyAwareness` (what they take in each frame: sight of Ruby, what they learn and say, and the
  newest thing they know), `EnemyBodyState` (their record of the chain, and the gun and corpse handling
  that goes with it), `EnemyBeat` (the beat they roll through between states, see **Beats**) and `EnemyGizmos` (what they draw in the Scene view, a static class the
  controller's two gizmo messages forward to). `Intel` is the scene's one hub and owns
  `KnowledgePool` (the shared picture), `JobBoard` (group jobs, with the `FloorReach` calling uses)
  and the `FloorReach`es that speech and sound use. The plain classes read the controller's tuning
  on every call, so retuning in the Inspector during Play still works, and **no serialized field
  moves into them**: the scene holds route overrides and per-enemy tuning on `EnemyController` and
  `Intel`, and `FormerlySerializedAs` can't carry a value to another component. A new decision goes
  in the class that owns its subject, not back in the controller.
- **Order.** `Intel` runs at execution order -20, before the enemies (0): it advances every job's
  clock and publishes the pool first, so every member reads a job's new step on the same frame.
  Then each enemy's `Update` runs the machine (transitions, then the state's `Tick`) and
  `EnemyAwareness.Update`; their `FixedUpdate` runs the state's `FixedTick`, then, alive and not overridden, `EnemyBeat.FixedTick` (after the
  state, which waits while a beat runs, so the beat has the last word on facing and feet) and `EnemySenses.Scan`.
  Sounds arrive from the bus whenever a weapon or impact emits them, in any phase.
- **Sight** (`EnemyVision.CanSeePlayer`): a ray from eye height to
  the player. **Anything solid blocks it except characters** (any body under the player or an enemy, so Ruby's own ragdoll bones
  never hide her) **and colliders marked `SeeThrough`** (windows: solid to bodies, bullets and the grid, clear to the eye). Unlike paths, sight is
  checked fresh every frame, so a crate or table can hide the player, while a prop lower than the eye
  line can't. Cached once per frame.
- **Detection**: idle, patrolling or searching, with Ruby in their view **and** in sight → Aggro
  (`EnemyVision.InView`, then `CanSeePlayer`). Their view is a cone (View Angle, 135° on the
  officer prefab) out to View Range (12.5 m) in front of them, plus a Close Radius circle (3 m)
  all round so she can't stand right behind them; with no horizontal facing there's no cone, only
  the circle. **The close circle is for Ruby alone** (`EnemyVision.InView`): everything else they
  notice by sight uses the cone only (`InCone`, see **Senses**), but for a fast body inside the small Motion Radius. An officer's root never pitches in play (its rotation is frozen and only ever turned
  about Y), so this only covers one placed pitched in the scene. Idle officers aggro on sight like
  the rest; an unarmed one also goes for a free gun in reach. **Fighting sight** (`EnemyVision.FightSees`, the user's
  ruling 2026-11-26: "remove enemies' infinite vision") is a clear line within View Range, and her in view (cone or close
  circle) or tracked: while they have had her within the glimpse grace (0.25 s) they keep her all round, so a fight
  doesn't drop her when they turn to walk to a firing spot, but once lost she must be spotted in view again. It used to
  be any clear line at any distance, all round: one across the floor tracked her through a doorway 30 m off, and one
  with their back to her saw her step out behind them. Damage and getting up from a ragdoll (thrown or dropped) enter Aggro from
  any AI state. Short of seeing her, only two things send them to Aggro from a sense: seeing the
  chain drag or throw an enemy (see **Senses**), and a searcher provoked to their limit
  (`EnemyReactions.GoAfterRed`, see **Distraction**), who goes blind to her until she is in their view.
  A grabbed enemy standing still, a knockdown, a death, a job mate lost: they search, and go to Aggro
  only if Ruby then comes into view.
- **Aggro** hunts Ruby. Built to `docs/specs/2026-11-18-enemy-path-tracking.md`. **In sight**, unarmed,
  they chase her along the shared chase field; armed (a `GunHolder` with a `Gun`), they walk to a firing spot of
  their own (see **Fights**), and with no spot keep the gun's band: they close in to Min Distance, hold in the
  metre above it, and back away facing her inside it (`GridNavigator.TryFindSpotAway`, `EnemyMovement.StepAway`),
  standing their ground when cornered. They fire alongside all of that, whenever she's in sight, in range and on
  her feet (`AggroState.Firing`); firing is not a state. They only aim within range: beyond it they run with the
  gun down. All of that runs at Chase Speed, in sight and in the glimpse grace.
  **They plant their feet to fire** (`AggroState.Planted`, the bullet-hell rule in CLAUDE.md): every shot waits until
  they have stood still for Plant Time, counted from the movement's intended speed after each step. A shot that comes
  due on the move (in sight, gun ready by `Gun.Ready`: cooldown, rounds, no reload) stops them, gun up and facing her,
  until they are planted, and then the band and the spot take over again. So a chasing officer runs, stops, fires and
  runs on, and the stop is the tell the player reads. One already standing (holding the band, on their spot) fires
  at once, and the draw counts as standing. Holding a pocket, EnemyCover owns their feet, so nothing stops them there:
  they fire, at her or suppressing, once they have stood Plant Time. Plant Time 0 fires on the move, and the officer prefab sets 0, so the stop is a lever kept for tuning rather than how officers play now. **Contact is seeing her** by fighting sight (`EnemyVision.InContactWithPlayer`,
  above); there is no separate give-up radius. One used to make two rules of one idea: sight past it still taught them
  where she was but counted as no contact. View Range is the one limit now, and both contact and tracking use it. The
  "lost sight" log names why: blocked, too far, out of view, out of their cone while holding the place she hid, or
  provoked and not yet seen her (`EnemyVision.FightLoss`, which asks every gate `CanTrackPlayer` does).
  **Out of sight they know her path, never her position.** Each Seen fact carries her heading
  (`RubyFact.Velocity`, averaged over her last half second in view, `EnemyAwareness.SampleVelocity`), and nothing is
  learned while she is out of sight. Sight Follow Through, which handed them her live position for a while, is
  gone: it was psychic, and Aggro Time ended the hunt under it anyway.
  - **The glimpse grace** (`EnemyAwareness.GlimpseGrace`, 0.25 s, a constant; user's choice). Sight is one ray a
    frame and flickers at a crate's edge, so she counts as gone only after a quarter second without it
    (`InGlimpseGrace`). Meanwhile an armed enemy keeps their firing spot and its claim and faces
    `LastSeenPosition`; with no spot they hold facing it, or keep walking to it when they were closing in. They
    keep the gun up on that point (`AggroState.Aiming` and `AimPoint`, which the stance and the arm read) but
    don't fire, and don't back away; only a failed walk picks a new spot, since a scheduled pick filters by the
    chase field, which floods from her live cell. Sight back within the grace is the same sighting: it calls
    nothing out (a flicker used to call her out past Speak Interval, handing every hunter a new fact and flood),
    and her heading samples carry across it. Without it each flicker dropped the spot, flooded a guess, turned them to it
    and re-picked a spot when she showed.
  - **The vanish call-out.** When the grace runs out in a fight they say the last fact they saw, heading and all,
    once (`EnemyAwareness.CallOutVanish`, through `Intel.Say`). Call-outs otherwise come only while seeing her, so
    mates would hunt a fact up to a Speak Interval older, and a first-sight call-out has no heading.
  - **The guess** (`EnemyAwareness.TryGetGuess`): one flood from the newest fact's position out to Guess Distance
    (8 m of path, on the enemy), through a `FloorReach`, and **the first reached cell along her heading that nobody in
    the fight can see** (`HuntPlan.TryPickAlongHeading`, with `HidingPocket.SightTest` over the fight's eyes from
    `HidingPocket.CollectEyes`, the pocket's own rule for who sees: a clear line all round at her root's height; fighting
    alone, their own eyes). Candidates are the cells ahead of her within the band the old score counted as ahead (along
    less half the sideways stray above zero), tested nearest along first, so the rays stop at the first hidden one: right
    behind the crate she ducked behind, or just through the doorway she ran at. Ground in their sight is where she can't
    be. The old rule, the furthest cell along her heading, sent hunters past the crate to stand at the wall beyond it
    and sweep side to side (play-test 2026-12-09: a 4 m/s walk guessed 10 m on). **Everything ahead in sight** means she
    got past the flood's reach, so the guess is then that furthest cell, with a log line saying so; no eyes at all is
    logged the same way. The plan's heading route is the same pick (`FightBoard.PlanEyes`), so the two can't disagree.
    Cached against the fact: collecting a flood walks the whole grid, so it runs once per new fact, never per frame.
    No heading (under 0.5 m/s, or a sound), no grid, or nothing reachable ahead guesses the fact's own spot, each
    logged. Guess Distance is a field and not her speed times the timer: she runs 15 m/s, which put the guess 60 m
    off. Selected in Play, an enemy draws the vanish point, her heading and the guess.
  - **Covering the ways out** (`HuntPlan`, `HuntAssigner`, `FightBoard.PlanHunt`; spec
    `docs/specs/2026-11-20-covering-the-ways-out.md`). Everyone told the same thing used to walk to the same guess,
    so a floor's worth of officers piled onto one spot and circled it, and when she turned the guess was somewhere
    she never went. Now the fight splits them up. A member on no walkable floor (`PathGrid.At` null: up on a tall prop
    they were thrown onto) is left out of the plan, with a warning once per fight, and frees any slot: measured as merely
    far, one kept the way she was running while the two who could walk took side doors (2026-11-26 play-test):
    - **The plan.** From the newest fact any member hunting out of sight holds (`AggroState.HuntingOutOfSight`;
      those in sight learn every frame, so only hunters' facts are read; a member holding the fight's pocket hunts
      nothing and is left out, see **The crate fight**), `HuntPlan.TryBuild` floods once from the
      vanish point V out to Guess Distance. Its **rim** is reached ground within 1.5 m of the flood's edge with
      walkable ground beyond it the flood didn't reach: where a path carries on out of the area. A room's far corner
      as far along a path leads nowhere, so isn't rim. The rim is joined cell to cell into openings (a doorway, a
      corridor end, an open room's arc). Route 0 is the guess itself (the same scoring,
      `HuntPlan.TryPickAlongHeading`), then **every opening gets a route at its middle** before any gets a second,
      ranked along her heading (with none, widest first), then wide openings are cut into directions 3 m apart,
      up to six routes. Ranked point by point, the open ground ahead took all six and a room's other door got none.
      **Ground the fight sees is no way out** (`HuntPlan.KeepUnwatched`, the user's pick, 2026-12-14): before the rim
      is read, the reached ground is walked out from V cell to cell and stops at every cell a member saw **as she went**:
      from where their eye was when they lost her (`EnemyVision.LostSightEye`, noted by `AggroState`), only members who
      lost her within 0.5 s of the fact, in their view as they faced then (`EnemyVision.SawFromLostSight`: the close
      circle all round, or the cone out to View Range). Judged all round, ground behind them counted too, and the cut
      took a median 61% and up to 97% of the reached ground, so a fifth of hunts read as a dead end behind a crate and
      everyone spread through its shadow (play-test 2026-12-14). Judged from where they stood when the plan was
      made, the chasers had run up to the corner by then and the cut took nearly everything, leaving one way out on V
      that the nearest hunter reached and gave up at (play-test 2026-12-14). Ground within 1.5 m of V is always kept; what lies past a watched
      cell is dropped (logged), and a watched cell never counts as open ground beyond the rim. She'd have been seen going
      that way. Without it the flood ran out of a walled-off office back through the doorway the chasers watched, the
      ways out were the hall's exits behind them, and nobody went in (play-test 2026-12-14, Office 5). Not for a converge
      plan, whose ways in run to where a mate sees her.
      No rim at all is a **dead end**: it logs, and everyone spreads through the reached ground. A re-plan keeps the
      last plan's ways out that still have rim within a route's width first, so a call-out that creeps V doesn't
      swap which openings are covered.
    - **Who goes where** (`HuntAssigner.AssignAll`, on each new plan). One flood per route measures every hunter's
      walk to it, all read before anything is assigned. Holders whose old spot lies within a route's width of a new
      route keep it, closest pairs first. Then each route in rank order takes the nearest hunter left, then a second
      each, standing Spot Spacing to one side of the first and clear of every slot and other route's spot; with no
      such spot the route takes no second (two is a most, not a must), and a second keeps the side they stood on.
      A route still empty once no free hunter can walk to it within the 30 m bound takes the nearest by straight line,
      with a log line, before anyone spreads: left empty, hunters coming from one side all spread on that side and
      nobody covered the far exit. The rest spread over the plan's reached ground (thinned to about 1 m), each on the
      spot nearest them Spot Spacing from every slot. A hunter beyond every route's bound takes what's left last, with
      a log line. One late to the plan (lost sight after it, or just told its fact) gets the best of what's left from
      one flood of their own (`AssignOne`). Slots live on the `Fight` and go when their holder stops hunting or leaves.
    - **News that hasn't reached everyone.** A holder who hasn't heard a re-plan's fact (beyond Speech Range, waiting
      for the pool) keeps a nearby route of the new plan through the steady pass, or else the slot they hold, held
      over (`Fight.HoldOver`) until they hear it; releasing them sent them back to the one shared guess at every
      call-out. One who has just lost her (`EnemyAwareness.VanishPending`) isn't planned from until their vanish
      call-out, later the same frame (Intel runs first): planned at once, the fact was theirs alone and every mate's
      slot was released. A fact no plan could be made from is remembered on the fight (`NotePlanFailed`) and not
      retried until news changes, or it flooded and logged every frame.
    - **Hunting** (`AggroState.HuntGuess`): past the grace, a hunter with a slot walks to it at Hunt Speed (Chase
      Speed times Hunt Speed Factor, below 1: the full rush is for when they see her, so an unseen Ruby has time to
      slip away; a provoked enemy runs at what they were told at Chase Speed) and,
      within Search Reach, looks round it (`EnemyMovement.LookAround`, looped, so a hunt a mate keeps going doesn't
      leave them frozen) centred **outward**, from V to their spot, down the route rather than back at the middle.
      **While a mate has her** in contact they face her instead (`AggroState.FaceHerFromSlot`, the user's pick 2A
      after the crate fight's second play-test): at their slot, they turn at Turn Speed toward where she is now, read
      from the mate's live sight (a fight mate's contact is shared, as it keeps the whole fight going), and hold their
      gun on her within range, never firing, since they can't see her themselves. Going by the call-outs and the pool
      instead, the turn stepped about once a second. Swept outward, the guns round a crate pointed away from it while
      a mate fought her behind it, and the sway read as idling. They keep their slot and nobody moves for it (getting a
      line on her is step 3's cover). Once nobody has her they turn back to the way out at Turn Speed and sweep it
      from the start. Each is logged once per slot reached: "look outward round" only when it really is the outward
      look. Walking to the slot is unchanged. **Converge** (`HuntPlan.Converge`, `AggroState.Converge`; the user's pick B,
      2026-11-26, spec `2026-11-26-converge.md`) replaces this whenever the plan is made from news of where she is now:
      the newest fact is Heard (always her own position at that moment: her gunshot or whip, a grab seen, a provoked
      officer told) or a fight mate has her in contact (`FightBoard.PlanHunt`, which also rebuilds the plan when only
      the mode changes). The same flood and routes are then ways **in**: each hunter sets off at once (the user,
      2026-12-08: the reaction pause it began with went) at Chase Speed to their way in and on to her spot, so they
      come at her from several sides, nobody waiting for a mate. One nearer her than their way in, or who can't reach
      it, goes straight for her; reaching her spot without seeing her ends the hunt as reaching any place does (below),
      and unable to reach it they look round and Lose Sight Time runs as for any hunt. The converge is kept across the plan's rebuilds at each call-out and ends at the first step that isn't
      one (seeing her, a hold, a hunt plan again), so the next starts over. With a mate in contact the
      plan is always a converge now, so `FaceHerFromSlot` (2A) no longer comes into play. Without a slot (they haven't heard the plan's fact, or fight alone on no grid) they hunt their own guess as
      before, logged once per fact. A slot or guess that moves more than half a metre sends them on. One whose walk
      reports Blocked (Stuck Time) looks round where they stand instead of pushing at a mate's back, and one with
      no way there does the same; both log. A walk floods only as far as it needs, so distance alone no longer fails
      one.
    - Selected, an enemy draws their slot and a ray down the route; with `Intel` selected each fight draws its plan
      (a cross at V, the ranked routes, a line from each hunter to their spot).
  - **One timer, Lose Sight Time** (4 s, on the enemy), replaces Aggro Time, Sight Follow Through and Unseen Hold
    Time. It counts from the last time anyone in the fight had her in contact, the grace included, and when it
    runs out `LostPlayer` sends them to search. Any glimpse, theirs or a mate's, starts it over. **It waits while
    they walk** to where they hunt her (their way out, or their guess; `AggroState.OnHuntWalk`, below), so each
    searches a Lose Sight Time after reaching their place, in their own time (the user's ruling, 2026-11-26: counted
    from the fight's last contact alone, every member ran out on one frame, the ones still walking included, and they
    turned to search as one, which read as inhuman). It waits while they
    hold the fight's pocket (see **The crate fight**): a pocket found empty sends its holders to search at once, and
    a hold that ends any other way (Hold Time, seen in the open, a new vanish that runs on or can't be held) hands
    them back to the hunt with this clock counting again from where it waited. Knowing nothing at
    all ends the hunt at once, with a log line.
  - **Reaching their place with nobody on her ends the hunt at once** (`AggroState._arrivedClear`; spec
    `docs/superpowers/specs/2026-12-11-search-onward-after-hunt-design.md`, the user, 2026-12-11). Arriving at their way
    out, their guess or her spot at the end of a converge, with nobody in the fight in contact with her, `LostPlayer`
    is true and they search on from where they stand (see **Joining from Aggro** in
    [enemy-searching-and-jobs.md](enemy-searching-and-jobs.md)). In fight #7 an officer stood turning on the spot for
    the whole Lose Sight Time, then walked back to the vanish point: robotic, though it worked as designed. Lose Sight
    Time now counts only where they stand still for another reason: a mate had her when they arrived (they face her
    from their slot, and the countdown runs once she is lost, so the fight's grace, call-out and pocket decision come
    first), their walk is Blocked or has no way, or Search Travel Limit ran out. The arrival also waits while the fight
    is still deciding (`FightStillDeciding`): anyone in it is in the glimpse grace or has a call-out to come, a sighting
    a member in Aggro knows of hasn't had its hold decided yet (`Fight.PocketDecidedFor`, the same sightings
    `DecidePocket` weighs, so each is decided in the end), or they have a hold to take up after their own reaction pause
    (`EnemyCover.HoldPending`). So an officer already at a guess a step away can't search before the fight decides
    whether to hold the crate she ducked behind, or while their mates settle into it. Read from the fight's state, not a
    frame count: a one-frame hold-over depended on which officer updated first (review, 2026-12-11). An arrival counts
    only while it is still for where the fight sends them (`ArrivalStillCurrent`): a way out re-dealt this frame isn't
    reached. Arrivals stay one officer at a time, so a fight still doesn't turn to search on one frame. There is no hold at a spot any more, so Known Spot Radius and the
    "stalled behind someone" rule went with it. One who never saw her in this fight (up from a throw, told by word
    of mouth) hunts what they were told and loses her after Lose Sight Time like anyone: Unseen Hold Time used to cut
    that short so a team that came to check didn't leave without them, and that special case went with the field.

  The search starts from where the hunt was leading, or where they stand when they knew nothing:
  `AggroState.Exit` requests it (see **Searching**), and only when `LostPlayer` is what's sending
  them there, since Exit also runs on the way to Rearm, Grabbed, Ragdoll and Dead. A spot with no way in starts
  the search from the ground they can reach nearest it (`TryGetNearestReachable`), because a Search member who
  can't reach their spot is taken off the job.
  In sight, the chase is a **hunt** (`GridNavigator`'s `getClose`): tight behind a crate, Ruby's cell can have no
  way in on the grid, and they walk to the ground they can reach nearest her, within 5 m, and warn once; no ground
  in reach still stops and says so.
  **A provoked enemy sees her only with their own eyes** (`EnemyController.ProvokedUnseen`; spec, "At their
  own limit they run at Ruby, and see her only with their own eyes"). `EnemyReactions.GoAfterRed` sets it
  before `Alert`, and only it: word of mouth, getting up and seeing the chain drag someone keep the
  fighting sight above. **A hit restores it** (user ruling): damage that doesn't floor them clears the flag in
  `EnemyController.HandleDamaged`, with a log line, and they fight as any damaged enemy does. While it is set the fighting sight doesn't apply: every sight read in Aggro is
  `EnemyVision.CanTrackPlayer` (and contact `InContactWithPlayer`), false for them, so they hunt the guess of what
  they were told (the Heard fact, or anything newer they learn), get no glimpse grace, hold no firing spot and don't
  fire, and `EnemyAwareness.SeesPlayer` counts only `DetectsPlayer`, so they learn no Seen fact and call nothing out.
  They don't give up on the way: their Lose Sight Time waits while the walk to the guess is under way
  (`AggroState.OnHuntWalk`, now the rule for every hunter, not only the provoked), and once there it counts.
  With no way there at all they count down where they stand, and after Search Travel Limit (20 s) of walking since
  anyone last had her, Lose Sight Time counts again, with a log line, so someone standing in their way can't keep
  them in Aggro for good. A fight mate's contact keeps them in as it does anyone. It clears
  the first time `DetectsPlayer` holds (`EnemyVision.StillProvokedUnseen`, which whoever asks first runs,
  so every reader agrees within a frame), and then every normal rule follows, the call-out that brings
  others included. It also clears when they leave the hunt by any route (a lost fight, a grab, a knockdown,
  death), caught in one place: the machine's `StateMachine.Changed` hook, which `EnemyController`
  handles. **Rearm keeps it:** an unarmed provoked enemy going for a gun hasn't seen her, and hands
  straight back to Aggro.
- **Beats** (`EnemyBeat`, a plain class the controller owns; spec `docs/specs/2026-11-20-smooth-transitions.md`).
  Officers roll into three moments instead of snapping between states: the **Draw** on first sight of Ruby,
  a **Notice** before checking something, and the **Stand Down** at a search's end. Losing her starts no beat:
  after a hunt or a hold they search at once (the user, 2026-12-08; the Lose beat that held the gun on her last
  spot for Lose Time went, though its `AnimBeat.Lose` slot is still in the animation set, unused). One runs at a
  time: a kind, a length tuned on the controller (Draw Time 0.5 s, Notice Time 0.6 s, Stand Down Time 1 s; a
  distraction's Notice runs
  Distraction Time), a point to turn toward at Turn Speed, and the feet. Every beat but the draw plants
  them; the draw lets the momentum they had run down inside it (`EnemyMovement.Coast`), so a walking officer
  doesn't freeze mid-stride. The state that starts a beat waits while it runs, and `EnemyBeat.FixedTick`
  runs after the state's in `FixedUpdate`, so it has the last word on facing and feet.
  - **Cancelled on every change of state** (`OnStateChanged`, before the new state's Enter), so a beat never
    outlives the state that started it, and the interrupts the user chose come from the table with no
    rule of the beat's own: a hit, grab, knockdown or death cuts any beat, and Ruby seen during a Notice
    or Stand Down cuts straight to Aggro. Nothing else does: a disturbance during a Stand Down is counted
    toward their limit but doesn't turn them (a log line says so). The controller keeps the state they came
    from (`PreviousState`).
  - **The draw is Ruby's window to act first** (the user's pick): for Draw Time Aggro doesn't fire or move
    them, while sight, Lose Sight Time and knowledge count on (`AggroState.Drawing`). Only from calm
    (`CameFromCalm`: Idle, Patrol, Searching; word of mouth and a hit from calm included), never back from
    Rearm or a fall or on a glimpse mid-fight. The Aggro-to-Rearm row waits for it, so an unarmed officer still
    flinches and turns before going for a gun. Draw Time 0 is no window: the beat ends on its first step.
- **Fights** (`FightBoard` and `Fight`, in `Enemies/`). Everyone in Aggro belongs to one fight per floor,
  all equal. `FightBoard` is a plain class `Intel` owns and ticks beside the job board, forwarding `Join`
  and `AnyInContact`; it never moves anyone. `AggroState.Enter` calls `Join`: they take the fight
  on their floor (`PathGrid.At`) that has the member nearest them, however far, or starts one. Rearm hands
  back through Aggro, so a re-join is a no-op. **Membership is polled, not hooked:** `Advance` drops a
  member who is destroyed, dead or in neither Aggro nor Rearm (so grabbed, downed and searching all drop
  them at once, and getting up rejoins them by the normal route). A fight nobody is in closes.
  `EnemyController.Fight` is set only by the board. On no grid they fight alone, with one warning.
  **Contact is shared:** `AggroState.LostPlayer` is false, and its timer starts over, while a
  fight mate has Ruby in contact, so a member behind a wall doesn't give up while another has her. Out of sight meanwhile they cover the ways out of
  where the newest fact puts her (see **Covering the ways out**), which the contact holder's call-outs keep moving; never her true position.
  A provoked member who hasn't laid eyes on her gives their mates no contact (see **Aggro**).
  **No squads:** a main squad of up to four that closed in, and a standby squad that held back behind it
  and moved up when a main member fell, were built and taken out (user, 2026-11-07). Firing spots spread
  everyone round her (standby, then, on a slightly wider ring), so the squads never showed on screen, and a
  standby member moving up had nowhere new to walk.
  **Firing spots** (`FiringSpots`, a static picker, with claims kept in the `Fight`). An armed member
  with Ruby in sight, or in the glimpse grace, walks to a spot of their own and holds there facing her, firing
  as before, so a fight spreads into a loose crossfire instead of closing along one line. The pick is
  round where they know she is (her true position in sight, where they last saw her in the grace; past that they hunt the guess
  and hold no spot): 16 angles on 3 rings across the gun's band (its Min Distance out to
  Range less a 1 m range margin). The rings, the outright rejections and the shared score terms are `SpotFrame`'s,
  the same ones cover uses (below); the caller hands in the target and the reach field. Round Ruby that is the
  floor's shared chase field (`FiringSpots.ChaseReach`: `FieldToward`, read with `TryGetDistance`: "ground they can
  reach", out to the field's own bound; it refreshes only when read as a route, so it is asked to with
  `FlowField.Refresh`). A candidate must be walkable and on that field, with them on it too, not within Spot
  Spacing (2 m, on `EnemyController`) of ground a mate has taken (`Fight.IsTakenNear`: a firing spot or a cover
  stand alike), and not reached by a straight line that cuts the gun's Min Distance circle round her. Of those the
  score favours a different angle from their fight mates' (the heaviest weight, which is what spreads them round
  her), near where they stand, the middle of the band, and not on a mate's line to her (a mate's place is their
  cover's Peek or their firing spot, else where they stand: `Fight.TryGetPlace`); the best few (a
  budget of 4) then get an eye-height ray, anything solid but characters blocking it, as sight does. Their
  current spot is kept unless a new one beats it by 0.4. They re-pick about once a second
  (staggered), and at once when their spot falls inside the gun's Min Distance or more than half a spacing past the band's far side, a walk to
  it is refused, or they are backed away from her on the way there (either spot is left
  alone for 3 s); never sooner than 0.25 s after the last pick. The cadence and the avoid are `PickCadence`, and their side
  of the spot (within 0.5 m counts as there, shoved 1 m off they walk back) is `HeldSpot`: EnemyCover uses the same two round
  a pocket, so a spot round Ruby and one round a pocket follow one set of rules. A blocked shot no longer re-picks: losing the shot is the glimpse grace, which holds the spot, and past it they hold none. While Ruby runs, her spot leaves their band often, so
  re-picks then come about every 0.25 s rather than every second: bounded, and each costs an A\* re-plan. Backing away inside Min Distance is as
  before, and cornered they stand and fight. With no spot they keep the band behaviour, with a log line
  once per fight. Claims go when they leave Aggro (`AggroState.Exit`), loses their gun or knows nothing of
  her, and the board's prune is the guarantee that a claim never outlives its member. Selected, they draw
  their spot and a line to it, and the band it was picked in round what it was picked round (Ruby, where they last
  saw her, or the pocket; the claim keeps that centre for the overlay): yellow rings at Min Distance and at Range less
  the margin, labelled, and a faint one half a spacing past, where a held spot stops being kept. With `Intel` selected in Play, each fight rings its members in red with a
  line joining them. **There are no fire lanes:** nothing stops them firing through a fight mate, though
  bullets don't hit enemies on their feet and spot scoring keeps them off each other's lines to her.
  Fire lanes (holding fire and stepping aside for a mate in the way) were built and taken out too: they
  drove spots into Ruby's Min Distance and enemies shuffled instead of fighting.
- **The crate fight** (`HidingPocket`, `EnemyCover`, `FightBoard.HoldPocket`; spec
  `docs/specs/2026-11-25-crate-fight.md`, "Her hiding place"). An officer who watched Ruby duck behind a crate a
  metre away used to treat it exactly like her running round a corner: gone after the glimpse grace, the ways out
  covered, a search after Lose Sight Time. A crate was a free escape. Now the fight **holds** the place she hid,
  and knows only that place, never her live position.
  - **Held, or too far.** Decided in `FightBoard.Advance` (Intel runs first, so the table's `LostPlayer` reads this
    frame's answer), before the hunt plan, once per sighting (`Fight.NotePocketDecided`), from **the newest sighting
    the fight shares**: the newest of the facts its members in Aggro hold, seen with their own eyes, told by a
    call-out or published by the pool, and the pool's published report itself. A sound, Heard, is where she was when
    heard, not where she went down, so it is left out. Call-outs and the pool carry sightings (`Intel.Say` is fed only
    by them); a job's telling (`JobBoard.TellOfRed`) passes on a seer's newest fact as Told even when it was heard, so
    a Told fact is nearly always, not always, a sighting. The pool's report is a candidate of its own because memory
    keeps only the newest fact: a sound everyone hears (her whip landing on the thrown witness) hid the sighting from
    every member's newest, and no hold formed. Decided when nobody in the fight has her in contact, that sighting is
    newer than the last one decided, the glimpse grace on it is over and, when it is a member's own, their vanish
    call-out has been made (`VanishPending`, as the hunt plan waits; Intel runs before the enemies, so on the first
    frame without sight nobody is pending yet, and deciding then made pockets during the grace and before the
    call-out), and a member in Aggro who knows of it (their newest fact is it, or it is the pool's report, which every
    member reads) stands within their **View Range** (12.5 m on the prefab) of where she went down (V), as a straight
    line. Two sightings are skipped first, each with a log line, not a warning, and any old pocket dropped: one on
    another floor than the fight's (the pool's report is level-wide, so Ruby seen upstairs is news to a fight down
    here, not a fault), and one so old a hold made from it would give up at once (Hold Time, counted as below). Only a member's own Seen fact used to count, so when the
    one officer who had her was grabbed or thrown, everyone left knew her only by call-out, nothing was decided and
    nothing said so, and Lose Sight Time sent them to search round the crate she was still behind. That rule is the
    user's "officers don't lose Ruby to cover within their sight range"; View Range is the cone's reach used as a
    distance only, and Aggro sight itself stays unlimited. Beyond it there is no pocket, logged once per sighting
    ("too far to hold"), and they cover the ways out, then search, as before. **A provoked member still blind to her
    (`StillProvokedUnseen`) is never the one who knows:** they never had her, so never lost her to cover, and run at what
    they were told. With only such members in Aggro there is no hold, logged (2026-12-11, fight #10: the fight's only
    member, provoked, held a pocket nobody could see for the whole Hold Time, gun down, out of range of it). **Nor is a
    member who has been down since** (`EnemyController.BackUpAt`, set when they leave Grabbed or Ragdoll, later than the
    sighting): they didn't watch her go, they only know where she was. With only such members there is no hold, logged,
    and they cover the ways out (play-test 2026-12-14: one who got up alone held the pool's sighting from before Ruby
    grabbed them for the whole Hold Time, long after she had gone). Every wait
    and skip says why once per sighting: nobody in Aggro knows of a sighting, nobody has seen her, the grace, the call-out
    still to come, another floor, too old.
  - **Hid, or ran on** (`HidingPocket.RanOn`; the user's pick after step 2's play-test). Holding every vanish in View
    Range froze officers whenever she sprinted round a wall corner: they held a corner she had run past. So the fight
    holds only where she hid. She **ran on** when she was moving at V (at least `EnemyAwareness.MinHeadingSpeed`,
    0.5 m/s, the speed the guess and the hunt plan follow a heading from) and a past-reach edge cell of the hidden
    ground she went into (as it was when the pocket was made) lies within **Run On Angle** (45°, on `Intel`) of her
    heading, seen from V: her heading leads into hidden ground that runs on. Then there is no hold (any old one is
    dropped), the log names V, her speed, the cell and the angle, and
    the hunt covers the ways out. Stopped, or heading into the closed part of the pocket (behind a crate against a
    wall), she hid, and they hold; the log says which. A re-flood's new V takes the same test. Note that in an open
    room a sprint behind a lone crate usually reads as running on: the shadow behind it runs on past reach.
  - **The pocket** (`HidingPocket.TryBuild`): one flood from V out to **Pocket Reach** (3 m of path, on `Intel`)
    through a `FloorReach`, collected, ended, then worked out, as `HuntPlan` does. The flood's ground (every walkable
    cell it reached) is **kept** for the life of the pocket. A cell is **hidden** when no member in Aggro has a clear
    eye line to it at the height of Ruby's root when she vanished (anything solid but characters blocking it, as
    sight does). The pocket's **cells** are the ground hidden now, all of it within reach; it is made only when some
    is hidden. Its **exits** are its cells beside seen ground (she'd step out into someone's sight) and its cells
    beside walkable ground the flood never reached (**past reach**: behind a lone crate the shadow runs on, nobody
    watches it until an officer moves to see it, and it is how she slips off). Its **centre**, where holders aim, is
    the middle of the hidden ground she went into: the cells hidden now joined, through eight neighbours, to the
    hidden cell nearest V along the floor (V is where she was last seen, so at a crate's edge its own cell is often
    still in view), worked out at each refresh, at her root height, and kept where it was if nothing is hidden. The
    middle of all the hidden ground in reach sat between two patches (both ends of a crate, a crate and a doorway),
    on seen ground or inside the crate, and every patch that flipped as officers moved jumped every holder's aim. The
    "ran on" test reads the same joined ground as it was at the build: other hidden ground in reach isn't where her
    heading took her. Each case without an answer warns and holds nothing: V on no grid, V on
    another floor than the fight's (floors are fought apart), no eyes (nobody in Aggro who isn't provoked and blind to
    her: with nobody to see, every cell counts as hidden and the pocket means nothing), no ground in reach, or nothing
    hidden in reach (nowhere near for her to be). A V that is blocked on the grid (her body against a wall) floods from the nearest ground the
    member nearest it can reach (`GridNavigator.TryGetNearestReachable`, as `AggroState.Exit` does), and says so.
  - **Each officer in their own time** (`EnemyCover.CatchUp`; the user's pick 1A after step 2's second play-test:
    "enemies all behave quite robotically. They all stop at the same time, all start moving at the same time"). The
    fight decides its hold for everyone on one frame, but each member takes up a hold (it begins, or a new place
    replaces it) only after a pause of their own, rolled when they first see it between **Reaction Time Min** and
    **Max** (0.2 s and 0.8 s, on the controller), afresh if it changes again first; a hold that ends before they take
    it up is forgotten. Until then they carry on as they were, still hunting (in the hunt plan, with their slot). A hold
    ending (she's in the open, Hold Time ran out, a new vanish ran on, or it's found empty and they search) is acted on
    at once, on the frame the fight decides it (the user, 2026-12-08: "no pause after a hold"). A re-flood of the hold they hold is the same hold (`HidingPocket.HoldId`, carried by
    `ContinueHold`): they take its new cells at once, no pause. `FightBoard.Advance` runs the catch-up for every
    member right after `HoldPocket` and before `PlanHunt`, in Intel's advance before the enemies, so `LostPlayer`
    reads what was decided this frame plus the officer's own timer. Firing at her on sight is never delayed: it
    doesn't come through the hold. One log line per officer per change ("holds where Ruby went down, ..., after
    0.4 s"; "lets go of the pocket ...: back to the hunt"; the search's in `AggroState.Exit`).
  - **Who holds it** (`EnemyCover.Holding`): a member in Aggro who has taken up their fight's hold on a pocket they
    know of and not yet let go of it (see above). Knowing of it (`HidingPocket.KnownBy`): their newest fact is the one it was made from (they saw her go, or heard the call-out or
    the pool: no psychic knowledge), or any fact of any kind (seen, heard, told or pooled) within Pocket Reach of it
    (flat, to where she went down, or an earlier place of the hold) no older than the start of the hold (`HidingPocket.HoldSince`, carried across
    re-floods). So a holder who only hears a mate call out her pop-out keeps their place instead of shuffling, and one
    beyond speech range, still on an earlier V of the same hold until the pool publishes, doesn't drop out of cover
    every time the pocket moves. The witness rule counts the pool's report as known to every member, so a pocket can be
    built that nobody knows of by this rule: the board says so once per pocket (`Fight.FirstSeenPocket`), and the hunt
    goes on until someone does. A holder hunts
    nothing (`FightBoard.PlanHunt` leaves out those actually holding and frees their slot; one still in their pause
    to take it up hunts on), holds no firing spot of their own, and their **Lose Sight Time waits**. They go to cover (see **Officer
    cover**, next), turn to the pocket's nearest exit at Turn Speed, and hold the gun where the body faces, at the
    exit's distance (`EnemyCover.FixedTick`; `AggroState.HoldShoot`: within range, and down while reloading, as
    everywhere in the hunt). Fed straight to the body and the gun, a re-flood or a patch shrinking under the watch
    snapped both round. Should the fight have let the pocket go before `CatchUp` acts on it, they go on to the spot
    they had and pick no new one.
  - **Officer cover** (`CoverSpots`, a static picker like `FiringSpots`, claims in the `Fight`; spec 3). A holder moves
    to a **cover spot** that shields them from the pocket and still sees it, judged by live rays and never a tag or a
    list, so a crate pushed, thrown or destroyed stops being cover the next time it is judged.
    - **Shielded** (`CoverSpots.IsShielded`; the user's pick 1B): a ray from each source, at Ruby's muzzle height over
      her root there (`PlayerController.MuzzleHeight`, read live from her Fire Point; NaN with an error at her Awake when
      she has no gun, and then nothing is shielded and the fight warns once), to the officer at chest height (their
      root's height) is blocked by anything solid but a character. The sources are the pocket exits **on the officer's
      side** (within 90° either side of the bearing from the pocket's origin to the spot: the nearest to the spot in each
      of three 60° bins of that half, and always the single exit nearest the spot) and the **middle of the pocket**
      (`Centre`). Not every exit: they ring the crate, and the side and far ones are where she would have to walk round
      it before she could shoot, so a rule over all of them let nothing shield (almost every pick was `NoneShields`);
      the near ones and the middle are where she shoots from when she steps out at the officer. **Sees** (`SeesPocket`): an eye-height ray from the spot
      reaches at least one of the hold's cells (`HidingPocket.HoldCells`: hidden when the hold began, plus what each
      re-flood of it found hidden, carried over by `ContinueHold` so a re-flood built with officers already in cover
      doesn't leave out everything they see; fixed for the hold's life, and a new place starts fresh; at most 6, spread
      round it). Not the live exits: an exit is a cell no watcher sees, the officer included, so a spot that sees into
      the pocket shrinks it out from under itself, and against the live set every spot failed once someone stood at it
      (they walked from cover to cover and in and out of no cover, found in the play-test). One open line is enough to
      watch from; shielding needs every line shut.
    - **Low and tall.** Low cover shields and sees from the spot (`CoverSpot.Peek` is `Stand`). Tall cover shields at
      the spot and sees only from a **peek** a step (Peek Step, 1 m, on the controller) to one side across the line to
      the pocket, if that and the halfway point are walkable; one of the two sides is tried first by their name's hash,
      so two behind one stack don't lean the same way. At the peek they watch and fire, and they step back to the spot
      while the gun is reloading (`GunHolder.IsReloading`).
    - **The pick** is about once a second per officer (staggered 80 to 120%, never within 0.25 s of the last: `PickCadence`,
      one for cover and the firing spot both).
      Their **current spot is judged first, outside the ray budget**: still in the band, walkable, reachable and
      unclaimed, and the full test (shielded, then sees from the stand or the peek) still passes. If so it is the
      incumbent, and a new spot must beat its score by 0.6 (added: a factor counted against a held spot whose score a
      mate's line pushed below zero; larger than firing spots' 0.4 because cover scores run larger); if not, it is dropped and replaced within about a second (a
      crate chained out of the way). One miss on an otherwise valid spot doesn't drop it (`CoverSpot.Misses`) when no
      other spot passes: the exits move with the watch, and it goes on the second consecutive miss, or at once when a
      new spot passes. The ring candidates: 16 angles on 3 rings round the pocket's centre across the gun's band (Min
      Distance out to Range less the range margin, as firing spots: `SpotFrame`), each walkable, on the **pocket's reach**
      with them on it too, not within Spot Spacing of ground a mate has taken (a cover stand or a firing spot alike:
      `Fight.IsTakenNear`; it checked only cover claims before, and an officer with no cover could take a firing spot on
      a mate's cover stand), not the spot they just failed to reach (left alone 3 s),
      and on the far half of the band when a role asks (`CoverAsk.FarHalf`). The pocket's reach (`Fight.PocketReach`) is
      a field the fight floods from the pocket's Origin and keeps, flooded again only for a new pocket (a prop moved re-floods
      it on the field's throttle). It was the chase field toward Ruby, which floods from where she really is: while she
      was hidden that leaked her true position into the pick and the role deal, and once she slipped away the spots
      round an unchanged pocket fell off it. The no-cover firing spot (below) and the role deal read it too. Each also gets **one cheap ray** (from the
      pocket's exit nearest it, at Ruby's muzzle height, to its chest height, the `IsShielded` rule) and only those
      blocked go on: most ring points in a room are open to the pocket, and ranking by score alone spent the whole
      budget on spots with no cover. Score: the side a role wants round the centre (`CoverAsk.Bearing`, degrees by
      `Atan2(dz, dx)`, the heaviest weight: an extra Holder's side, see **Roles**), then `SpotFrame`'s terms as firing
      spots score them: near where they stand, the middle of the band, spread round the pocket from their mates, and not
      on a mate's line to it (new with the shared frame: Holders bunched on one side, and could stand in the line a mate
      fires at the cover along); the best 4 get the full test, and a spot that sees from the stand (low) scores a bonus over one that needs the
      peek (tall). Nothing left after the cheap ray (and no incumbent) is `NoneShields`, the no-cover rule below.
    - **Slow moves.** They walk to the spot at Patrol Speed times **Cover Move Speed** (0.6, on the controller),
      body and gun turned on the pocket's nearest exit (or on Ruby when they have her in sight) the whole way, through
      `EnemyMovement.WalkFacing`, which holds the walking heading apart from the facing as the search sweep does. A route
      stops within 0.5 m of the goal, so the last 0.6 m is straight steps (`StepFacing`) to the exact spot, where the
      shield is judged; a step with no progress for 0.75 s is given up and they watch from where they stand, with a log
      line. A walk that is blocked or unreachable drops the spot, avoids it 3 s and picks again at once. A holder moves
      only after their pause to take up the hold (`CatchUp`) and stops when the hold ends; firing at her on sight is never delayed.
    - **Claims** (`Fight.ClaimCover` and friends) are kept apart from the firing spots' (a hold ending drops one without the other), though both pickers check both. They go when the pocket is cleared
      (`ClearPocket`, which covers the pocket ending, being withdrawn and a new place replacing it), when a holder acts on
      a change in the hold (`ClearPlace`) or leaves Aggro (`Reset`), and when the board prunes a member. A re-flood of
      the same hold keeps them: the next pick re-judges each against the new exits.
    - **No cover** (the user's pick A; a rule, not a fault). When the pick has no answer (`NoCover`, logged once per
      officer per hold), they hold at a firing spot round the pocket's centre (`FiringSpots.TryPick`, the clear line it
      always asks) and look for cover again each second, walking slowly to it once found. A spot is in the gun's band,
      so out of range they walk slowly toward the nearest one that puts the pocket in range. With no firing spot either,
      they hold where they stand only with the pocket's nearest exit in a clear line from there and the pocket in range
      (`EnemyCover.HoldOrCloseIn`); otherwise they close in on the pocket, slowly and facing it, and stop where the line
      opens, no nearer than the gun's Min Distance (each step logged once per officer per pocket; a walk that can't go on
      holds where they stand, and one that reaches Min Distance with no line warns). Holding anywhere held a wall: an
      officer past a wall from the pocket fired into it for the whole Hold Time, and three who joined stood out of range
      behind it, gun down (play-test 2026-12-12). A pocket with nothing hidden at the moment (`SeenWhole`: she popped out within reach, or the members' eyes
      cover it all, as when an officer joins mid-hold) is `CoverFailure.PocketSeen`, a ruled moment: they keep their
      place and claim, say so once per hold, and use up neither their no-cover line nor a firing spot; the next pick
      looks again. Faults (no player, no grid, hidden ground with no exit, i.e. enclosed) warn once per officer per hold; the muzzle
      height warns once per fight. Selected, the overlay draws the cover spot (filled square), the peek (hollow) and a line
      between, and "no cover" over an officer without; their firing spot draws as it always has.
  - **Watching** (`HidingPocket.Refresh`, every 0.2 s per pocket at most, or at once when who is watching changes):
    sight is re-tested over **all the kept ground**, not only what was hidden when the pocket was made, each cell
    stopping at its first watcher (the one who saw it last time is asked first, so a seen cell costs one ray). A cell
    is seen when a watching member (`EnemyCover.Watching`: every member alive in Aggro who holds the pocket, isn't
    looking away and isn't reloading, but not one provoked and still blind to her, the rule contact uses:
    `StillProvokedUnseen`) has it in their **view cone** (`EnemyVision.InCone`) and a clear line to it, so one who has
    turned away sees nothing behind them (the pocket's first build, which judges where she was while the fight had eyes on
    her, is line only); the cells, exits
    and centre follow what is hidden now, so the aim and the overlay move with the watch. Kept to the cells hidden at
    the start, the pocket was found empty while she stood a step round the crate on ground that had gone out of their
    sight as they moved (several had been thrown and got up elsewhere). An exit is watched when one has a clear line
    to the ground it opens onto, the first such member being its watcher; only the overlay reads that, so the rays
    for the ways out past reach are cast when it draws (`HidingPocket.WatchExits`), never in a refresh. `Near` (the
    pop-out, the re-flood and `KnownBy` tests, all at Pocket Reach) measures flat from **where she ducked down**: the
    pocket's V, or the V of an earlier pocket of the same hold (each re-flood `ContinueHold` joins carries its own, as
    `HoldSince` is carried), never from the hidden ground. That ground grows with the watch and with the size of the crate
    (up to some 6 m from V at a 3 m reach), so "in it" reached metres into the open: she counted as popped out but still
    in the pocket while standing in plain sight, which restarts Hold Time, and the hold ran 90 s in a play-test. The
    earlier Vs count so a holder still on an earlier V's fact after a re-flood (`KnownBy`) doesn't drop out of cover.
    Skipped while nobody holds the pocket (every member still in their pause to take it up
    included): an unheld pocket casts no rays.
  - **Discipline and watching** (`EnemyCover.LookingAway`, `Watching`, `OnNoise`; spec 4). Holders don't watch without
    a break, and how steadily is **Discipline** (0 to 1, on the controller, set per character model; default 0.5;
    until the models' values are set, **Random Discipline**, on by default, has each enemy draw theirs at random
    when the level starts, logged and shown in the Inspector in Play): a sloppy
    officer glances away every few seconds, a disciplined one rarely or never. While holding, they look away every
    `3 / (1 - Discipline)` s, counted from the start of one look to the start of the next (0.1 about every 3.3 s, 0.5
    every 6 s, 0.9 every 30 s), for `Lerp(1.5, 0.3, Discipline)` s, each drawn within 20% either side so there is no
    rhythm to learn; from 0.999 up they never do. The clock is pushed back for as long as they see her, so a look away
    is never the instant she ducks back after a long exchange: a glance stays a random event, not a reaction to losing her. They turn to the nearest
    fight mate on their feet, else 90 degrees off the pocket to a random side. The turn goes through the same point the
    cover walk and the hold already face (`EnemyCover.FixedTick`'s `faceAt`, at Turn Speed), so the body turns, the cone
    follows it, the gun is down (`Aims` false) and the walk, if one is under way, goes on. Ruby in sight ends a look away
    and starts none. Three things gate sight on it: `Watching` is false while they look away or reload (their eyes on the
    gun), so `HidingPocket.Refresh` asks nothing of them; `Refresh` counts a cell or an exit only in the watcher's cone,
    which also catches a walk between covers turning them from an exit (no separate "walking" rule); and while holding,
    `EnemyVision.InContactWithPlayer` and `CanTrackPlayer` need her in the cone as well as in line, so an officer looking
    away really doesn't see her behind them (tracking all round would have made discipline a gap in a watch that
    has none). The cone gate and the noise gate are for **holding the pocket proper** (`EnemyCover.HoldsPocket`), not
    `Holding`, which also covers the search an officer acts on once the pocket is found empty: that officer is about to
    leave Aggro and keeps the fighting sight the hunt gives. **Noise snaps attention** (`EnemySenses.Hear`, first thing,
    before the map's row): while holding the pocket, her gunshot
    or whip (a `Gunshot` or `WhipLanding` whose source is under her `PlayerController`) or an `Impact` whose source is no
    `Bullet` calls `EnemyCover.OnNoise`, which ends any look away and faces the noise 0.5 s, then goes back to watching.
    Officers' own gunshots never count; a Gunshot, WhipLanding or Impact with no source can't be told from theirs, so it
    counts as nobody's and warns once per officer. What they do about the sound is still the map's business. The first look
    away and the first snap of a hold are logged once per officer (as is a discipline that never looks away); with no flat
    facing there is no side to look to, which warns once.
  - **Found empty.** The moment no ground within Pocket Reach of V is hidden from the watching members, without anyone
    in contact, the pocket is empty (`Fight.MarkPocketEmpty`, logged), and each holder's `LostPlayer` turns true that
    frame (`EnemyCover.Searching`; the user's earlier "IMMEDIATELY", back on 2026-12-08 after pick 1A had given it a
    pause): `AggroState.Exit` says so and starts today's search from the newest fact, which is V, with no Lose beat.
    The pocket is dropped once its last holder has gone, not before. Seen within reach in the same frame, she's on it
    after all: the fight withdraws the finding (`Fight.WithdrawPocketEmpty`, logged), and those who haven't gone keep
    holding.
  - **Popping out and ducking back.** Seen within Pocket Reach of where she went down (or an earlier place of the hold) **on
    ground a watcher already saw**, she popped out and is still in it: holders keep their place and fire at her from where
    they are (logged once per pop-out). **Leaving** (the user's pick, 2026-12-13): a pop-out in which she keeps moving away
    from the hidden ground she went into (its centre when the pop-out began, fixed, so a refresh shrinking the hidden
    ground under her doesn't count) at `EnemyAwareness.MinHeadingSpeed` or more, advance to advance, for the whole
    **glimpse grace** (`EnemyAwareness.GlimpseGrace`, 0.25 s) is a run-past, not a peek: the hold ends (logged) and firing
    spots take over (`Fight.TrackPopOut`, read from the positions she is seen at, never her velocity). A peek stops or
    turns back inside that window and stays a pop-out. Without it a Ruby who sprinted past a crate stayed a pop-out for as
    long as she was within reach: she whipped the one officer who saw her and walked off while the rest watched the crate
    (fight #2, play-test 2026-12-13). The off-grid case below counts as a pop-out for this too. **Found** (the user's pick A, 2026-11-26): seen within reach standing on ground that was hidden from every
    watcher at the last look (`HidingPocket.WasHiddenAt`, the pocket's ground cell nearest her within 3 cells, since pressed
    against a crate she stands closer to it than an officer's clearance), she didn't move out: an officer's new angle found
    her (the Charger round the corner, a Flanker getting round, a member who wasn't watching). The hold ends
    (`FightBoard.HoldPocket`, logged) and firing spots take over. Without it a Charger who found her held the hold for good,
    shooting from the corner while the rest fired at the crate. It is read before that advance's refresh, which would count
    the finder's view and make it a pop-out. Both rays aim at her root's height, so the two tests agree to half a cell. No
    pocket ground near her (off the grid, up on something) can't be judged: a warning once per hold, and it counts as a pop-out. When she ducks back, the same hold is re-flooded from her new V
    (`Fight.SetPocket`, which keeps whatever the fight has handed out for it, and the hold's start). Seen farther than Pocket Reach from there,
    she's in the open: the hold ends (`Fight.ClearPocket`, logged) and firing spots resume. **Heard** farther than Pocket
    Reach from it, she has left it too (the user's ruling, 2026-11-26): her gunshot or whip, which place Ruby herself
    (`EnemyCover.OnNoise` gets her position from `EnemySenses.Hear`, the one Hear teaches as Heard), ends the hold in the
    board's advance (`TakeNoise`, logged), and the hunt goes after the sound, her newest news; a sound is never a sighting
    to hold, so `DecidePocket` holds nothing new from it. An impact doesn't: it lands where the thing fell, so a crate she
    threw at them from behind cover would end the hold she is still in. Before this, holders faced her shots 15 m off for
    half a second and went back to watching the crate she had left. A new V away from the old pocket drops the old one first.
  - **No hold lasts for ever** (the same pick). Once nobody in the fight has had a sign of her for **Hold Time**
    (14 s, on `Intel`; it was 8 until Cover Patience, below, needed room to look again first, the user's pick,
    2026-11-26), counted from the board's record of the last sign (`Fight.LastContact`, written through
    `Fight.NoteSign`) or the pocket's own sighting if that is newer, the fight gives up the pocket (logged) and its
    holders go back to the hunt, where Lose Sight Time takes over from where it waited. A sign is seeing her, a
    pop-out within reach included, or **a noise of hers a holder hears** (her gunshot, her whip landing, an impact she
    causes; the same `IsRubysNoise` rule that snaps their eyes, never officers' fire): `EnemySenses.Hear` calls
    `EnemyCover.OnNoise`, which only records it, and `FightBoard.HoldPocket` takes it (`EnemyCover.TakeNoise`) and
    folds it into the clock in the advance, because `LostPlayer` must read nothing a Tick or FixedTick wrote and the
    clock is read in the advance. A re-flood comes from a sighting, so it never restarts the clock on its own.
    A lone Watcher thus looks again at Cover Patience (8 s) and the hold gives up 6 s after that with nothing.
    **Someone looks before it gives up** (the user's pick, 2026-12-14). When Hold Time runs out with ground still hidden and
    the pocket not found empty, the holder with the shortest walk to it (its reach; `FightBoard.TryPickChecker`) becomes the
    fight's **checker** (`Fight.Checker`, once per hold: `CheckedHold`). They walk to the pocket's corner the way a Charger
    does (`EnemyCover.PickCorner`, `Charge`), but at Cover Move Speed, so she has time to see them coming; they don't
    suppress or look away meanwhile. Their eyes then see it empty (they search), find her (firing spots), or, once they
    have stood at the corner (or given the walk up) for their Peek Delay, the hold gives up as before
    (`FightBoard.CheckRunning`). The check is bounded at 12 s, ends if the checker leaves the hold, and a sign of her calls
    it off (the hold goes on, and the next run-out checks afresh). Without it a lone Watcher with no cover hunted the ways
    out with every cell still unseen (play-test 2026-12-14). Holders who let go of a pocket for
    any reason, at once, and whose next step is a hunt are handed to the same frame's hunt plan
    (`FightBoard.CatchUpCover`): planned by their last step, a hold, they hunted their own guess for a step first. The sighting stays decided, so the
    same pocket isn't rebuilt from it. This is the backstop for every headcount, until officers move to see into it.
  - **Roles by headcount** (`CoverRoles`, `Fight.RoleOf` / `SetRole`, `FightBoard.DealRoles`; spec 5). The fight counts
    its **able** members (`CoverRoles.CountAble`): in Aggro, armed, not `ProvokedUnseen`, knowing the pocket
    (`HidingPocket.KnownBy`), and within their gun's Range of its centre, already walking to cover round it
    (`EnemyCover.HasCover`), or holding it (`EnemyCover.HoldsPocket`, however far off: the user's ruling, 2026-11-26).
    Counted only in range or with cover, an officer with neither cover nor a firing spot that sees in stood out of range,
    gun down, never able and never dealt a role: three officers round a fully hidden crate played it as one lone Watcher,
    and nobody went to look. Counted, the pair double-peeks and the Charger walks in. Unarmed holders take
    cover with `CoverRole.None`. `CoverRoles.Deal` hands out roles when a pocket is first held (a new `HoldId`, not a
    re-flood of it) and again when the count changes, damped against shuffling: a loss that lasts (dead, grabbed,
    knocked down or otherwise out of the fight: `FightBoard.Prune` calls `Fight.LoseRole`) deals again at once; a loss
    that may not (Rearm, a provoked flip, out of range or cover) waits 1 s and deals only if it still holds; an
    arrival deals at most once a second (`Fight.LastDeal`); and a charge under way is never dealt again while two or more
    are able: the deal keeps the Charger and, while able, their Coverer, so an arrival can't swap the gun covering it. Each deal is logged with who got what (`Fight.DealtCount`, `DealtHold`). Roles live on the
    fight and go with the pocket (`ClearPocket`), apart from the cover claims. No role is a state or a table row: an
    officer reads theirs when they pick cover (a change repicks at once) and when they fire.
    - **One: the Watcher.** Asks cover in the far half of the gun's band only (`CoverAsk.FarHalf`), so with no far-half
      cover they have none, the no-cover rule (logged, "far half" said). Holds her down with fire and reloads; never
      charges. **Cover Patience** (`EnemyController`, 8 s; the user: "they need to see Ruby again after 8 or so
      seconds"): after that long with no sign of her (`EnemyCover.LastSign`: the newest of the fight's last sign, the
      pocket's sighting and their own noise), they move cover to cover, slowly (Cover Move Speed), to a spot that
      shields them and sees the ground nobody sees now (`CoverAsk.Look`: `SeesPocket` against the pocket's hidden
      cells, not the hold's; the spot they hold is left out and isn't released when none else passes,
      `CoverFailure.NoNewLook`, logged), still in the far half. The claim carries `CoverSpot.ForLook`: while they walk
      there the next picks judge it by the look's own rule and keep it outright while it passes, since the ordinary
      rule (the hold's cells) could fail it and a ring spot like the one they left would turn the slow walk round;
      arriving (they see those cells, so they are hidden no more) or a sign of her ends the flag
      (`EnemyCover.EndLook`). With no cover the look is a walk, slowly, to a **firing spot** that has the pocket in a clear
      line and sees some of the ground nobody sees now (`EnemyCover.LookFromFiringSpot`: `FiringSpots.TryPick` with a `must`
      test, `CoverSpots.SeesPocket` with `hiddenNow`, up to 12 rays; the user's pick, 2026-12-14). The ordinary pick keeps
      that spot while they walk (`_firingLook`), until they arrive or a sign of her comes. Skipped, as it used to be, a lone
      Watcher with no cover held a crate for the whole Hold Time without seeing one cell of it. With no such spot they keep
      their place, logged once per hold and labelled in the overlay (`EnemyCover.NoLook`). It is a careful look from range, not a charge; it
      repeats at most once per Cover Patience. Cover Patience has to stay shorter than Hold Time: `CoverRoles.Deal`
      warns once per fight when it doesn't.
    - **Two: the pinch, or the double peek.** The two with the shortest walks to the pocket (its reach,
      `Fight.PocketReach`; cut off counts as longest) are the pair. **`CoverRoles.CanPinch`** decides which they play:
      each needs an open side, the two at least **Pinch Angle** apart round the pocket's centre (`Intel`, 100°). The
      sides are the spot picker's own 16 angles and rings (`SpotFrame.RingPoint`, one ring for a narrow band), so an open
      side is one the picker has a stand on; at 22.5° a step, 100° works out as 112.5° apart. A side is open when one of
      those candidates is walkable, on the pocket's reach and
      `SeesPocket` (cover or, failing that, a firing spot: the picker prefers cover once they are there), and they can
      walk round to it along an arc at their ring (their distance kept within the band), or up to 2 m wider, never
      narrower, so never inside their gun's Min Distance. It is sampled, not routed, because they get there a hop at a
      time. Of the pairs of open sides it takes the least walking round, each officer the side nearer them (they never
      cross over).
      - **Pinch:** both are **Flankers**, dealt those bearings. Each pick asks a side at most 60° round from the one they
        stand on toward theirs (`EnemyCover.Pick`, `FlankPlan.FlankStep`), so they work round cover to cover. The walk in
        to their first place is at Cover Move Speed, which gives her time to see them coming; once they have stood in place
        (`EnemyCover._flankRushes`, logged), every hop round is at Chase Speed (the user's ruling, 2026-12-14: at cover
        pace a pinch with no cover crept round and put no pressure on her);
        whoever stands still where they hold suppresses, so while one moves the other holds her down. The hop is a
        **hard arc**, not only a pull: a stand is judged at all only between the side they stand on and the hop's, give or
        take 20° (`FlankPlan.FlankSlack`, so a 22.5° ring step always fits), through `CoverAsk.Side` / `SpotSide` into
        `SpotFrame.Frame.Side`, which `SpotFrame.Admits` checks for both pickers. Scored only, a well-placed cover on the
        far side outscored every spot on theirs and the pair ended side by side (found in play-testing). The arcs are
        `FlankPlan`'s (tested in EditMode). **On their side** means within half a ring step (11.25°, `FlankPlan.SideSlack`)
        of it, and there the arc is their side alone, so cover behind can't call them back. **Walking** to a stand short of
        it, the arc reaches 20° behind them, so the spot they walk to stays in. **Settled short** of it, the arc starts
        11.25° past where they stand, so the stand they hold is out and they must hop on. Kept as the incumbent, it beat
        every stand further round on Keep Margin and nearness whenever the hop left was under about 45°, which the last
        hop nearly always is: the pair stopped one hop short, about 75° apart, and the pocket never closed (found in play,
        2026-11-28). No arc reaches more than 11.25° past their side, so they never overshoot into being short the other
        way. With no cover in the arc they take a firing spot in it, else a firing spot anywhere on the way round to their
        side (logged once per pocket), else the no-spot rules. Settled short with no cover further round, they **leave
        their cover** for that firing spot (the user's ruling: the pinch needs the angle more than the cover; logged once
        per pocket). Their combined sight closes the pocket: she is seen, a crossfire in the open, or it is seen empty and
        they search.
      - **Otherwise the double peek:** the shorter walk is the **Charger**, the other the **Coverer**. The phase is the
        fight's (`Fight.Peek`, `PeekPhase { Settling, Charging, Peeking }`), moved on by the board after each deal
        (`FightBoard.AdvancePeek`), so both read one phase. **Settling:** both go to cover; the Coverer suppresses, the
        Charger only aims. Once both have stood in place (`EnemyCover.InPlace`: at their cover's watch point, a firing
        spot, or where they hold with neither) and are able, the Charger's **Pin Time** (`EnemyController`, 2 s) runs
        from when they first both did. **Charging:** the Charger rushes at Chase Speed to the **corner**: of the
        neighbours of the pocket's exit nearest them, the walkable one that isn't hidden ground now and lies nearest
        them, picked once per charge (`EnemyCover.PickCorner`), so on their own side. They stop there, gun turned round
        it on that exit, and fire only on sight. The Coverer stops firing (the user's ruling) and keeps behind tall cover
        (at its stand). **Peeking:** once the Charger is at the corner, or has given the charge up (no corner, or a walk
        that fails: logged, and they hold where they stand), the phase is stamped; **Peek Delay** (`EnemyController`,
        0.5 s, the Coverer's) after it the Coverer steps out to their cover's peek, so Ruby turning on the Charger shows
        herself to the Coverer. Behind low cover the stand is the peek, so only the firing stops and starts. A new
        Charger starts the peek over; one rearming or provoked holds it where it is.
    - **Three or more: two plus a Holder.** The pair plays as above; the member with the longest walk is the **Holder**,
      in cover firing at the pocket and reloading, taking no part in the pinch or the peek. From four on the extras
      (neither of the pair nor the longest walk) are Holders too and ask cover on a **bearing** spread toward the exits
      nobody watches (`Fight.TryGetBearing`, to `CoverAsk.Bearing`): each takes the unwatched exit farthest round from
      the sides already taken, starting with the Flankers' dealt sides and where the other officers stand. With every exit
      watched or none they ask any side, said in the log.
    - **The recount** (the user: "survivor backs off and plays it like a lone"). Roles are dealt again for the new count,
      so a pair down to one makes the survivor the Watcher, a Charger mid-charge included: nothing is kept for a lone
      officer. The role change repicks their cover in the far half at once, so they back off; the deal logs it.
  - **Suppressing fire** (`EnemyCover.Suppressing`, `SuppressPoint`; `AggroState.HoldShoot`; spec 6). A second fire path
    beside `Shoot`, which fires only at her real position when she is tracked: a Watcher, a Holder, a Flanker standing still,
    or the Coverer before the charge (never the Charger), settled where they hold (their cover's watch point, the stand for low cover and the peek for tall; with no cover, their firing spot or where they stand, with the pocket in a clear line and in range), holding the pocket (not once it is found empty), not looking away or
    facing a noise, not reloading, not tracking her, with Ruby on her feet (`PlayerIsUp`: knocked down or dead behind the
    crate, nobody keeps firing at it) and the point in range, aims at **`SuppressPoint`**, the pocket's exit nearest
    them raised to her muzzle height over where she went down, and fires at the gun's cooldown until the magazine is
    empty, then reloads. `Aiming` is true meanwhile; `Firing` stays "shooting at her", so what reads it isn't fooled.
    An officer with no cover suppresses from their firing spot too (the user's ruling: a role that pins her pins her from
    wherever it holds); with neither, they fire only once they stand with the pocket in a clear line and in range, closing in until they do. Selected, each holder is labelled with their
    role (", suppressing" while they fire at the cover; the point is drawn), a dealt bearing (an extra Holder's or a
    Flanker's) is a line out from the pocket's centre, the Charger's corner is a red X with their way to it, and the
    pocket's label with `Intel` selected counts the roles dealt and names the tactic: "pinch" (each Flanker's side a ray
    from the centre out to them) or "double peek" and its phase.
  - Selected, a holder draws a line to where their gun is kept (and their cover, see **Officer cover**), and, while they look
    away, a yellow line and ring at what they turn to, labelled "looking away"; with `Intel` selected in Play, each held pocket draws
    the cells hidden now as small squares (grey once found empty), its exits green while watched (in a watcher's cone and
    line) and grey while not (worked out as it draws), ringed where they run on past reach, a cross at its centre, how long nobody
    has had a sign of her against Hold Time, and how many roles were dealt.
- **Rearm** (`RearmState`): an unarmed enemy goes for the nearest free gun within Rearm Radius.
  Free means loose, resting, not on the chain and not claimed by another enemy. It picks the gun
  up within 0.3 m of its body's surface, measured to the nearest point of the gun's colliders
  (`Gun.ClosestPoint`, `EnemyController.BodyRadius`), so the pickup lands before the capsule
  touches the gun: measured to the pivot, an enemy walked into a long gun's far end and kicked it
  away. When the navigator says it has arrived but it's still short (a gun against a wall or in a
  corner sits on a clearance-blocked cell), it stretches to 1 m, or gives up on that gun and tries
  the next, so it can never stand beside a gun for good. A gun it gave up on gets another try once
  it has moved 0.5 m or after 10 s; retrying sooner would send an enemy near a truly unreachable
  gun back into Rearm, and from there back to Aggro, every few seconds. It always hands back to
  Aggro. Having given up on every gun in reach, it waits Route Retry Time (3 s, a fixed constant on `EnemyController`) before trying again, so
  it doesn't flicker.
- **Patrol** walks a route of **area nodes** stored on the enemy (`PatrolRoute`). Each area is a
  circle or a rectangle lined up with X and Z (`GridArea`), so it can fill a room or run along a
  corridor. The enemy heads for an area's centre, and when the centre is occupied the nearest open
  spot inside the area counts as reached. Mode is Loop, Ping Pong or **Random**, which picks any
  point but the one it's on and the one it just came from (so with three points it can only go
  round, and with two it goes back). A route of **one point 4 m or more across**
  (`GridArea.Span`: a circle's diameter, a rectangle's longer side; `PatrolRoute.Wanders`) is
  wandered instead: random open spots inside it, each at least a quarter of the way across from
  where it stands, pausing at each. Spots come only from ground joined to the centre within the
  area (`PathGrid.RandomSpotInArea`), so an area drawn across a wall is wandered on its centre's
  side. Routes are edited with Scene-view handles (`EnemyControllerEditor`): a rim dot sizes a
  circle, and edge handles size a rectangle, as on a Box Collider. Each area is coloured by the
  bake's own clearance test, and a wandered point is labelled "0 · wander". In the Inspector,
  `PatrolPointDrawer` shows only the size field a point's shape uses. Labels number the Safe
  route 0, 1, 2 and the Aggressive one A0, A1, A2, so a runtime warning maps back to the right
  route. A pause at a point of Long Pause Time (10 s) or more isn't spent standing: every Pause Roam Min to Max seconds (3 to 6) they walk to another spot in the point's area, at patrol speed, and the pause still ends on time. No route for their mode means they idle at their post (see **Idle**).
- **Rooms** (`Room`, `RoomIndex`, in `Enemies/`). A room is a placed MonoBehaviour: one or more rectangles
  (an offset and a size on X and Z, relative to its transform, never rotated: `OnValidate` warns if the
  transform is rotated, and the rotation is ignored), an optional `BehaviourMap` and an In Use Time. Its
  name is its GameObject's name, so the Hierarchy and the warnings can't disagree. `GridArea` can't be
  serialized, so `Room.Rect` is the saved form and `AreaOf(i)` builds the world area. `Intel` builds the
  `RoomIndex` in `Awake` (the grids aren't enabled yet, so it finds them in the scene and uses `Covers`)
  and forwards `RoomAt` (the smallest room holding a point, on the point's floor), `LeafRoomAt` (that room
  only if it holds no rooms) and `Rooms`. Rooms nest: **the smallest holds**, so a floor-sized room can
  give a floor its map while an office inside it overrides a row. **"Holds" is tested on the ground:** A
  holds B when A is strictly bigger and every sample of B's rectangles, at the floor's cell size, lies
  inside A (so an L of two rectangles and a room fitted to its parent's wall work). Two rooms on a floor
  whose rectangles overlap while neither holds the other warn once, naming both, and rooms touching edge
  to edge are not an overlap. A room's floor is `PathGrid.At` of its first rectangle's centre, and one on
  no grid warns and is left out. Lookups scan the short list, sorted smallest first, with no allocation.
  `Contains` and `DistanceOutside` read world rectangles the index caches once (`Room.CacheWorldAreas`),
  since rooms don't move at runtime; in edit mode, with no index, they and the gizmos and `RoomEditor`
  read live values, because a designer drags them.
  **Rooms are read once, at load:** a room that is disabled then, or enabled after `Intel` wakes, is not
  indexed, and each case warns by name. A later rectangle of a room that lies off the first rectangle's
  floor warns too, and so does a room holding no rooms that covers more than half its floor's grid: it
  would be searched whole, so it should hold the offices inside it. Gizmos draw each outline (faint unselected) with the name and map, and an orange outline at the map's Mask Radius; `RoomEditor` gives move and edge
  handles with Undo.
- **Idle** (`IdleState`). Where an officer starts is their **post** (`PostPosition`, `PostYaw`,
  recorded in `Start`). After a search, a fall or a shove, farther than Post Tolerance (1 m, fixed) from it,
  they walk back at the current patrol speed and turn the way they started, so an idle officer is
  never left wherever their last job ended. The walk gives up after Search Travel Limit with a log
  line and starts again the next time they're at their post, so a post another officer stands on can't
  have them pushing at it for good. Idle activities (a desk, a TV) are a later piece.
- **Firing range** (`RangeSpot`, in `Enemies/`). Set an enemy's Post Spot to a `RangeSpot` and their post is
  the spot (`Start` records its `Position` and `FacingYaw`), so they walk there at the start of play. The
  facing is toward the spot's Target, never its own arrow (the arrow is used only with no target, which
  warns). Practising isn't a state: at the post, armed, with a target in the gun's range, `IdleState`
  aims (`Practising`, which gives the Aim stance and the range target to the animator) and every Practice
  Interval Min to Max (1.2 to 2.5 s) fires a **real** shot at it, so the Gunshot stimulus is real too.
  Before each shot it calls `Room.NotePractice()` on the spot's room, so the shot's own Gunshot is already
  masked: `Room.InUse` is true for In Use Time after the last one. It marks that room **and every room
  around it** (through `Parent`), because the spot's room is the smallest at it, often a lane inside a
  "Range" room that carries the Gunshot row and the Mask Radius; marking only the lane left the range
  never in use and every practice shot a real gunshot. `RangeSpot`'s masking check walks the same chain. A range's map sets Gunshot to Ignore, Only While In Use,
  Mask Radius 8, so shots in or within 8 m of the range bring nobody who doesn't see Ruby, and when they
  stop (grabbed, sent searching) the range goes quiet after In Use Time and a shot there is a shot again.
  Leaving Idle, or walking off the post, lowers the gun. Rules, not fallbacks, each in the log: unarmed at
  a range post they stand there and doesn't practise (one log line); a target out of the gun's range warns
  once and they don't fire; a spot in no room warns once (nothing masks its shots). Wary isn't aggressive
  here: an aggressive enemy with an Aggressive route walks it, as the table already sends them, and one
  without goes back to their post and practises on, wary or not. An enemy with no post spot pays nothing
  new per frame.
- **Patrol Normal and Aggressive.** These are modes of Patrol, not states. `IsAggressive` is
  **derived on every read, never stored**: they have been after Ruby (`EnemyMemory.Wary`, set by any
  search for an attack, including the one after a lost fight, and by a glance at a known body) or knows she is about (`KnowsRed`: they have seen her, or a job mate who had told them). Neither is
  ever cleared, so they never go back. **`EnemyReactions.BecomeWary()` is the one writer of `Wary`**,
  so there is one place to change or log it and no enemy can latch wary by a route nobody can find.
  `BecomeWaryAt(at, why)` is for something sensed at a spot: when that is their own job's place it goes
  through the job first, so the whole team goes wary together (see **Group jobs**). Only what an
  officer themselves has been through makes them aggressive: a **level-wide alert** (the first Aggro flipping every patroller) was removed for now
  and is to be explored later. `ActiveRoute` is the Aggressive route when they're aggressive and have
  one, else the Safe
  route: **an aggressive officer with no Aggressive route keeps walking their Safe route, and
  an idle one stays at their post, alert**. That is a rule and not a fallback, and the Inspector
  says which applies. `PatrolState` reads `ActiveRoute`, and starts over on the nearest point of a
  new one when it changes. Aggressive, they walk at Aggressive Speed Factor (1.25) times Patrol
  Speed, and spends each pause looking around (the point's pause override, else Look Time)
  instead of standing. The table has `Idle` to `Patrol` when `HasActiveRoute`, and `Patrol` to
  `Idle` when not, so becoming aggressive can hand an idle officer a route to walk. Nothing may ask "does they
  patrol?" without saying for which mode: `HasPatrolRoute` is gone.
- **Knowledge** (`Enemies/`). An officer's memory (`EnemyMemory`) holds the newest fact about Ruby
  (`RubyFact`: position, time and a `Knowledge` source, Seen, Heard, Told or Pool), whether they have
  **ever seen her** (`HasSeenRed`, never cleared), and the bodies and loose guns they have already
  taken in. Two more records are their alone and never expire within a level:
  `TimesSentToLook` (how many jobs they have been put on, against Sent To Look Threshold) and
  `WasToldOfRed` (a job mate who had seen her told them she is about). `KnowsRed` is
  `HasSeenRed || WasToldOfRed`, and it is what `IsAggressive` and the problem-to-attack upgrade
  read. Being told is not seeing: only `HasSeenRed` lets them tell others in turn (see **Group jobs**). Between two things they know, **the newer by time wins**, and on a tie their own beats the
  pool's, because it needed no publish to reach them. `EnemyAwareness.TryGetNewestRed` combines their
  memory with the pool's published snapshot. Out of sight, Aggro hunts the guess made from the newest fact
  (`TryGetGuess`); a fact carries her heading (`RubyFact.Velocity`) along with where and when.
  Seeing, remembering and speaking aren't states: `EnemyAwareness.Update` runs beside the machine.
- **The shared pool** (`KnowledgePool`, a plain class that `Intel`, one per scene, owns and ticks;
  `Intel` forwards `Report`, `ReportBody`, `ReportGun` and `Published`). Officers report into an
  inbox, and every Intel Interval (1 s) the inbox is merged into a **new** immutable `IntelSnapshot`
  (`Published`) that all of them read. It is stale on purpose: a fight Ruby has left doesn't end the
  instant she's out of sight, and an officer mid-decision holds a snapshot that can't change under
  them. It holds her newest reported spot and the bodies
  and loose guns the squad has reported (only ever added to within a level). **Speech** is the
  opposite: while an officer sees her they call her position out at once on first sight and then
  every Speak Interval, and every other living officer within Speech Range (15 m) learns it
  immediately as Told. It carries exactly as a sound does (`Intel.Say` mirrors `Intel.Hear`): range is
  **path metres along the floor** (`FloorReach`, over `PathGrid.FloodFrom`), so a shout doesn't carry
  through a wall or to another floor, and rooms play no part. (It once also filled the speaker's whole
  room past Speech Range; in long halls that pulled in enemies 30 m and more away, who seemed to join
  fights at random, so it was removed on 2026-12-08.) An enemy on no grid, a speaker with no walkable
  ground in reach, or a scene with no `Intel`, gets one warning saying so, never a silent fallback.
  **Speech is also word of mouth:** each officer who hears them is `Alert()`ed into Aggro whatever they
  were doing (not the grabbed, ragdolling or dead, which `Alert` refuses), so everyone in earshot
  joins the fight; the log says how many heard and how many joined (see **Fights**).
- **Stimuli and hearing** (`Core/Stimuli/`). `Stimuli` is a static bus that weapons and the grapple
  emit into without knowing officers exist: a gunshot (`Gun`, `GunController`), the whip landing
  and an impact. A `Stimulus` carries a kind, a position, an **origin** (where the thing came
  from), a loudness in metres and the object that made it. `Intel` floods the sound's grid **once**,
  unpenalised, out to its loudness and lets every officer inside it hear (`EnemySenses.Hear`), so a
  sound never crosses floors or goes through a wall, and nobody hears their own shot or, once dead,
  anything at all. **A squadmate's gunshot** (the user's pick, 2026-12-14; `EnemySenses.JoinSeenMate`): seen
  firing (in their view, a clear line) while fighting and knowing something of Ruby, the shooter is joined as a
  call-out would be, their newest fact learned as Told; unseen, it is searched as any gunshot but never counts toward
  being provoked (`Incident.ByMate`). Counted, two officers firing at a crate provoked a searcher who could see them,
  and they ran off blind after Ruby's true position, away from the fight. **One scratch flood at a time.** `FloodFrom` returns the grid's one scratch field,
  and the next flood overwrites it. Speech, sound and calling people in all read it through
  **`FloorReach`**: `Begin` floods, `Measure` reads one enemy off the field, `End` checks that
  nothing flooded in between (`FlowField.Generation`, bumped by every flood) and logs an **error**
  if something did. That error is a guard, not a fallback: the callers **collect first and tell
  afterwards** (`Say`, `Hear` and `JobBoard.FindCallees` gather their hearers into a list while the
  field is intact, then act on them), because acting can flood: a reaction recruits, and recruiting
  floods. Each use owns its own `FloorReach`, so each keeps its own warn-once sets (no grid, nothing
  walkable in reach, a listener off the grid). A sound from Ruby teaches the hearer where **she**
  was (Heard), never the whip's anchor, and only when the map has a row for it there that applies and
  isn't Ignore: the row is looked up first, so Ruby firing inside a busy range's mask teaches nobody
  anything (`EnemySenses.Hear`). Loudness and speeds live in the `StimulusRules` asset (see the manual's tuning table).
- **Origins** (`Disturbance`). The grapple stamps whatever it holds with where Ruby is, every step
  it's on the chain and once more as it leaves, so a throw's origin is where she stood at the
  release. The stamp sits on the body's root and on every Rigidbody under it, so a thrown officer's
  limbs carry it once they go live. A carrier that hits something at Notice Speed or more makes an Impact sound (one per
  Impact Cooldown per stamped body, so a tumble is a few thuds and not dozens) and passes the
  origin on, with the original time, to what it hit, so a knock-on leads back to the throw. The
  Impact is placed half a metre off the surface hit, flat, on the carrier's side (`Disturbance.OffTheSurface`): a contact point on a wall's face is a blocked cell belonging to neither side, and everything that needs open ground there took the asker's side, so an enemy inside a room checked a crate striking its outside wall from within. A
  record lasts Origin Lifetime (5 s), and a character that stands up is cleared, because one on
  their feet is sensed by sight and a stale record would make them thud at every wall they bump.
  **What they see moving leads back to its origin; what they hear doesn't.** A body in motion shows them which way it came from, so they go to where it was thrown from. A sound can't, so they go to where it happened: an impact is checked where it landed, never at the thrower (`EnemySenses.Hear`). The origin still travels with the sound, so a knock-on they then see moving leads back to the throw.
- **The behaviour map** (`BehaviourMap`, an asset assigned to `Intel`'s Default Map). One row per
  `StimulusKind`: a **priority**, 1 to 5, and a **response**: Ignore, SearchForProblem or
  SearchForAttack. Defaults: body, fast object and gunshot 5 (attack); impact and whip landing 3,
  moving object and loose gun 2 (problem). A priority outside 1 to 5 (an asset saved on the old
  10s-and-up scale) warns once and is held to the range; the component's Reset refills the
  defaults. A kind with no row, or a missing map, logs one warning and
  is treated as no reaction. **Rooms override rows** (`Intel.TryGetRow(point, kind, heard, out row)`): a `Room`'s map
  is read from the smallest room holding the point out through `Parent`, the first whose own row for the kind
  applies (`BehaviourMap.TryGetOwnRow`, which never warns of a missing row, since a room leaves rows unset on purpose), and
  then the default map. A row marked **Only While In Use** applies only while `Room.InUse` (true for In Use Time after the last `NotePractice`, a firing-range shot), else the room around it decides. **Mask Radius** (on a map, 0 is off) is for sounds
  only (`heard`, so sight is never masked): within it of a room on the same floor, measured in a straight line through walls, that room's map wins
  when its own applicable row for the kind is Ignore. An armory is a map that ignores Loose Gun. **The Body rule:** a room map's Body row set to
  Ignore is refused with one warning per map and never used, so an enemy can't be made to walk past a corpse. Problem and Attack differ in how they search (see **Searching**), and
  Investigate can upgrade a Problem to an Attack. **`BehaviourMap.Severity`** ranks a response for
  every "is this more serious" test: Ignore 0, problem 1, attack 2, written out, because the enum's
  numbers are saved by assets and a value added later takes the next number whatever its place in the
  order. `GroupJob.Elevate` compares by it, never by the enum. A value with no
  place in `Severity` logs an error (and is ranked by its enum number meanwhile). What a row
  produced travels as an **`Incident`** (point, reason, priority, whether it makes a Search and whether it says nothing of
  Ruby, built once where the stimulus is judged and passed on whole, so a new value can't be added to one call and missed in another).
- **Senses** (`EnemySenses`, one per officer, scanned from `FixedUpdate` every Scan Interval (0.2 s, fixed) at a
  staggered phase). **Every sight notice is the cone only** (`EnemyVision.InCone`: View Angle, out to
  View Range, with a clear line), spec `docs/specs/2026-11-19-sight-through-the-cone.md`. An all-round
  Motion Radius (20 m on the prefab) and a corpse range of its own (15 m, in the cone or the close
  circle) gave them eyes in the back of their head; a thing behind them is now unseen, though a body
  thrown past still makes an Impact sound when it lands. Search coverage keeps the close circle
  (`SearchCoverage`): ground right beside a searcher's path is passed by, and cone-only coverage had
  them stop and turn to clear spots a step away. **The one sight notice all round is the motion ring**
  (`EnemyVision.InMotionRing`, Motion Radius on `EnemyController`, 10 m, the user's call 2026-12-08): a
  body moving at Notice Speed or faster inside it, with a clear line, is noticed whichever way they face, so a crate
  or enemy thrown right behind them isn't missed. Behind them, the slow-enemy-down exception doesn't apply: the ring
  is for things moving at Notice Speed. It is kept small on purpose (the old 20 m sweep is why the cone rule exists);
  the Scene view draws it as an orange circle. They notice **bodies in motion** in the cone, or the ring, that they can see clearly:
  at Notice Speed a MovingObject, at Alarm Speed a FastObject, once per Origin Lifetime for each
  body, and only a *taken* reaction counts as one. **A moving thing is judged by what it is as well as
  how fast it goes:** a flying pistol also reads as a LooseGun and a flying enemy as a Body, and the
  stronger of the two rows wins, the response by `Severity` and the priority by number, each on its
  own, an Ignore row adding nothing (an Ignore at 5 must not lift a real row's priority); the log
  names which row each came from. Its point is its origin, where Ruby threw it from, and it teaches
  where she was; with no origin it is only where it lies, which says nothing of her. A flying enemy
  makes a **Search** there, and so does anything at Alarm Speed (something that fast could kill, and
  no ordinary person throws it); a slower gun or crate stays a Check. An officer on their feet is never
  a moving body, only one held on the chain or tumbling, and a **tumbling enemy in their view counts at
  any speed**, since one knocked down or killed may hardly move. The sweep reaches View Range, and its buffer is shared and
  **grows** when a sweep fills it (walls and bodies share the Default layer, so no mask can leave
  the walls out, and a full buffer used to drop bodies with a warning). The motion scan is skipped
  while they are in Aggro or Rearm: `Investigate` would refuse whatever it found, and a refused body
  isn't marked taken, so it was swept, judged and refused again every scan.
  **Enemies on the chain** (`ScanHeld`, first in each scan): another enemy held on the chain, in the
  cone with a clear line. Standing where they were grabbed, they are walked over
  to and searched around, once per hold and only once the reaction was taken, kept apart from the
  motion scan's record or watching a grab would blind them to the throw for Origin Lifetime. Moved
  more than Dragged Distance (0.5 m, `HeldMovedBy`, so a charging throw's jiggle isn't it) from
  where they were grabbed, or thrown within one scan of the release from a spot they see
  (`WasThrownWithin`), someone is plainly on the other end of the chain: `EnemyReactions.SeeAttack`
  teaches them where Ruby is right now, as Heard, and `Alert()`s them into Aggro. That, sight of her
  and `EnemyReactions.GoAfterRed` (a provoked searcher, see **Distraction**, who alone goes in blind to her until she is in their view) are the only ways to Aggro through the senses. **Seeing an enemy killed** (`ScanDeaths`, any enemy, in view with a clear line to the spot they died, within a scan of it) always sends them to check where what killed them came from, as a gunshot does (`Incident.Mobilises`), or where they died if nothing shows it. `ImpactDamage` stamps a body with its killer's origin, since a hit doesn't otherwise. One knocked down, or a flying enemy whose
  throw they didn't see, is a Search at the throw's origin (or where they lie), with no Aggro. They notice **corpses** in the cone
  with clear sight once they have come to rest (`DeadState.AtRest`): one still flying or tumbling is a moving body
  until then, so it goes on the books, and is searched, where it lies, not where it was first glimpsed, and **loose guns** in the cone and sight if they are armed. A body or gun they
  haven't seen goes on the squad's books and they investigate it. A body the squad already knows they
  **glances** at: they face it and look from where they stand without walking to it, and are wary
  from then on. A gun the squad already knows gets a log line and nothing more. A booked body or gun counts as seen even when they're too busy to investigate it
  (Aggro, Rearm, or a search at equal or higher priority). Ruby is never a moving body: she's the
  one being hunted, and sight of her is Aggro.

- **Debug overlays**, only in the editor, and the heavy ones off by default: `PathGrid`'s Always
  Show Grid and Show Open Cells draw the whole floor, and `Intel`'s Show Sound Range draws each
  recent sound's reach (the cells its flood covered, shaded by distance, beside the circle the same
  loudness would cover in open air). Draw cost grows with the grid's cell count, so leave them off unless
  you're looking at them. With `Intel` selected in Play, each open job shows as a ring at its place
  (cyan for a Check, orange for a Search), a line from the lead to
  every member and from each member to the spot, the checker ringed, each member out checking a distraction ringed too with a ring where they were sent and a line to it, and a label with the job's id,
  kind, step, members over cap, reason, priority and checker. `Intel` also marks, in Play whenever
  Gizmos are on (no toggle), each open job's Job Match Radius round every one of its places, as `Covers` matches (a grown search has one per patch; in edit mode, with `Intel` selected, the same ring round `Intel`, for sizing it), where Ruby was last reported ("reported Xs ago") and the bodies and
  loose guns the squad has on its books. A selected enemy with recent news of Ruby draws Attack Near Radius round where she was last reported, orange, with a label (only when selected: drawn on every enemy, the rings piled up), and in edit mode it draws round them, for sizing it. In Play it also draws the path it hunts: the vanish point, her heading and the guess. Every officer's routes show
  faintly, cyan for Safe and orange for Aggressive.
