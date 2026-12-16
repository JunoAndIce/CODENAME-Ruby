# Enemy States 0.3

**Status:** designed (brainstorm, 2026-11-24 to 2026-11-25); its first project, the crate fight, is being built (through Task 6, the pair, built 2026-11-26 and play-tested 2026-11-27). The user's first notes are copied below as
written; the decisions reached since are under **Decided**. **The biggest change is to be the Aggro state around
crates.**

## The user's notes (2026-11-24, verbatim)

> Enemies Bugs;
>
> Enemies don't react to their teammates dying after losing Ruby.
>
> Enemies, don't react to distractions well or will miss distraction queues.
> Enemies seem to not react to certain distractions, and
> Fixes?: Add Fast Object Notice Range back to make enemies smarter around moving and flying objects.
>
> Enemies lose Ruby after she finds a crate, even if they were just looking at her.
> Smarter enemies in fights. Understanding when Ruby is hidden but nearby, keeping aggro if other enemies nearby are
> aggro'd. Maybe implement the police using cover, and being smart around fights.
>
> Enemies stop to check each body they come across, this feels weird in situations where a bunch of bodies are piled
> up in an area.
>
> Here's how enemies should play out by rules (Simplified):
>
> On a sound or a moving object, nearby enemies enter the check state, 2 enemies will go and check for 3 seconds with
> one following behind the checker, enemies in the check state will check for any one distraction. Once a distraction
> has been seen, enemies will enter search.
> This distraction counter carries to later their search state, and any further distraction triggers the enemies to
> respond and react depending on specific factors.
>
> Sounds trigger enemies to walk to it. On a job with at least two, 2 always go together to check a sound, this is
> currently set to only 1 being sent in the game.
>
> On jobs, 2 enemies always travel together. On jobs of two, enemies don't split up. They always stay within a radius
> of each other searching areas together. They can still be split up if they end up on the opposite side of a wall.
> However, after a certain amount of time of not seeing their job partner, they go to where they last were.
>
> Enemies who enter a search, search with a team of at least 2, up to a max of 6. Enemies searching in a job, will
> recruit other officers who also enter the job, and share information. If Ruby has been seen by one officer on the
> job, all other officers on that job have now also seen Ruby, and will react to information as if they've seen her.
>
> Searching enemies search for search_duration, and then move back to their patrol depending on escalation. If an
> enemy was simply checking, they go back to their safe/normal patrol, if an enemy was made to search, they always go
> to their aggressive patrol. Moving slower and sweeping as they go.

## The user on fights and cover (2026-11-24, verbatim)

> If they were just in combat with her, they IMMEDIATELY start searching for her.
>
> If they know the direction she went the two officers walk together to search for her. During this time they always
> check together and if one officer gets attacked the other immediately responds. The officer ai will always try to
> stay within a radius next to the other officer. This happens for some time then they go back to aggressive patrol.
>
> In fights, officers don't lose Ruby to cover within their sight range. If Ruby ducks behind cover officers take safe
> spots around the cover aiming at Ruby and still shooting. Objects will have damage eventually so this will matter
> later. If two officers are holding Ruby down, they will slowly attempt to pinch Ruby on both sides of the cover if
> they can, if Ruby cannot be double sided, the officers strategy changes to a double peek, where one officer goes first
> and charges while a second officer covers them by peeking second while you're dealing with the first.

## Decided

- **What officers know while Ruby is behind cover (2026-11-24, the user's pick: B).** They hold the spot where she went
  down, not her live position. They flank and peek at that cover; if she slips away unseen, they find it empty and
  start the search. My proposal, not yet confirmed: any officer who can see the far side of the cover, and is watching
  it at that moment (see Eyes on the cover), notices her leaving.
- **Eyes on the cover vary by officer (2026-11-25, the user's words).** "Officers that see Ruby duck behind a crate
  shouldn't take their eyes off of her like officers should. However this should vary. Some should, and some
  shouldn't to reflect realistic behavior instead of uniformity." So an officer who saw her go down keeps watching
  her cover, but not every officer holds that discipline; some look away. **Discipline** is a fixed value on the
  controller, part of the officer's character: "stay the same. It applies to their character. Let me set it per
  model." (2026-11-25). The user sets it per character model; no random spread, and nothing in a fight changes it. It
  sets how often and how long they glance away: to move between covers, check a mate, or scan the ways out (my
  proposal for what they look at). A disciplined officer rarely looks away; a sloppy one does it often. Their aim
  visibly leaves the cover while they look away, so the player can read it and learn each character, and only an
  officer watching at that moment can notice her slip out. Slipping away becomes a matter of picking the moment
  when the watchers look away.
- **By headcount (2026-11-24, the user's words).** "One enemy employs caution around Ruby. They never charge her and
  always keep their distance." "Three enemies work together, they employ the same strategies as a two man, now with
  someone to keep Ruby held down." So: one keeps their distance and never charges; two pinch, or double-peek when
  only one side can be reached; three do the same, with the third holding her down with fire. My proposal, not yet
  confirmed: from four on, the extras also hold her down from spots covering the cover's other edges. The headcount is
  counted live: "survivor backs off and plays it like a lone" (the user, 2026-11-25). A lone officer looks again
  once they haven't seen her for about 8 s: "they need to see Ruby again after 8 or so seconds" (2026-11-25). The
  crate fight's full design: `docs/specs/2026-11-25-crate-fight.md`.
- **The double peek's charge goes to the crate's edge (2026-11-25, the user's pick: A).** The charger rushes to a
  corner of Ruby's cover and fires round it while the second peeks from the other angle, so turning to deal with the
  charger exposes her to the second. The charger stays on their side of the cover, not round it to her side, and
  ends up close enough for the whip.
- **Holding her down is bursts with reloads (2026-11-25, the user's pick: C, "with reloads").** While Ruby is hidden,
  the officer holding her down fires bursts at her cover; the others hold aim on its edges and fire when she shows.
  The gaps come from reloading, so enemy guns gain ammo and a reload (they have neither today): Ruby's windows to pop
  out or whip come when the holder reloads. With two, whoever isn't charging fires the bursts until the charger
  moves. My proposals, not yet confirmed: the magazine and reload time are per gun, tuned on the gun, and Ruby's
  revolver is left as it is unless the user says otherwise.
- **After losing her, they split into pairs (2026-11-25, the user's pick: A).** When three or more lose her, they
  pair off: the pair nearest her heading follows it, and the other pairs take the other ways out. An odd officer
  joins a pair as a third. If no one knows which way she went, the pairs spread over the ways out. Each pair keeps
  the user's rules: they walk together, check together and stay within a radius; one responds at once if the other
  is attacked; split by walls for too long, each goes to where the other was last. After a while they go back to
  aggressive patrol.
- **Aggressive patrol is slower and sweeps while walking (2026-11-25, the user: "yes, slower and sweeping while
  walking").** This reverses 0.2, where Aggressive walks at 1.25 × Patrol Speed facing the path. Aggressive Speed
  Factor drops below 1 (a retune in the Inspector, about 0.7 proposed), and aggressive patrollers turn their look and
  aim side to side as they walk, reusing the searchers' Look Sweep Angle and Look Sweep Period rather than stopping
  to look. Discipline shapes it: a disciplined officer keeps sweeping, a sloppy one drifts back to facing ahead.
- **Bodies close together are one scene (2026-11-25, the user's pick: A).** Bodies within a few metres of each other
  make one disturbance: walk to the pile, look once, move on. Bodies apart from each other still each count, so a
  trail of them still leads officers along Ruby's path. My proposal, not yet confirmed: the radius is a tuning value
  on `Intel`, about 3 m.
- **A check sends two; the rest keep their posts (2026-11-25, the user's pick: A).** On a sound or a moving object,
  two go: one checks and one follows behind, for 3 s (the notes). Any further distraction either of them sees turns
  the check into a search, carrying the distraction count. The others in the job glance toward it and carry on with
  their own patrol; they stay on the job, so they join if it becomes a search. One distraction pulls exactly two
  (0.2 sends one and has everyone else trail them at Follow Distance).
- **A job shares sight, live (2026-11-25, the user's pick: A).** While any member of a job sees Ruby, every member
  knows where she is now and reacts as if they saw her; to lose them she must break every member's line of sight.
  This replaces 0.2's told-is-not-seen rule inside a job (a job caps at six, so word can't run across the level),
  and matches the fight, where any member's contact already keeps everyone in Aggro. Kept from 0.2, my proposal,
  which the user answered A to without objecting: a provoked officer still sees her only with their own eyes.
- **Fast Object Notice Range comes back, for fast things only (2026-11-25, the user: "fast things only").** Since
  2026-11-19 every sight notice is cone-only, so anything thrown past behind an officer goes unseen (only its landing
  sounds). A small all-round range (about 6 m proposed, tuned on the prefab) notices anything at Alarm Speed even
  behind them, like hearing it whip past; slower moving things stay cone-only, so eyes in the back of the head don't
  return. Whatever else is behind "don't react to distractions well" is to be found in play once this is in.
- **Safe spots are cover of their own (2026-11-25, the user's pick: B).** An officer holding Ruby down takes a spot
  behind a crate, table or wall corner that shields them from her and still sees her cover, not a spot in the open.
  This builds the officer cover the old roadmap skipped (steps 4 and 5): officers need a way to judge cover, and
  levels need enough props for it. It pays off further once objects take damage.
- **Without cover (2026-11-25, the user's pick: A, in their words).** "They need to be smart, if they lose cover,
  they don't have to immediately find it, but should smartly move slowly to the next one, or keep pressuring Ruby if
  they're in range." So an officer with no cover that both shields them and sees her crate holds in the open with a
  clear line and keeps firing while she's in range, working slowly toward the next cover rather than dashing for it.
  This is a written rule, not a fallback: the debug overlay marks an officer holding without cover. My proposals,
  not yet confirmed: "in range" means their gun's firing range; out of range, they move toward the next cover that
  would put her in range.

## How 0.2 behaves today, against the notes

From `docs/architecture/enemy-ai.md` and `enemy-searching-and-jobs.md`, for the design to start from.

- **Crates in a fight.** Sight is one ray from eye height to Ruby; anything solid but a character blocks it, so a
  crate or table taller than the eye line hides her. Out of sight for the glimpse grace (0.25 s) she counts as gone:
  the fight calls out where she vanished and which way she was heading, and hunters walk to slots covering the ways
  out of there. Lose Sight Time (4 s) counts from the last time **anyone** in the fight had contact, so a mate's
  sighting already keeps everyone in Aggro; past it, the fight becomes a search. Nothing reasons about cover: behind
  a crate a metre away reads the same as gone round a corner. The roadmap's settled-but-unbuilt rule for step 6 (a
  fight ends only once Ruby is outside Fight Area Radius, about 10 m, round where she was last seen, and unseen for
  Lose Sight Time) and the skipped cover steps 4 and 5 are the nearest prior design.
- **Checks.** A Check sends one member to the spot, the nearest; the others follow at Follow Distance (3 m). A
  Search sends everyone. The notes want two to go.
- **Distractions.** Counted per member on a search; the third provokes them to go after Ruby (seen only with their
  own eyes). A member's fresh distraction sends one to check it; serious ones bring the whole job.
- **Moving and flying objects.** Noticed by sight in the view cone within Motion Radius (20 m on the prefab), with a
  clear line; there is no separate Fast Object Notice Range today.
- **Bodies.** Each corpse an officer notices for the first time is a disturbance they respond to; a pile is several.
- **Teammates dying after losing Ruby.** Not yet looked into.

## Open

- **Teammates dying after losing Ruby are ignored** (the notes' first bug). Not a design question: to be diagnosed
  from the code and in play before its fix is designed.
- **Already as the notes ask:** a check that finds nothing leaves officers on their Safe patrol, and a search makes
  them wary, which sends them to their Aggressive patrol for good (`EnemyMemory.Wary`, enemy-ai.md, Patrol Normal and
  Aggressive). Searching for Search Duration (10 s) is 0.2's.
- **My proposals the user hasn't confirmed,** each marked in **Decided**: extras from four on; noticing her leave
  from the far side; "in range" as firing range; the body-scene
  radius; magazines per gun and Ruby's revolver untouched; what an officer looks at when they look away.
- **The order to build in**, piece by piece.
