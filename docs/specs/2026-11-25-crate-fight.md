# The crate fight (Enemy States 0.3)

**Status:** designed and approved 2026-11-25 (the user: "sounds good for now"), through the builder check. Tasks 1 to 5 built and play-tested; Task 6 (the pair: pinch and double peek, section 5) built 2026-11-26, play-tested 2026-11-27. The first project of Enemy States 0.3
(`docs/specs/2026-11-24-enemy-states-0.3.md`, whose **Decided** section holds the user's rulings in their own words;
this document builds on them and doesn't repeat the quotes). Calls marked *(my call)* are mine, for the user to
check; everything else is the user's.

## Intent

The user's biggest change for 0.3. Today an officer who watches Ruby duck behind a crate a metre away treats it
exactly like her running round a corner: after a quarter second she is "gone", the fight covers the ways out, and
4 s later it turns into a search. It reads as stupid, and it makes a crate a free escape.

The aim is tactical police, in the spirit of the engine vision (GTA crossed with Hitman): officers who saw her go
to ground know she is there, take cover of their own, keep her pinned with fire, and work her out of it with the
tactics a real team would use for its size. Cover becomes something Ruby uses to buy time and pick her moment,
never somewhere to vanish.

## Goals

- **Ducking behind cover in their sight doesn't lose her.** The fight holds the place she went down (the user's
  knowledge pick B: the place, not her live position).
- **Officers take cover of their own** that shields them from her and still sees her cover.
- **Tactics by headcount:** one is cautious and never charges; two pinch, or double-peek when only one side can
  be reached; three do the same with a third holding her down; the headcount is recounted as it changes.
- **Holding her down is fire with reloads,** and the reloads are her windows.
- **Officers watch her cover with discipline,** a fixed trait per character model; a sloppy one looks away, and
  only an officer watching can see her slip out.
- **She can still escape:** slip out unseen, and they find the cover empty and search at once.

## Non-goals

- **The search after losing her** (pairs, sticking together, regrouping): the 0.3 spec's piece 10, its own project.
  Until it lands, an empty cover starts today's search.
- **Aggressive patrol that sweeps while walking** (piece 6). Discipline is built here; the sweep reuses it later.
- **Cover in fights where she's in plain sight.** Firing spots stay as they are; cover is for when she's hidden
  *(my call: it keeps the change to the case the user described; open-ground fights can take cover later)*.
- **Damage to cover.** Coming later; nothing here may assume cover is permanent (see Constraints).
- **Ruby's revolver.** Untouched: no ammo or reload for her.
- **New animation clips.** None needed; a reload clip can be added later as data.

## Anti-goals

- **A silent fallback** (the user's global rule). Every case the design has no answer for warns; every case it has
  a rule for is visible in the log or the overlay.
- **Psychic officers.** They never learn where she is while she's hidden, only where she went down and whatever
  they see.
- **A fight that can't end.** Officers can't hold an empty crate for good.
- **Uniform officers** (the user: "realistic behavior instead of uniformity").
- **Shuffling.** Officers who re-pick spots constantly and never settle (the lesson of the removed fire lanes).

## Constraints

- **The two-axis rule.** Firing stays outside the state machine: holding, moving between covers, charging and
  peeking are all within `AggroState`, and firing runs alongside them every frame as today.
- **States never name states;** the table reads bools. **No serialized field moves** out of `EnemyController` or
  `Intel` into plain classes.
- **Assemblies:** ammo and reload go in `Ruby.Weapons` (`Gun`), knowing nothing of the game. Cover finding,
  pockets, roles and discipline go in `Ruby.Game` (`Enemies/`, `States/`). `Ruby.Pathing` gains nothing that knows
  about fights.
- **One scratch flood at a time** through `FloorReach`; collect first, act after.
- **Never write a character's Rigidbody velocity directly;** officers move through `EnemyMovement` as today.
- **Cover is judged by live raycasts against what's really there,** never a tag or a baked list, so a crate pushed,
  thrown or later destroyed stops being cover the next time it's judged.
- **Enemies are they/them** in code, logs and docs.
- **Cost:** a fight's cover judging is budgeted like the firing-spot pick (a few rays per officer per pick,
  staggered), never every cell every frame.

## Approaches

**Build order (the user's pick, 2026-11-25: "Start with the crate fight").** Of the 0.3 spec's ten pieces, the
crate fight goes first, with its foundations built as its first steps: ammo and reloads, then the hiding place
and officer cover, then discipline, then the tactics. The quick fixes (pieces 1 to 5) follow, then the search
(piece 10).

**Where the crate fight lives** *(my call)*:

- **A. Inside Aggro, run by the fight (chosen).** The `Fight` already owns every member's firing spot and hunt
  slot and hands them out (`HuntAssigner`). It gains the held cover and hands out roles the same way; `AggroState`
  acts out the member's role. No new states, so the table is untouched, and firing stays the separate axis it is.
- **B. A new Cover state.** Cleaner to read in isolation, but it splits one fight across two states: a member
  seeing her steps back to Aggro and loses their spot, transitions multiply, and firing has to be duplicated.
- **C. Each officer decides alone.** No coordination to build, but pinching and the double peek are joint moves
  by nature: two officers deciding alone would both charge or both hold.

## Design

### 1. Ammo and reloads (`Gun`, `Ruby.Weapons`)

- `Gun` gains **Magazine Size** (6 for the pistol) and **Reload Time** (2 s), serialized on the gun, so each gun
  model tunes its own *(the user's choice of per-gun is my proposal, not yet confirmed)*.
- `TryFire` refuses with an empty magazine. `Reload()` starts a reload; `IsReloading` and `RoundsLeft` read it. A
  gun that runs dry reloads itself; an officer may also reload early (see Holding her down).
- **Rounds stay with the gun** *(my call)*: dropped, it keeps its count; picked up by Rearm, it reloads as normal
  when empty.
- **The pauses come from reloading, not a tuned gap** (the user's ruling): the officer holding her down fires at the
  gun's own cooldown (0.8 s) until the magazine is empty, then reloads. With the pistol that is about 5 s of fire
  and a 2 s window.
- **The reload is visible:** while reloading, the officer's stance drops out of Aim and the gun arm lowers
  *(my call: it reads without a new clip; a reload clip can be added to the animation set later)*.
- This applies to every officer's gun everywhere, in plain-sight fights too *(my call: one rule for the gun; it
  gives Ruby windows in open fights as well)*.

### 2. Her hiding place (the pocket)

When the glimpse grace runs out in a fight, the fight decides whether to **hold** where she went down.

- **Held:** the vanish point V is within View Range (12.5 m, straight-line distance) of a member who had her in
  contact when she vanished: the user's rule, "officers don't lose Ruby to cover within their sight range", taken
  literally *(my call; an earlier draft also called her "gone" when the hidden ground ran on, but behind a lone
  crate in an open room the shadow always runs on, so the user's own case would have failed)*. Beyond View Range,
  today's rule applies: they cover the ways out, then search. View Range is the cone's reach, used here as a
  distance only: Aggro sight itself stays unlimited.
- **Hid, or ran on (the user's pick A, 2026-11-25, after step 2's play-test).** Holding every vanish within View
  Range froze officers whenever she sprinted round a wall corner: they held a corner she had run past, and with
  nobody moving, the hold never ended. So the fight holds only where she hid. She **ran on** when she was moving
  (at least the speed the hunt follows a heading from, `EnemyAwareness.MinHeadingSpeed`) and her heading at V leads
  into hidden ground that runs on past Pocket Reach: a past-reach exit lies within **Run On Angle** (45°, on
  `Intel`) of her heading, seen from V. Then there's no hold: the hunt covers the ways out, today's rule, and the
  log says she ran on. Stopped, or heading into the closed part of the pocket (behind a crate against a wall),
  she hid, and they hold.
- **Each officer reacts in their own time (the user's pick 1A, 2026-11-25, after step 2's second play-test:
  "enemies all behave quite robotically. They all stop at the same time, all start moving at the same time").**
  The fight decides for everyone on one frame, but each officer acts on a change in the hold (it begins, it ends
  because she's in the open or Hold Time ran out, or it's found empty and they search) after their own pause,
  rolled at random for every change between **Reaction Time Min** and **Max** (0.2 s and 0.8 s, on the
  controller). Until then they carry on as they were. Firing at her when they see her is never delayed.
- **Out of sight while a mate has her, they face her (the user's pick 2A, the same day).** An officer covering a way
  out in the hunt while someone in the fight has Ruby in contact keeps their face and gun on where she is, not
  outward with the look-round sweep; the outward look returns once nobody has her. Moving to get a line on her is
  step 3's cover.
- **No hold lasts for ever (the same pick).** Once nobody in the fight has had a sign of her for **Hold Time**
  (14 s, on `Intel`), the fight gives up the pocket and its holders go back to the hunt, where Lose Sight Time
  takes over; the log says so. A pop-out within reach is contact, so it restarts the clock. This is the backstop
  for every headcount. **Reconciled with step 5's Cover Patience (the user's pick, 2026-11-26):** Cover Patience stays
  8 s, and Hold Time is 14 s instead of 8, so a lone Watcher looks again at 8 s and the hold gives up 6 s after that
  with nothing. Ruby's own noise (her gunshot, her whip landing, an impact she causes; never officers' fire) now
  restarts Hold Time as well as the Watcher's Cover Patience, not only contact: a sign of her is a sign of her, for
  the clock and for the look.
- **The pocket**: a flood from V out to **Pocket Reach** (3 m of path, on `Intel`) collects the ground near V.
  The cells no member can see from where they stand (an eye-height ray to the cell, blocked by anything solid but
  characters, as sight is) form the pocket, joined to V. Its **exits** are its edge cells that border ground a
  member can see, and the cells where it runs on past Pocket Reach. An exit past Pocket Reach is one nobody
  watches until officers move to see it: behind a lone crate, a single officer can't see the far side, so Ruby can
  creep off along the shadow. That's the user's "slips away unseen", and it's why the pinch matters.
- **While the pocket is held,** Lose Sight Time doesn't count, and members holding it are left out of the hunt
  plan (`FightBoard.PlanHunt` skips them, and `AggroState` checks for a held pocket before its `HuntGuess`
  branch). The fight knows only the pocket: officers aim at its exits, never at her. (This replaces the roadmap's
  unbuilt Fight Area Radius.)
- **Watching gates sight.** While a pocket is held, an officer sees Ruby only inside their view cone (`InCone`,
  View Angle out to View Range, pointed where they're looking), not with Aggro's all-round sight. This follows
  from the user's "some should [take their eyes off her]": an officer looking away really isn't looking. Each exit
  is **watched** by a member whose cone holds it with a clear line. Ruby leaving through a watched exit is seen.
- **Her own noise snaps attention** *(my call)*: her gunshot, a whip landing or an impact she causes, within
  hearing, ends every member's look-away and turns them toward it. So she can slip out quietly, but popping out
  to shoot gets everyone's eyes back on her.
- **Popping out and ducking back** *(my call; it keeps officers from leaving cover and shuffling)*: seen within
  Pocket Reach of the held pocket, she's still in it. Members keep their cover, roles and any pinch or charge
  under way, fire from where they are, and when she ducks back the same pocket is held again, re-flooded from her
  new V. Only a sighting farther than Pocket Reach from the pocket ends the hold. Then the fight is back in plain
  sight and firing spots resume. *Amended after Task 6's play-test (the user's pick A, 2026-11-26):* seen within reach
  on ground that was hidden from every watcher at the last look, she didn't pop out, she was **found** (the Charger
  round the corner, a Flanker getting round), and the hold ends too. Only a sighting on ground they already watched
  is a pop-out.
- **Slipping out:** leaving through an exit nobody is watching at that moment goes unseen. The fight keeps
  holding a pocket that's empty, until it finds out.
- **Found empty:** the moment the members' combined sight covers every pocket cell without seeing her, the pocket
  is empty and the fight **searches at once** (the user: "IMMEDIATELY") from the pocket. Until piece 10 lands
  that's today's search start, with no heading.
- **Where it's computed:** the pocket, its watch and "found empty" are worked out in `FightBoard`'s advance
  (`Intel` runs first), never in a state's Tick, so the table's `LostPlayer` reads a result from this frame. The
  re-flood runs on a new V, when a member's watch changes, or at most every 0.2 s, budgeted. A pocket that grows as
  officers move (ground they saw is now hidden) stays held.

### 3. Officer cover (`CoverSpots`, a static picker like `FiringSpots`)

- **A cover spot** shields an officer from the pocket and still lets them see it:
  - **Shielded:** a ray at Ruby's muzzle height (read live from her Fire Point; `PlayerController` gains an
    accessor for it, since `GunController._firePoint` isn't reachable from the picker today) from each pocket exit to the
    spot's chest height is blocked by something solid that stops bullets (not a character).
  - **Sees it:** from the spot itself, or from a **peek spot** within Peek Step (1 m) to one side, an eye-height
    ray reaches the pocket's exits.
  - So **low cover** (a crate between her muzzle height and the officer's eye) shields and sees from one spot,
    and **tall cover** (a wall corner, a stack) shields at the spot and sees from the peek beside it. Nothing is
    tagged; the rays decide.
- **Candidates** come from rings round the pocket across the gun's band (Min Distance to Range), like firing spots:
  walkable, reachable on the floor's chase field, Spot Spacing from mates' claims. **Score:** the role's side (see
  Tactics), low cover over tall, near where they stand, the band's middle. Budgeted rays, best few tested. Claims
  live on the `Fight` with the firing spots' rules (dropped when they leave Aggro, lose their gun, or the pocket
  ends).
- **Holding at tall cover:** they stand at the peek spot to watch and fire, and step back into cover to reload.
  At low cover they stay put.
- **Moving between covers is slow** (the user: "smartly move slowly to the next one"): at **Cover Move Speed**
  (a factor of Patrol Speed on the controller, about 0.6) *(my call)*, gun up on the pocket, firing if she shows.
  They keep a spot unless a new one beats it by a margin, and re-pick about once a second, so they settle.
- **Without cover** (the user's pick A): an officer with no cover spot holds at a firing spot with a clear line to
  the pocket and keeps pressuring if it's within their gun's range, moving slowly toward the next cover as one
  appears. Out of range, they walk slowly toward the nearest cover that would put the pocket in range, or failing
  that the nearest firing spot in range *(my proposals, not yet confirmed)*. It logs once per officer per pocket
  and the overlay marks them **no cover**: it's a rule, not a fallback.

### 4. Discipline (`EnemyController`)

- **Discipline** (0 to 1) is a serialized field on `EnemyController`, set per character model on the prefab, fixed
  for the officer's life; nothing in a fight changes it (the user's ruling).
- While holding a pocket, an officer is either **watching** (aim on their exits, which counts them as watched) or
  **looking away**. Every **Look Away Interval** they look away for **Look Away Time**, both set by discipline
  *(my call for the curve)*: at 0 every 3 s for 1.5 s, at 1 never. In between, linear, with a little randomness so
  two officers of the same model don't blink in step.
- **Where they look** *(my proposal, not yet confirmed)*: at a fight mate, at the nearest way out of the room, or
  toward their next cover. Their aim visibly leaves the pocket, so the player can read who is watching.
- Moving between covers counts as looking away for the exits they lose a line to. **Reloading counts as looking
  away**, at any cover *(my call)*: the arm is down and their eyes are on the gun, so the reload is a real window.

### 5. Tactics by headcount (roles from the `Fight`)

The fight counts its **able members**: in Aggro, armed, not provoked-unseen, **knowing the pocket**, and within
the gun's Range of it or walking there *(my call)*. A fight can span a floor, so a member 30 m off doesn't count
toward a pinch until they're close. Members learn the pocket as they learn anything: by seeing her vanish, or by
the vanish call-out, which carries the pocket as a told fact (no one learns it psychically). It hands out roles
when the pocket is first held and **again when the count changes**, like `HuntAssigner` on a new plan, with
**damping** *(my call, against shuffling)*:

- A loss re-deals at once only when it's lasting: down, dead or grabbed. Rearm (a brief gun loss) and a provoked
  flip wait 1 s, and re-deal only if the change still holds.
- An arrival re-deals at most once a second.
- A charge under way is never re-dealt unless the charger themselves is lost.

Unarmed members take cover and hold no role *(my call)*; a provoked member keeps hunting with their own eyes and
isn't counted (0.2's rule, kept).

- **One: the Watcher.** Takes cover at the far half of the band, never closer; holds her down with fire and
  reloads; never charges. **Cover Patience** (the user, 2026-11-25: "they need to see Ruby again after 8 or so
seconds"): after 8 s with no sign of her (a sighting, or
  noise she makes: her shot, a whip landing, an impact she causes; never the officers' own gunfire), they move cover to cover, slowly, to a spot that sees into the pocket from the far
  half of the band. It's a careful look from range, not a charge, so a lone officer can't hold an empty crate for
  good.
- **Two: the pinch, or the double peek.**
  - **Can she be pinched?** If each of the two can reach cover (or, failing that, a firing spot) seeing the pocket
    from a side at least 100° apart round its middle *(my call)*, without their walk passing inside the gun's Min
    Distance of it, they **pinch**: both work round, cover to cover at Cover Move Speed, to their sides. While one
    moves the other holds her down. Their combined sight closes the pocket: they see her, and it's a crossfire in
    the open, or they see it empty, and they search.
  - **Otherwise, the double peek.** Once both are in cover and **Pin Time** (2 s) has passed *(my call)*, the
    **Charger** (whichever has the shorter walk) rushes at Chase Speed to the pocket's nearest corner on their own
    side (the walkable cell just outside the pocket beside the exit nearest them), stops there and fires round it. The charger stays on their side and ends close enough for the whip (the
    user's pick A). The **Coverer** holds her down until the charger moves (the user's ruling), then, **Peek
    Delay** (0.5 s) after the charger reaches the corner, peeks from their own angle, so turning on the charger
    shows her to the coverer.
- **Three: two plus a Holder.** Two play the pair's tactic; the third is the **Holder**, in cover, firing at the
  pocket and reloading, and taking no part in the pinch or peek. The Holder is the member with the longest walk to
  the pocket *(my call)*.
- **Four or more** *(my proposal, not yet confirmed)*: the extras are Holders too, on cover watching the pocket's
  other exits.
- **When the count drops** (the user, 2026-11-25: "survivor backs off and plays it like a lone"): the roles are
  re-dealt for the new count, so a pair's survivor becomes a Watcher and backs off rather than finishing a charge
  alone.

### 6. Holding her down

The Holder (or the Watcher, or the Coverer before the charge) fires at the pocket at the gun's cooldown until
empty, then reloads. Their aim point is the pocket's exit nearest them on the cover's face, so the bullets strike
the cover *(my call)*: it reads as suppressing fire, and once objects take damage it chews the cover. Everyone else
holds aim on their watched exits and fires only when she shows. Firing stays on its own axis (it runs every frame
beside whatever the role is doing), but it is **new code**, not today's check: `AggroState.Shoot` fires only at
her real position when she's tracked and on her feet, so suppression needs a second fire path that aims at a
point while she's unseen. The aim and fire flags split too: today `Aiming` drives the stance, and a watcher holds
aim without firing, while a reloading officer neither aims nor fires.

### 7. What the player sees and the overlay

- In play: officers moving slowly between covers, guns on the crate, steady fire with readable reloads, a sloppy
  officer's aim drifting off, a charge to the corner with a second gun appearing just after.
- **Overlay** (selected, as today): each officer's role, cover spot and peek spot, watched exits (green while
  watching, grey while looking away), and **no cover** where it applies. With `Intel` selected: each held pocket,
  its exits, and who watches which.

## Interactions with what exists

- **Glimpse grace, the vanish call-out, the guess:** unchanged. The pocket test runs when the grace runs out.
- **Covering the ways out:** used only when she's **gone**, as today.
- **Firing spots:** used whenever she's in sight, and for an officer with no cover.
- **Lose Sight Time:** waits while a pocket is held.
- **Aggro's all-round sight:** unchanged everywhere except while a pocket is held, when the cone gates it (see
  Watching gates sight).
- **Beats:** unchanged. Leaving for a search after an empty pocket runs the Lose beat as today.
- **Roadmap conflicts** (`docs/architecture/project-history.md`, step 6, settled before the pause): "a three never
  rushes" is superseded by the user's 2026-11-25 ruling (three play the pair's tactic, which includes the charge).
  "One or two rush when a flanker is downed or grabbed in a bigger fight" is superseded too: a pair's survivor
  backs off and plays it like a lone officer (the user, 2026-11-25).

## Left to the builder

The class split within `Ruby.Game` (a pocket class on the `Fight`, the role dealer beside `HuntAssigner`), ray
budgets, ring sizes, the curve's randomness, and the exact tuning values named here (each serialized where the
conventions say: officer tuning on `EnemyController`, gun tuning on `Gun`, fight-wide tuning on `Intel`), with an
`OnValidate` for any invariants between them and gizmos for everything spatial.

## Verification

Compile with `python tools/compile_check.py`; there are no tests. The user's play-test, in a room with crates
(Inspector work the user does: enough props to hide behind):

1. One officer: Ruby ducks behind a crate in their sight. They take cover at range, fire, reload, never charge,
   and after a while look in carefully from range.
2. Two, open room: they pinch from both sides.
3. Two, crate against a wall: the double peek, the charger at the corner, the second gun just after.
4. Three: as two, with steady suppressing fire from the third.
5. A sloppy model and a disciplined one: Ruby slips out while the sloppy one looks away and is seen leaving past the
   disciplined one.
6. Ruby pops out to shoot and ducks back: officers stay in cover, every look-away snaps back to her, and the
   pinch or charge carries on.
7. She ducks behind cover more than View Range from everyone who saw her: they cover the ways out, as today.
8. Kill one of a pair mid-charge: the survivor backs off.

## Open

My unconfirmed proposals, marked above: magazine per gun; out of range with no cover; where they look when they
look away; four or more.
